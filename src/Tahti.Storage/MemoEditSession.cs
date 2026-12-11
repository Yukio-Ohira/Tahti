using Tahti.Core.Tasks;

namespace Tahti.Storage;

/// <summary>メモの未保存の入力と保存順序を管理する。保存中の新しい入力は、古い保存の完了で捨てない。</summary>
/// <remarks>
/// 画面と同じ呼び出し元から使う。入力の保持はメモリだけで行い、書き込みは ListSession の非同期 API に任せる。
/// 自動保存、確定、破棄を同じ列で実行し、画面を閉じた後も未保存の入力を保持する。
/// </remarks>
public sealed class MemoEditSession
{
    private readonly ListSession session;
    private readonly object stateLock = new();
    private readonly Dictionary<Guid, PendingEdit> pending = [];
    private readonly HashSet<Guid> failed = [];
    private Task operationTail = Task.CompletedTask;
    private long revision;

    /// <summary>読み込み済みの一覧に対する編集の窓口を作る。</summary>
    /// <param name="session">保存操作を行う一覧の窓口。</param>
    public MemoEditSession(ListSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        this.session = session;
    }

    /// <summary>入力をメモリに保持する。保存中も呼べ、ディスクには触れない。</summary>
    /// <param name="id">対象のタスク。</param>
    /// <param name="text">現在の欄の本文。</param>
    public void RememberEdit(Guid id, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (stateLock)
        {
            Remember(id, text, force: false);
        }
    }

    /// <summary>メモリに保持した、まだ保存されていない入力があるかを返す。</summary>
    /// <param name="id">対象のタスク。</param>
    /// <returns>保存する入力があれば true。</returns>
    public bool HasPendingEdit(Guid id)
    {
        lock (stateLock)
        {
            return pending.ContainsKey(id);
        }
    }

    /// <summary>未保存の入力と、実際の保存失敗を反映した表示の値を返す。</summary>
    /// <param name="id">対象のタスク。</param>
    /// <returns>表示の値。対象がなければ null。</returns>
    public MemoView? View(Guid id)
    {
        lock (stateLock)
        {
            MemoView? view = session.Memo(id, failed.Contains(id));
            return view is not null && pending.TryGetValue(id, out PendingEdit? edit)
                ? view with { Text = edit.Text }
                : view;
        }
    }

    /// <summary>呼び出した時点の入力を下書きにする。後から変更・破棄された古い予約は実行しない。</summary>
    /// <param name="id">対象のタスク。</param>
    /// <returns>保存に成功、または保存不要なら true。失敗した入力は保持する。</returns>
    public Task<bool> FlushAsync(Guid id)
    {
        lock (stateLock)
        {
            return pending.TryGetValue(id, out PendingEdit? edit)
                ? Enqueue(() => FlushSnapshotAsync(id, edit))
                : Task.FromResult(true);
        }
    }

    /// <summary>クリック時点の本文を、1回の書き込みで確定する。</summary>
    /// <param name="id">対象のタスク。</param>
    /// <param name="text">確定する本文。</param>
    /// <returns>成功なら true。失敗時は入力を保持する。</returns>
    public Task<bool> SaveAsync(Guid id, string text) => ChangeAsync(id, text, () => session.SaveMemoAsync(id, text));

    /// <summary>クリック時点の下書きを破棄する。処理待ちの間の新しい入力は残す。</summary>
    /// <param name="id">対象のタスク。</param>
    /// <param name="text">破棄を要求したときの欄の本文。</param>
    /// <returns>成功なら true。失敗時は入力を保持する。</returns>
    public Task<bool> DiscardAsync(Guid id, string text) => ChangeAsync(id, text, () => session.DiscardMemoDraftAsync(id));

    /// <summary>先行する確定・破棄が終わってから、残るすべての入力を下書きとして保存する。</summary>
    /// <returns>すべて保存できたら true。</returns>
    public Task<bool> FlushAllAsync() => Enqueue(async () =>
    {
        KeyValuePair<Guid, PendingEdit>[] edits;
        lock (stateLock)
        {
            // 予約時ではなく実行時に読む。先行する破棄で消えた入力を復活させないためである。
            edits = pending.ToArray();
        }

        bool succeeded = true;
        foreach ((Guid id, PendingEdit edit) in edits)
        {
            succeeded &= await FlushSnapshotAsync(id, edit);
        }

        return succeeded;
    });

    private void Remember(Guid id, string text, bool force)
    {
        if (pending.TryGetValue(id, out PendingEdit? edit))
        {
            if (edit.Text == text)
            {
                return;
            }
        }
        else if (!force && session.Memo(id)?.Text == text)
        {
            return;
        }

        pending[id] = new PendingEdit(text, ++revision);
    }

    private Task<bool> ChangeAsync(Guid id, string text, Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (stateLock)
        {
            Remember(id, text, force: true);
            PendingEdit edit = pending[id];
            return Enqueue(() => SaveSnapshotAsync(id, edit, operation));
        }
    }

    private Task<bool> FlushSnapshotAsync(Guid id, PendingEdit edit)
    {
        lock (stateLock)
        {
            if (!pending.TryGetValue(id, out PendingEdit? current) || current.Revision != edit.Revision)
            {
                return Task.FromResult(true);
            }
        }

        return SaveSnapshotAsync(id, edit, () => session.EditMemoAsync(id, edit.Text));
    }

    private async Task<bool> SaveSnapshotAsync(Guid id, PendingEdit edit, Func<Task> operation)
    {
        try
        {
            await operation();
            lock (stateLock)
            {
                if (pending.TryGetValue(id, out PendingEdit? current) && current.Revision == edit.Revision)
                {
                    pending.Remove(id);
                }

                failed.Remove(id);
            }

            return true;
        }
        catch (SaveFailedException)
        {
            lock (stateLock)
            {
                failed.Add(id);
            }

            return false;
        }
    }

    private Task<bool> Enqueue(Func<Task<bool>> operation)
    {
        lock (stateLock)
        {
            Task previous = operationTail;
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            operationTail = completion.Task;
            return RunAsync();

            async Task<bool> RunAsync()
            {
                try
                {
                    await previous;
                    return await operation();
                }
                finally
                {
                    completion.SetResult();
                }
            }
        }
    }

    private sealed record PendingEdit(string Text, long Revision);
}
