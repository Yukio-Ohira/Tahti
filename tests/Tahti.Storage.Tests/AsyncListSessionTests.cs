using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>
/// 非同期の保存が、呼び出し元を止めず、成功時だけ一覧へ順に反映されることを確かめる。
/// </summary>
public sealed class AsyncListSessionTests : IDisposable
{
    private readonly TempDatabase database = new();
    private readonly TestClock clock = new(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));

    /// <summary>
    /// 一時的なデータベースのファイルを消す。
    /// </summary>
    public void Dispose() => database.Dispose();

    /// <summary>
    /// SQLite の書き込みロック中でも操作の Task を返し、完了までは一覧を差し替えない。
    /// 後続の変更は、最初の保存が成功した後の一覧へ適用する。
    /// </summary>
    [Fact]
    public async Task 書き込みロック中は呼び出し元へ戻り_後続の操作も順に保存する()
    {
        ListSession session = Open();
        session.AddTask("元のタスク");
        Guid id = session.Board.OrderedItems[0].Id;
        TaskBoard before = session.Board;
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();

        Task first = session.AddTaskAsync("後から追加するタスク");
        Task second = session.AssignProjectAsync(id, "案件A");
        Task pending = session.WaitForPendingOperationsAsync();

        // ロックは、この呼び出し元で解除する。保存が同期なら、ここまで戻ってこられない。
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        Assert.False(pending.IsCompleted);
        Assert.Same(before, session.Board);
        Assert.Single(session.Board.Tasks);

        transaction.Rollback();
        await Task.WhenAll(first, second, pending).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotSame(before, session.Board);
        Assert.Equal(["元のタスク", "後から追加するタスク"], session.Board.OrderedItems.Select(task => task.Title));
        Assert.Equal("案件A", session.Board.Tasks.Single(task => task.Id == id).Project);
        ListSession reopened = Open();
        Assert.Equal(2, reopened.Board.Tasks.Count);
        Assert.Equal("案件A", reopened.Board.Tasks.Single(task => task.Id == id).Project);
    }

    /// <summary>
    /// 保存に失敗しても元の一覧と下書きを保ち、待機列を解放して再試行できる。
    /// </summary>
    [Fact]
    public async Task 保存が失敗しても下書きと元の一覧を保ち_再試行できる()
    {
        ListSession session = Open();
        await session.AddTaskAsync("タスク");
        Guid id = session.Board.OrderedItems[0].Id;
        await session.EditMemoAsync(id, "既に記録した下書き");
        TaskBoard before = session.Board;
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        await Assert.ThrowsAsync<SaveFailedException>(() => session.SaveMemoAsync(id, "確定したい最新の内容"));
        await session.WaitForPendingOperationsAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Same(before, session.Board);
        Assert.Equal("既に記録した下書き", MemoOf(session, id).DraftText);
        Assert.Equal("既に記録した下書き", MemoOf(Open(), id).DraftText);

        database.Execute("DROP TRIGGER fail_insert;");
        await session.SaveMemoAsync(id, "確定したい最新の内容").WaitAsync(TimeSpan.FromSeconds(10));

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("確定したい最新の内容", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 編集欄から直接確定するとき、下書きを途中で保存せずに本文と確定を一度に保存する。
    /// </summary>
    [Fact]
    public async Task 保存は編集欄の内容を一度に確定し_途中の下書きを書き込まない()
    {
        ListSession session = Open();
        await session.AddTaskAsync("タスク");
        Guid id = session.Board.OrderedItems[0].Id;
        database.Execute("CREATE TRIGGER reject_draft BEFORE INSERT ON tasks WHEN NEW.memo_draft IS NOT NULL BEGIN SELECT RAISE(ABORT, '途中の下書きは保存しない'); END;");

        await session.SaveMemoAsync(id, "直接確定する内容");

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("直接確定する内容", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 記録済みの下書きから保存済みと同じ文へ戻して保存しても、下書きの削除を保存する。
    /// </summary>
    [Fact]
    public async Task 保存済みと同じ文を確定すると_以前の下書きは消える()
    {
        ListSession session = Open();
        await session.AddTaskAsync("タスク");
        Guid id = session.Board.OrderedItems[0].Id;
        await session.SaveMemoAsync(id, "保存済み");
        await session.EditMemoAsync(id, "以前の下書き");

        await session.SaveMemoAsync(id, "保存済み");

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("保存済み", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 先行する下書きの保存を待って破棄し、破棄が後から上書きされないことを確かめる。
    /// </summary>
    [Fact]
    public async Task 下書きの保存中に破棄を受け付けても_最後に下書きが消える()
    {
        ListSession session = Open();
        await session.AddTaskAsync("タスク");
        Guid id = session.Board.OrderedItems[0].Id;
        await session.SaveMemoAsync(id, "保存済み");
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();

        Task edit = session.EditMemoAsync(id, "破棄する下書き");
        Task discard = session.DiscardMemoDraftAsync(id);
        Task pending = session.WaitForPendingOperationsAsync();
        Assert.False(discard.IsCompleted);

        transaction.Rollback();
        await pending.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.WhenAll(edit, discard);

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("保存済み", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 規則違反で保存前に失敗した操作も、後続の操作を止めない。
    /// </summary>
    [Fact]
    public async Task 操作が規則違反で失敗しても_後続の操作を保存できる()
    {
        ListSession session = Open();

        await Assert.ThrowsAsync<ArgumentException>(() => session.AdvanceNextAsync(Guid.NewGuid()));
        await session.AddTaskAsync("後続のタスク").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("後続のタスク", Assert.Single(Open().Board.Tasks).Title);
    }

    /// <summary>
    /// 非同期の更新が残っている間に同期のメソッドを呼ぶと、待たずに拒否する（レビュー C-001）。
    /// 拒否した操作は適用せず、非同期の更新が終われば、同期のメソッドをまた使える。
    /// </summary>
    [Fact]
    public async Task 非同期の更新が残っている間は_同期のメソッドを待たずに拒否する()
    {
        ListSession session = Open();
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();

        Task pendingAdd = session.AddTaskAsync("非同期で追加");

        Assert.Throws<InvalidOperationException>(() => session.AddTask("拒否される同期の追加"));
        Assert.Empty(session.Board.Tasks);

        transaction.Rollback();
        await pendingAdd.WaitAsync(TimeSpan.FromSeconds(10));
        session.AddTask("終わった後の同期の追加");

        // 拒否した操作は、適用されていない。拒否は、後続の更新を止めていない
        Assert.Equal(["非同期で追加", "終わった後の同期の追加"], session.Board.OrderedItems.Select(task => task.Title));
        Assert.Equal(2, Open().Board.Tasks.Count);
    }

    /// <summary>
    /// 画面のスレッド（1本のスレッドで順に実行する文脈）で保存が残っているときに、同期のメソッドを呼んでも、
    /// 止まらずに拒否され、保存の完了後に画面のスレッドへ戻って後始末できる（レビュー C-001 の再現条件）。
    /// </summary>
    [Fact]
    public async Task 画面のスレッドで同期のメソッドを呼んでも_止まらず拒否される()
    {
        ListSession session = Open();
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using var uiThread = new SingleThreadContext();
        Task? pendingAdd = null;
        Exception? rejected = null;

        // 画面のスレッドで、非同期の保存を始め、続けて同期のメソッドを呼ぶ。
        // 拒否が働かないと、ここで止まる。テスト全体が固まらないように、待つ時間に期限を付ける
        await uiThread.RunAsync(() =>
        {
            pendingAdd = session.AddTaskAsync("非同期で追加");
            rejected = Record.Exception(() => session.AddTask("拒否される同期の追加"));
        }).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsType<InvalidOperationException>(rejected);

        // ロックを解くと、保存の後始末が画面のスレッドへ戻り、止まらずに終わる
        transaction.Rollback();
        await pendingAdd!.WaitAsync(TimeSpan.FromSeconds(10));
        await session.WaitForPendingOperationsAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("非同期で追加", Assert.Single(session.Board.Tasks).Title);
    }

    private ListSession Open() => new(database.FilePath, clock, TimeZoneInfo.Utc);

    private SqliteConnection OpenConnection()
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = database.FilePath, Pooling = false };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private static SecretMemo MemoOf(ListSession session, Guid id) => session.Board.Tasks.Single(task => task.Id == id).Memo;

    /// <summary>
    /// 1本のスレッドで、依頼された処理を順に実行する文脈。WPF の画面のスレッドの代わりに使う。
    /// 非同期の更新が、保存のあと、この文脈（呼び出し元）へ戻る動作を再現する。
    /// </summary>
    private sealed class SingleThreadContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> queue = [];

        /// <summary>専用のスレッドを起動する。</summary>
        public SingleThreadContext()
        {
            new Thread(Loop) { IsBackground = true }.Start();
        }

        /// <summary>処理を、専用のスレッドの順番待ちに加える。</summary>
        public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));

        /// <summary>
        /// 処理を専用のスレッドで実行し、終わったら完了する Task を返す。処理の例外は、Task へ伝える。
        /// </summary>
        public Task RunAsync(Action action)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(
                _ =>
                {
                    try
                    {
                        action();
                        completion.SetResult();
                    }
                    catch (Exception exception)
                    {
                        completion.SetException(exception);
                    }
                },
                null);
            return completion.Task;
        }

        /// <summary>専用のスレッドを終わらせる。</summary>
        public void Dispose() => queue.CompleteAdding();

        private void Loop()
        {
            SetSynchronizationContext(this);
            foreach ((SendOrPostCallback callback, object? state) in queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }
    }
}
