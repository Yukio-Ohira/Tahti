using Tahti.Core.Tasks;

namespace Tahti.Storage;

/// <summary>
/// 一覧の画面の、操作の窓口（読み込み、操作、保存）。
/// </summary>
/// <remarks>
/// <para>
/// 画面は、この窓口を通して操作する。画面に保存の手順を書かないためである。WPF の型には依存せず、画面なしでテストできる。
/// </para>
/// <para>
/// 操作のたびに、一覧を保存する（要件4章）。操作は、一覧の複製に行い、保存に成功したときだけ、複製を表示する一覧にする。
/// 保存に失敗したら、表示している一覧は操作前のまま残り、例外（<see cref="SaveFailedException"/>）を外へ伝える。画面は理由を出す。失敗を黙って握りつぶさない。
/// </para>
/// <para>
/// 更新は呼び出した順に行う。画面からは、保存中も画面を操作できるように、Async で終わるメソッドを使う。
/// 同期のメソッドは、それ以前の更新が終わるまで呼び出し元を待たせるため、画面のスレッドからは呼び出さない。
/// </para>
/// <para>
/// 非同期の更新は、保存のあと、呼び出し元のスレッドへ戻って完了する。非同期の更新が残っている間に同期のメソッドを呼ぶと、
/// 戻る先のスレッドを塞いで止まり得る。そのため、同期のメソッドは、待たずに <see cref="InvalidOperationException"/> で拒否する。
/// 非同期の更新が残っていないときの同期のメソッドは、従来どおり使える（レビュー C-001）。
/// </para>
/// </remarks>
public sealed partial class ListSession
{
    private readonly TaskRepository repository;
    private readonly TimeProvider timeProvider;
    private readonly TimeZoneInfo timeZone;

    /// <summary>
    /// 窓口を作り、保存先を読み込む。読み込めなければ、例外を投げ、保存先には何も書かない。
    /// </summary>
    /// <param name="databasePath">SQLite のファイルのパス。</param>
    /// <param name="timeProvider">現在時刻の取得先。本番ではシステムの時刻を渡す。</param>
    /// <param name="timeZone">今日と完了日時の日付を決めるタイムゾーン。通常は <see cref="TimeZoneInfo.Local"/>。</param>
    /// <exception cref="InvalidDataException">保存したデータの形式が想定と違うとき。</exception>
    /// <exception cref="InvalidTaskSnapshotException">保存した値が、状態の遷移の規則に合わないとき。</exception>
    public ListSession(string databasePath, TimeProvider timeProvider, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(timeZone);
        this.timeProvider = timeProvider;
        this.timeZone = timeZone;
        repository = new TaskRepository(databasePath);

        // 読み込みの失敗は、ここで例外になる。その場合、保存は一度も行わない（上書きしない）
        Board = repository.LoadBoard(timeProvider);
    }

    /// <summary>
    /// 表示している一覧。操作は、この窓口のメソッドで行う。
    /// 操作に成功して保存できたときに、操作後の一覧に差し替わる。保存に失敗したときは、操作前のまま残る。
    /// </summary>
    public TaskBoard Board { get; private set; }

    /// <summary>
    /// 今日の日付（利用者のタイムゾーン）。
    /// </summary>
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);

    /// <summary>
    /// 表示の値を作る。
    /// </summary>
    /// <param name="view">表示の切り替え。</param>
    public ListScreenModel Model(ListViewMode view) => ListScreenModel.Create(Board, view, Today, timeZone);

    /// <summary>
    /// 履歴の表示の値を作る（要件2.4）。完了と中止のタスクを、検索語と絞り込みに従って、新しい順に並べる。
    /// </summary>
    /// <param name="query">検索語。本文と案件名に対して探す。空なら検索しない。</param>
    /// <param name="filter">絞り込み（すべて、完了、中止）。</param>
    public HistoryModel History(string query, HistoryFilter filter) => HistoryModel.Create(Board, query, filter, Today, timeZone);

    /// <summary>
    /// 秘密のメモの画面の値を作る（要件2.5）。対象のタスクが一覧（または履歴）にないときは null。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <param name="saveFailed">直前の「保存」が失敗したか。</param>
    public MemoView? Memo(Guid id, bool saveFailed = false)
    {
        TaskItem? task = Board.Tasks.FirstOrDefault(item => item.Id == id);
        return task is null ? null : MemoView.Create(task, saveFailed);
    }

    /// <summary>
    /// 本文を指定して、新しいタスクを末尾に加え、保存する（要件2.3）。
    /// </summary>
    /// <param name="title">本文。空なら拒否する。</param>
    /// <exception cref="ArgumentException">本文が空のとき。</exception>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void AddTask(string title) => Apply(CreateAddTaskOperation(title));

    /// <summary>
    /// 次の操作（行のボタン）を行い、保存する。
    /// </summary>
    /// <param name="id">行のタスクの識別子。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void AdvanceNext(Guid id) => Apply(CreateAdvanceNextOperation(id));

    /// <summary>
    /// 優先順の表示で、1つ上へ動かし、保存する。動かせなければ何もしない。
    /// </summary>
    /// <param name="id">行のタスクの識別子。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void MoveUp(Guid id) => Apply(CreateMoveUpOperation(id));

    /// <summary>
    /// 優先順の表示で、1つ下へ動かし、保存する。動かせなければ何もしない。
    /// </summary>
    /// <param name="id">行のタスクの識別子。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void MoveDown(Guid id) => Apply(CreateMoveDownOperation(id));

    /// <summary>
    /// 案件ごとの表示で、同じ案件の中で1つ上へ動かし、保存する。動かせなければ何もしない。
    /// </summary>
    /// <param name="id">行のタスクの識別子。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void MoveUpInProject(Guid id) => Apply(CreateMoveUpInProjectOperation(id));

    /// <summary>
    /// 案件ごとの表示で、同じ案件の中で1つ下へ動かし、保存する。動かせなければ何もしない。
    /// </summary>
    /// <param name="id">行のタスクの識別子。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void MoveDownInProject(Guid id) => Apply(CreateMoveDownInProjectOperation(id));

    /// <summary>
    /// ドラッグで、対象のタスクの前後へ移動できるかを返す。表示と移動の規則は Core に任せる。
    /// </summary>
    /// <param name="movedId">動かすタスクの識別子。</param>
    /// <param name="targetId">移動先の基準になるタスクの識別子。</param>
    /// <param name="view">ドラッグを始めた一覧の表示。</param>
    /// <returns>現在の一覧で移動できれば true。対象が見つからない場合は false。</returns>
    public bool CanMoveRelative(Guid movedId, Guid targetId, ListViewMode view)
    {
        TaskItem? moved = Board.Tasks.FirstOrDefault(task => task.Id == movedId);
        TaskItem? target = Board.Tasks.FirstOrDefault(task => task.Id == targetId);
        return moved is not null && target is not null && Board.CanMoveRelative(moved, target, view);
    }

    /// <summary>
    /// 対象のタスクの前または後ろへ移動し、保存する（要件2.2）。
    /// 移動できない場合や順序が変わらない場合は、保存も一覧の差し替えもしない。
    /// </summary>
    /// <param name="movedId">動かすタスクの識別子。</param>
    /// <param name="targetId">移動先の基準になるタスクの識別子。</param>
    /// <param name="view">ドラッグを始めた一覧の表示。</param>
    /// <param name="before">対象の前へ入れるなら true、後ろへ入れるなら false。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void MoveRelative(Guid movedId, Guid targetId, ListViewMode view, bool before) =>
        Apply(CreateMoveRelativeOperation(movedId, targetId, view, before));

    /// <summary>
    /// 詳細の「完了」を行い、保存する。着手前は、着手中を経ずに直接完了にする（着手日時は空のまま）。
    /// 着手中は完了にし、着手日時は残す。完了したタスクは一覧から外れる（要件3章）。
    /// </summary>
    /// <remarks>
    /// 一覧の行の次の操作（<see cref="AdvanceNext"/>）とは違い、状態によらず完了する。着手前から直接完了する操作は、詳細から行うと決めている（要件8章）。
    /// 保留からは直接完了できないため、<see cref="InvalidTaskTransitionException"/> になる。
    /// </remarks>
    /// <param name="id">タスクの識別子。</param>
    /// <exception cref="InvalidTaskTransitionException">保留など、直接完了できない状態のとき。</exception>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void CompleteDirectly(Guid id) => Apply(CreateCompleteDirectlyOperation(id));

    /// <summary>
    /// 詳細の「保留」を行い、保存する。優先順の位置は変えない（要件3章）。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <exception cref="InvalidTaskTransitionException">保留にできない状態のとき（規則は <see cref="DetailActionRule"/>）。</exception>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void Hold(Guid id) => Apply(CreateHoldOperation(id));

    /// <summary>
    /// 詳細の「再開」を行い、保存する。保留にする前の状態（着手前または着手中）に戻る。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <exception cref="InvalidTaskTransitionException">保留でないとき。</exception>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void Resume(Guid id) => Apply(CreateResumeOperation(id));

    /// <summary>
    /// 詳細の「中止」を行い、優先順から外して保存する（要件3章）。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <exception cref="InvalidTaskTransitionException">中止にできない状態のとき。</exception>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void Cancel(Guid id) => Apply(CreateCancelOperation(id));

    /// <summary>
    /// 秘密のメモの下書きを、窓口の一覧に書き込み、保存する（要件2.5）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 下書きは、編集のたびに保存先へ書き込む。再起動しても、編集中の内容が残るようにするため（要件2.5）。
    /// 下書きは、保存済みの一覧（一覧の並び、状態、案件）を変えない。
    /// </para>
    /// <para>
    /// 保存に失敗したときは、<see cref="SaveFailedException"/> を外へ伝える。一覧は操作前のままなので、
    /// 画面は、編集中の文字を保ったまま、同じ操作を再試行できる（要件10章）。
    /// </para>
    /// </remarks>
    /// <param name="id">タスクの識別子。</param>
    /// <param name="text">編集後の本文。保存済みと同じなら、下書きは作られない。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。</exception>
    public void EditMemo(Guid id, string text) => Apply(CreateEditMemoOperation(id, text));

    /// <summary>
    /// 秘密のメモの下書きを保存済みの本文にし、保存する（「保存」、要件2.5）。下書きがなければ、何もしない。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。下書きは残るので、再試行できる。</exception>
    public void CommitMemo(Guid id) => Apply(CreateCommitMemoOperation(id));

    /// <summary>
    /// 秘密のメモの下書きを破棄し、保存する（「下書きを破棄」、要件2.5）。保存済みの本文は変わらない。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。</exception>
    public void DiscardMemoDraft(Guid id) => Apply(CreateDiscardMemoDraftOperation(id));

    /// <summary>
    /// 履歴の「一覧へ戻す」を行い、保存する（要件2.4、3章）。
    /// </summary>
    /// <remarks>
    /// 完了または中止にする直前の状態へ戻し、優先順の末尾に置く。完了日または中止日は消え、期限は変えない。
    /// 直前が保留なら保留に戻る。状態の戻し方と並びの更新は、1回の保存で整合させる（要件4章）。
    /// </remarks>
    /// <param name="id">履歴のタスクの識別子。</param>
    /// <exception cref="InvalidTaskTransitionException">完了でも中止でもないとき（履歴にないタスク）。</exception>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void RestoreToList(Guid id) => Apply(CreateRestoreToListOperation(id));

    /// <summary>
    /// 詳細で案件を割り当て（または変え）、保存する。優先順の位置は変えない（要件2.3）。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <param name="project">案件名。空白だけ、または null は未分類になる。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void AssignProject(Guid id, string? project) => Apply(CreateAssignProjectOperation(id, project));

    /// <summary>
    /// 詳細で期限を設定する、または解除（null）して、保存する（要件2.3）。
    /// </summary>
    /// <param name="id">タスクの識別子。</param>
    /// <param name="dueDate">期限。解除するなら null。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。一覧は操作前のまま残る。</exception>
    public void SetDueDate(Guid id, DateOnly? dueDate) => Apply(CreateSetDueDateOperation(id, dueDate));

    /// <summary>
    /// 操作を、一覧の複製に行い、保存に成功したときだけ、複製を表示する一覧にする。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 保存に失敗したときは、複製を捨てる。表示している一覧（<see cref="Board"/>）は操作前のまま残るため、
    /// 保存先を読み直さなくても、一覧は保存先と食い違わない。保存先が一時的に読めなくても、同じ操作を安全に再試行できる
    /// （同じ操作が二重に適用されることはない。レビュー R-001）。
    /// </para>
    /// <para>
    /// 操作が何も変えなかったとき（動かせない、など）は、保存も差し替えもしない。
    /// </para>
    /// </remarks>
    /// <param name="operation">複製に行う操作。一覧を変えたら true、何も変えなかったら false を返す。</param>
    /// <exception cref="SaveFailedException">保存に失敗したとき。</exception>
    /// <exception cref="InvalidOperationException">非同期の更新が残っているとき（待つと止まり得るため、待たずに拒否する）。</exception>
    private void Apply(Func<TaskBoard, bool> operation)
    {
        (Task previous, TaskCompletionSource completion) = ReserveOperation(asynchronous: false);
        try
        {
            previous.GetAwaiter().GetResult();
            TaskBoard copy = Board.Clone();
            if (!operation(copy))
            {
                return;
            }

            // 保存に失敗したら、ここで例外になり、Board は操作前のまま残る
            repository.Save(copy);
            Board = copy;
        }
        finally
        {
            completion.SetResult();
        }
    }

    // 同期と非同期で、同じ操作を一覧の複製へ適用する。保存の待ち方だけを変える。
    private static Func<TaskBoard, bool> CreateAddTaskOperation(string title) => board =>
    {
        board.AddTask(title);
        return true;
    };

    private static Func<TaskBoard, bool> CreateAdvanceNextOperation(Guid id) => board =>
    {
        board.AdvanceNext(Find(board, id));
        return true;
    };

    private static Func<TaskBoard, bool> CreateMoveUpOperation(Guid id) => board => board.MoveUp(Find(board, id));

    private static Func<TaskBoard, bool> CreateMoveDownOperation(Guid id) => board => board.MoveDown(Find(board, id));

    private static Func<TaskBoard, bool> CreateMoveUpInProjectOperation(Guid id) => board => board.MoveUpInProject(Find(board, id));

    private static Func<TaskBoard, bool> CreateMoveDownInProjectOperation(Guid id) => board => board.MoveDownInProject(Find(board, id));

    private static Func<TaskBoard, bool> CreateMoveRelativeOperation(Guid movedId, Guid targetId, ListViewMode view, bool before) => board =>
    {
        // 判定時のインスタンスは保持しない。先行する操作の保存が終わった、最新の複製で判定し直す。
        TaskItem? moved = board.Tasks.FirstOrDefault(task => task.Id == movedId);
        TaskItem? target = board.Tasks.FirstOrDefault(task => task.Id == targetId);
        return moved is not null && target is not null && board.MoveRelative(moved, target, view, before);
    };

    private static Func<TaskBoard, bool> CreateCompleteDirectlyOperation(Guid id) => board =>
    {
        board.Complete(Find(board, id));
        return true;
    };

    private static Func<TaskBoard, bool> CreateHoldOperation(Guid id) => board =>
    {
        board.Hold(Find(board, id));
        return true;
    };

    private static Func<TaskBoard, bool> CreateResumeOperation(Guid id) => board =>
    {
        board.Resume(Find(board, id));
        return true;
    };

    private static Func<TaskBoard, bool> CreateCancelOperation(Guid id) => board =>
    {
        board.Cancel(Find(board, id));
        return true;
    };

    private static Func<TaskBoard, bool> CreateEditMemoOperation(Guid id, string text) => board =>
    {
        Find(board, id).Memo.Edit(text);
        return true;
    };

    private static Func<TaskBoard, bool> CreateCommitMemoOperation(Guid id) => board =>
    {
        SecretMemo memo = Find(board, id).Memo;
        if (!memo.HasDraft)
        {
            return false;
        }

        memo.Commit();
        return true;
    };

    private static Func<TaskBoard, bool> CreateDiscardMemoDraftOperation(Guid id) => board =>
    {
        SecretMemo memo = Find(board, id).Memo;
        if (!memo.HasDraft)
        {
            return false;
        }

        memo.Discard();
        return true;
    };

    private static Func<TaskBoard, bool> CreateRestoreToListOperation(Guid id) => board =>
    {
        board.Restore(Find(board, id));
        return true;
    };

    private static Func<TaskBoard, bool> CreateAssignProjectOperation(Guid id, string? project) => board =>
    {
        board.AssignProject(Find(board, id), project);
        return true;
    };

    private static Func<TaskBoard, bool> CreateSetDueDateOperation(Guid id, DateOnly? dueDate) => board =>
    {
        board.SetDueDate(Find(board, id), dueDate);
        return true;
    };

    /// <summary>
    /// 識別子から、一覧のタスクを探す。
    /// </summary>
    /// <param name="board">探す対象の一覧。</param>
    /// <param name="id">タスクの識別子。</param>
    private static TaskItem Find(TaskBoard board, Guid id)
    {
        TaskItem? task = board.Tasks.FirstOrDefault(item => item.Id == id);
        return task ?? throw new ArgumentException("この一覧にないタスクです。", nameof(id));
    }
}
