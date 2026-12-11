namespace Tahti.Core.Tasks;

/// <summary>
/// 1件のタスク。状態と、状態の遷移に伴って記録する日時と戻り先を持つ。
/// </summary>
/// <remarks>
/// <para>
/// 状態の遷移は、要件3章に従う。許されない遷移を試みると <see cref="InvalidTaskTransitionException"/> を投げる。
/// 画面は、許された操作だけを出す前提であり、この例外はプログラムの誤りを早く見つけるためのものである。
/// </para>
/// <para>
/// 戻り先は、保留からの再開先（<see cref="ResumeState"/>）と、履歴からの復帰先（<see cref="RestoreState"/>）の2つを持つ。
/// 保留中に中止したタスクは、両方を同時に必要とするためである（要件4章の受け入れ条件）。
/// </para>
/// <para>
/// 案件（Project）は持つ。並び順は <see cref="PriorityOrder"/> が持つ。本文、期限、秘密のメモなどは、まだ持たない。それぞれの機能を作るときに足す。
/// </para>
/// </remarks>
public sealed class TaskItem
{
    private readonly TimeProvider timeProvider;

    /// <summary>
    /// 着手前のタスクを作る。
    /// </summary>
    /// <param name="timeProvider">着手日時、完了日時、中止日時を記録するときの、現在時刻の取得先。テストでは時刻を固定したものを渡す。</param>
    public TaskItem(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        this.timeProvider = timeProvider;
        Id = Guid.NewGuid();
        State = TaskState.NotStarted;
    }

    /// <summary>
    /// 保存した値から、タスクを作り直す。
    /// </summary>
    /// <param name="snapshot">保存した値。</param>
    /// <param name="timeProvider">この後の操作で、着手日時、完了日時、中止日時を記録するときの、現在時刻の取得先。</param>
    /// <returns>保存した値と同じ内容のタスク。</returns>
    /// <exception cref="InvalidTaskSnapshotException">保存した値が、状態の遷移の規則と矛盾するとき。</exception>
    public static TaskItem FromSnapshot(TaskSnapshot snapshot, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(timeProvider);
        snapshot.EnsureConsistent();

        var task = new TaskItem(timeProvider)
        {
            Id = snapshot.Id,
            State = snapshot.State,
            StartedAt = snapshot.StartedAt,
            CompletedAt = snapshot.CompletedAt,
            CancelledAt = snapshot.CancelledAt,
            ResumeState = snapshot.ResumeState,
            RestoreState = snapshot.RestoreState,
            Title = snapshot.Title,
            DueDate = snapshot.DueDate,
        };
        task.AssignProject(snapshot.Project);
        task.Memo = SecretMemo.FromSnapshot(snapshot.MemoText, snapshot.MemoDraftText);
        return task;
    }

    /// <summary>
    /// 現在の値を、保存用の値として取り出す。
    /// </summary>
    /// <returns>保存する値。</returns>
    public TaskSnapshot ToSnapshot()
    {
        return new TaskSnapshot(
            Id, State, Project, StartedAt, CompletedAt, ResumeState, RestoreState, Title, DueDate, CancelledAt,
            MemoText: Memo.SavedText,
            MemoDraftText: Memo.DraftText);
    }

    /// <summary>
    /// タスクを識別する値。保存するときのキーになる。作ったときに決まり、変わらない。
    /// </summary>
    public Guid Id { get; private init; }

    /// <summary>現在の状態。</summary>
    public TaskState State { get; private set; }

    /// <summary>
    /// 着手した日時。着手前のままのタスクと、着手前から直接完了したタスクは null。
    /// </summary>
    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>
    /// 完了した日時。完了のタスクだけが持つ。一覧へ戻すと消え、再び完了したときに新しい日時を記録する。
    /// </summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>
    /// 中止した日時。中止のタスクだけが持つ。一覧へ戻すと消え、再び中止したときに新しい日時を記録する。
    /// </summary>
    /// <remarks>
    /// 履歴で、完了と中止を混ぜて新しい順に並べ、中止の行に日付を出すために持つ（要件2.4、4章）。
    /// 完了日時（<see cref="CompletedAt"/>）とは別の項目にする。今週の完了件数が、中止を数えないようにするため。
    /// </remarks>
    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>
    /// 保留から再開したときに戻る状態（着手前または着手中）。保留にしたときに記録し、再開すると消す。
    /// </summary>
    /// <remarks>保留中に中止したタスクでは、一覧へ戻して再開するときのために、中止の間も残る。</remarks>
    public TaskState? ResumeState { get; private set; }

    /// <summary>
    /// 履歴から一覧へ戻したときに戻る状態（完了または中止にする直前の状態）。完了と中止のタスクだけが持つ。
    /// </summary>
    public TaskState? RestoreState { get; private set; }

    /// <summary>
    /// 案件名。null は未分類。案件は入力時に指定せず、後から割り当てる（要件2.3）。
    /// </summary>
    public string? Project { get; private set; }

    /// <summary>
    /// 本文。入力で必ず指定する（要件2.3）。作り方によっては空のままのタスクがある（<see cref="TaskBoard"/> は空を拒否する）。
    /// </summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>
    /// 期限。任意入力で、設定していないときは null（要件2.3）。通知はしない。
    /// </summary>
    public DateOnly? DueDate { get; private set; }

    /// <summary>
    /// 秘密のメモ（要件2.5）。保存済みの本文と、保存していない下書きを持つ。
    /// </summary>
    /// <remarks>
    /// 一覧と履歴の値には含めない。メモの画面と、保存だけが使う（要件2.2、2.4、2.6）。
    /// 値を変えるのは、<see cref="SecretMemo"/> の操作（編集、保存、破棄）を通す。
    /// </remarks>
    public SecretMemo Memo { get; private set; } = SecretMemo.FromSaved(null);


    /// <summary>
    /// 本文を変える。前後の空白を取り除く。空になる変更は拒否する。
    /// </summary>
    /// <param name="title">新しい本文。</param>
    /// <exception cref="ArgumentException">前後の空白を除くと空になるとき。</exception>
    public void ChangeTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        string trimmed = title.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("本文は空にできません。", nameof(title));
        }

        Title = trimmed;
    }

    /// <summary>
    /// 期限を設定する、または解除する（null）。状態は変えず、優先順の位置も変えない（要件2.3）。
    /// </summary>
    /// <param name="dueDate">期限。解除するなら null。</param>
    public void SetDueDate(DateOnly? dueDate)
    {
        DueDate = dueDate;
    }

    /// <summary>
    /// 案件を割り当てる、または変える。優先順での位置は変えない（要件2.3）。
    /// </summary>
    /// <param name="project">案件名。前後の空白は取り除く。空白だけの名前と null は未分類になる。</param>
    /// <remarks>
    /// 案件は、どの状態のタスクでも変えられる。完了・中止のタスクも、履歴の検索で案件名を使うため。
    /// </remarks>
    public void AssignProject(string? project)
    {
        string? trimmed = project?.Trim();
        Project = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// 着手する。着手前から着手中へ進め、着手日時を記録する。
    /// </summary>
    /// <exception cref="InvalidTaskTransitionException">着手前でないとき。</exception>
    public void Start()
    {
        EnsureState(TaskTransition.Start, TaskState.NotStarted);
        State = TaskState.InProgress;
        StartedAt = timeProvider.GetUtcNow();
    }

    /// <summary>
    /// 完了にする。着手前または着手中から完了へ移し、完了日時と、一覧へ戻すときの復帰先を記録する。
    /// </summary>
    /// <remarks>着手前から直接完了したときは、着手日時は空のままになる（要件3章）。保留からは完了にできない。</remarks>
    /// <exception cref="InvalidTaskTransitionException">着手前でも着手中でもないとき。</exception>
    public void Complete()
    {
        EnsureState(TaskTransition.Complete, TaskState.NotStarted, TaskState.InProgress);
        RestoreState = State;
        State = TaskState.Completed;
        CompletedAt = timeProvider.GetUtcNow();
    }

    /// <summary>
    /// 保留にする。着手前または着手中から保留へ移し、再開したときに戻る状態を記録する。
    /// </summary>
    /// <exception cref="InvalidTaskTransitionException">着手前でも着手中でもないとき。</exception>
    public void Hold()
    {
        EnsureState(TaskTransition.Hold, TaskState.NotStarted, TaskState.InProgress);
        ResumeState = State;
        State = TaskState.OnHold;
    }

    /// <summary>
    /// 保留から再開する。保留にする前の状態（着手前または着手中）へ戻し、再開先を消す。
    /// </summary>
    /// <exception cref="InvalidTaskTransitionException">保留でないとき。</exception>
    public void Resume()
    {
        EnsureState(TaskTransition.Resume, TaskState.OnHold);
        State = ResumeState ?? throw new InvalidOperationException("保留のタスクに、再開先がありません。");
        ResumeState = null;
    }

    /// <summary>
    /// 中止にする。着手前、着手中、保留から中止へ移し、一覧へ戻すときの復帰先を記録する。
    /// </summary>
    /// <remarks>保留から中止したときは、再開先を残す。一覧へ戻すと保留に戻り、そこから再開できるようにするためである。</remarks>
    /// <exception cref="InvalidTaskTransitionException">着手前、着手中、保留のいずれでもないとき。</exception>
    public void Cancel()
    {
        EnsureState(TaskTransition.Cancel, TaskState.NotStarted, TaskState.InProgress, TaskState.OnHold);
        RestoreState = State;
        State = TaskState.Cancelled;
        CancelledAt = timeProvider.GetUtcNow();
    }

    /// <summary>
    /// 履歴から一覧へ戻す。完了または中止にする直前の状態へ戻し、完了日時、中止日時、復帰先を消す。
    /// </summary>
    /// <remarks>
    /// 期限と着手日時は変えない（要件3章）。直前が保留なら保留へ戻り、さらに再開すると保留前の状態へ戻る。
    /// 戻したタスクを優先順の末尾に置く処理は、並び順を扱う側で行う。
    /// </remarks>
    /// <exception cref="InvalidTaskTransitionException">完了でも中止でもないとき。</exception>
    public void Restore()
    {
        EnsureState(TaskTransition.Restore, TaskState.Completed, TaskState.Cancelled);
        State = RestoreState ?? throw new InvalidOperationException("履歴のタスクに、復帰先がありません。");
        RestoreState = null;
        CompletedAt = null;
        CancelledAt = null;
    }

    /// <summary>
    /// 現在の状態が、操作を実行できる状態のいずれかであることを確かめる。
    /// </summary>
    private void EnsureState(TaskTransition transition, params TaskState[] allowedStates)
    {
        if (!allowedStates.Contains(State))
        {
            throw new InvalidTaskTransitionException(transition, State);
        }
    }
}
