using Tahti.Core.Tasks;

namespace Tahti.Storage;

public sealed partial class ListSession
{
    private readonly object operationQueueLock = new();
    private Task operationTail = Task.CompletedTask;

    // まだ完了処理（待機列の解放）を終えていない非同期の更新の数。operationQueueLock の中で読み書きする。
    // 同期のメソッドが、止まる状況（下の ReserveOperation を参照）で呼ばれたことを見つけるために使う。
    private int pendingAsyncOperations;

    /// <inheritdoc cref="AddTask"/>
    public Task AddTaskAsync(string title) => ApplyAsync(CreateAddTaskOperation(title));

    /// <inheritdoc cref="AdvanceNext"/>
    public Task AdvanceNextAsync(Guid id) => ApplyAsync(CreateAdvanceNextOperation(id));

    /// <inheritdoc cref="MoveUp"/>
    public Task MoveUpAsync(Guid id) => ApplyAsync(CreateMoveUpOperation(id));

    /// <inheritdoc cref="MoveDown"/>
    public Task MoveDownAsync(Guid id) => ApplyAsync(CreateMoveDownOperation(id));

    /// <inheritdoc cref="MoveUpInProject"/>
    public Task MoveUpInProjectAsync(Guid id) => ApplyAsync(CreateMoveUpInProjectOperation(id));

    /// <inheritdoc cref="MoveDownInProject"/>
    public Task MoveDownInProjectAsync(Guid id) => ApplyAsync(CreateMoveDownInProjectOperation(id));

    /// <inheritdoc cref="MoveRelative"/>
    public Task MoveRelativeAsync(Guid movedId, Guid targetId, ListViewMode view, bool before) =>
        ApplyAsync(CreateMoveRelativeOperation(movedId, targetId, view, before));

    /// <inheritdoc cref="CompleteDirectly"/>
    public Task CompleteDirectlyAsync(Guid id) => ApplyAsync(CreateCompleteDirectlyOperation(id));

    /// <inheritdoc cref="Hold"/>
    public Task HoldAsync(Guid id) => ApplyAsync(CreateHoldOperation(id));

    /// <inheritdoc cref="Resume"/>
    public Task ResumeAsync(Guid id) => ApplyAsync(CreateResumeOperation(id));

    /// <inheritdoc cref="Cancel"/>
    public Task CancelAsync(Guid id) => ApplyAsync(CreateCancelOperation(id));

    /// <inheritdoc cref="EditMemo"/>
    public Task EditMemoAsync(Guid id, string text) => ApplyAsync(CreateEditMemoOperation(id, text));

    /// <inheritdoc cref="CommitMemo"/>
    public Task CommitMemoAsync(Guid id) => ApplyAsync(CreateCommitMemoOperation(id));

    /// <summary>
    /// 編集欄の内容を保存済みの本文にし、1回で保存する（「保存」、要件2.5）。
    /// 保存に失敗したときは、一覧のメモと下書きを変えず、例外を外へ伝える。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <param name="text">確定する編集欄の本文。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。画面の編集内容から再試行できる。</exception>
    public Task SaveMemoAsync(Guid id, string text) => ApplyAsync(board =>
    {
        SecretMemo memo = Find(board, id).Memo;
        if (!memo.HasDraft && memo.SavedText == text)
        {
            return false;
        }

        memo.Edit(text);
        memo.Commit();
        return true;
    });

    /// <inheritdoc cref="DiscardMemoDraft"/>
    public Task DiscardMemoDraftAsync(Guid id) => ApplyAsync(CreateDiscardMemoDraftOperation(id));

    /// <inheritdoc cref="RestoreToList"/>
    public Task RestoreToListAsync(Guid id) => ApplyAsync(CreateRestoreToListOperation(id));

    /// <inheritdoc cref="AssignProject"/>
    public Task AssignProjectAsync(Guid id, string? project) => ApplyAsync(CreateAssignProjectOperation(id, project));

    /// <inheritdoc cref="SetDueDate"/>
    public Task SetDueDateAsync(Guid id, DateOnly? dueDate) => ApplyAsync(CreateSetDueDateOperation(id, dueDate));

    /// <summary>
    /// この呼び出しまでに受け付けた更新が、保存と一覧への反映を終えるまで待つ。
    /// 個々の操作の失敗は、その操作が返した Task で受け取る。
    /// </summary>
    public Task WaitForPendingOperationsAsync()
    {
        lock (operationQueueLock)
        {
            return operationTail;
        }
    }

    /// <summary>
    /// 順番を待ってから最新の一覧を複製し、保存に成功したときだけ採用する。
    /// </summary>
    private async Task ApplyAsync(Func<TaskBoard, bool> operation)
    {
        (Task previous, TaskCompletionSource completion) = ReserveOperation(asynchronous: true);
        try
        {
            await previous;
            TaskBoard copy = Board.Clone();
            if (!operation(copy))
            {
                return;
            }

            // SQLite のロック待ちで画面を止めない。Core の操作と Board の採用は呼び出し元で行う。
            await Task.Run(() => repository.Save(copy));
            Board = copy;
        }
        finally
        {
            // 操作が失敗しても次の操作へ進める。例外は、この操作の Task だけで伝える。
            // この後処理も、呼び出し元（画面のスレッド）へ戻って実行される。
            lock (operationQueueLock)
            {
                pendingAsyncOperations--;
            }

            completion.SetResult();
        }
    }

    /// <summary>
    /// 同期・非同期の更新を同じ列へ予約する。呼び出し順に、1つずつ更新するためである。
    /// </summary>
    /// <remarks>
    /// 非同期の更新は、保存のあと、呼び出し元（画面のスレッド）へ戻って完了する。
    /// 画面のスレッドから同期のメソッドを呼んで、その完了を待つと、戻る先が塞がれ、いつまでも終わらない（レビュー C-001）。
    /// そのため、非同期の更新が残っている間は、同期のメソッドを待たずに拒否する。
    /// </remarks>
    /// <param name="asynchronous">非同期の更新なら true、同期のメソッドなら false。</param>
    /// <exception cref="InvalidOperationException">非同期の更新が残っている間に、同期のメソッドから予約したとき。</exception>
    private (Task Previous, TaskCompletionSource Completion) ReserveOperation(bool asynchronous)
    {
        lock (operationQueueLock)
        {
            if (asynchronous)
            {
                pendingAsyncOperations++;
            }
            else if (pendingAsyncOperations > 0)
            {
                // 待ち列には、まだ何も足していない。拒否しても、後続の更新に影響しない
                throw new InvalidOperationException(
                    "非同期の更新が終わっていないため、同期のメソッドは呼べません。Async で終わるメソッドを使ってください。");
            }

            Task previous = operationTail;
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            operationTail = completion.Task;
            return (previous, completion);
        }
    }
}
