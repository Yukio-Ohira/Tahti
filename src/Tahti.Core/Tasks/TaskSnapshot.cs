namespace Tahti.Core.Tasks;

/// <summary>
/// タスクを保存するときの値。保存した値から <see cref="TaskItem"/> を作り直すためにも使う。
/// </summary>
/// <remarks>
/// 状態の遷移の規則（要件3章）に合わない組み合わせの値は、<see cref="EnsureConsistent"/> が拒否する。
/// 保存したデータが壊れていたときに、誤った状態のタスクを黙って受け入れないためである。
/// </remarks>
/// <param name="Id">タスクを識別する値。</param>
/// <param name="State">状態。</param>
/// <param name="Project">案件名。null は未分類。</param>
/// <param name="StartedAt">着手した日時。</param>
/// <param name="CompletedAt">完了した日時。</param>
/// <param name="ResumeState">保留から再開したときに戻る状態。</param>
/// <param name="RestoreState">履歴から一覧へ戻したときに戻る状態。</param>
/// <param name="Title">本文。空でもよい（v1 のデータから移行したタスクは空になる）。</param>
/// <param name="DueDate">期限。設定していないときは null。</param>
/// <param name="CancelledAt">中止した日時。中止のタスクだけが持つ。保存の版 2 以前から移行した中止のタスクでは null のことがある。</param>
/// <param name="MemoText">秘密のメモの保存済みの本文。メモがなければ null（空として扱う）。</param>
/// <param name="MemoDraftText">秘密のメモの下書き（保存していない編集）。下書きがなければ null。</param>
public sealed record TaskSnapshot(
    Guid Id,
    TaskState State,
    string? Project,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    TaskState? ResumeState,
    TaskState? RestoreState,
    string Title = "",
    DateOnly? DueDate = null,
    DateTimeOffset? CancelledAt = null,
    string? MemoText = null,
    string? MemoDraftText = null)
{
    /// <summary>
    /// 値の組み合わせが、状態の遷移の規則に合っていることを確かめる。
    /// </summary>
    /// <remarks>
    /// 規則は次のとおり。
    /// <list type="bullet">
    /// <item>着手前は、日時も戻り先も持たない（完了日時と中止日時も持たない）。</item>
    /// <item>着手中は、着手日時を持ち、完了日時、中止日時、戻り先を持たない。</item>
    /// <item>保留は、再開先（着手前または着手中）を持つ。再開先が着手中なら着手日時を持ち、着手前なら持たない。完了日時、中止日時、復帰先を持たない。</item>
    /// <item>完了は、完了日時と復帰先（着手前または着手中）を持ち、再開先を持たない。復帰先が着手中なら着手日時を持ち、着手前なら持たない。保留からは直接完了できないため、復帰先は保留にならない（要件3章）。中止日時を持たない。</item>
    /// <item>中止は、復帰先（着手前、着手中、保留のいずれか）を持ち、完了日時を持たない。復帰先が保留なら再開先を持つ。それ以外は持たない。
    /// 中止日時は持つが、必須にしない（保存の版 2 以前に中止したタスクは、中止日時がない）。</item>
    /// </list>
    /// </remarks>
    /// <exception cref="InvalidTaskSnapshotException">規則に合わないとき。</exception>
    public void EnsureConsistent()
    {
        switch (State)
        {
            case TaskState.NotStarted:
                Require(StartedAt is null, "着手前のタスクは、着手日時を持てません。");
                Require(CompletedAt is null, "着手前のタスクは、完了日時を持てません。");
                Require(CancelledAt is null, "着手前のタスクは、中止日時を持てません。");
                Require(ResumeState is null, "着手前のタスクは、再開先を持てません。");
                Require(RestoreState is null, "着手前のタスクは、復帰先を持てません。");
                break;

            case TaskState.InProgress:
                Require(StartedAt is not null, "着手中のタスクは、着手日時が必要です。");
                Require(CompletedAt is null, "着手中のタスクは、完了日時を持てません。");
                Require(CancelledAt is null, "着手中のタスクは、中止日時を持てません。");
                Require(ResumeState is null, "着手中のタスクは、再開先を持てません。");
                Require(RestoreState is null, "着手中のタスクは、復帰先を持てません。");
                break;

            case TaskState.OnHold:
                Require(ResumeState is TaskState.NotStarted or TaskState.InProgress, "保留のタスクは、再開先（着手前または着手中）が必要です。");
                RequireStartedAtMatches(ResumeState!.Value, "保留");
                Require(CompletedAt is null, "保留のタスクは、完了日時を持てません。");
                Require(CancelledAt is null, "保留のタスクは、中止日時を持てません。");
                Require(RestoreState is null, "保留のタスクは、復帰先を持てません。");
                break;

            case TaskState.Completed:
                Require(CompletedAt is not null, "完了のタスクは、完了日時が必要です。");
                Require(CancelledAt is null, "完了のタスクは、中止日時を持てません。");
                // 完了にできるのは、着手前と着手中だけ。保留からは直接完了できないため、復帰先は保留にならない
                Require(RestoreState is TaskState.NotStarted or TaskState.InProgress, "完了のタスクは、復帰先（着手前または着手中）が必要です。");
                RequireStartedAtMatches(RestoreState!.Value, "完了");
                Require(ResumeState is null, "完了のタスクは、再開先を持てません。");
                break;

            case TaskState.Cancelled:
                // 中止日時は、版 2 以前から移行した中止のタスクでは空のことがあるため、必須にしない（要件4章、保存の移行）
                Require(CompletedAt is null, "中止のタスクは、完了日時を持てません。");
                Require(
                    RestoreState is TaskState.NotStarted or TaskState.InProgress or TaskState.OnHold,
                    "中止のタスクは、復帰先（着手前、着手中、保留のいずれか）が必要です。");
                if (RestoreState == TaskState.OnHold)
                {
                    // 保留中に中止したタスクは、戻して再開するために、再開先が必要。着手日時は、再開先で決まる
                    Require(ResumeState is TaskState.NotStarted or TaskState.InProgress, "保留から中止したタスクは、再開先（着手前または着手中）が必要です。");
                    RequireStartedAtMatches(ResumeState!.Value, "中止");
                }
                else
                {
                    // 着手前または着手中から中止したタスク。着手日時は、復帰先で決まる
                    Require(ResumeState is null, "保留から中止したタスク以外は、再開先を持てません。");
                    RequireStartedAtMatches(RestoreState!.Value, "中止");
                }

                break;

            default:
                throw new InvalidTaskSnapshotException($"未知の状態です: {State}");
        }
    }

    /// <summary>
    /// 戻る先の状態に合わせて、着手日時があるかどうかを確かめる。
    /// 着手中へ戻るなら着手日時が必要で、着手前へ戻るなら持てない。
    /// </summary>
    private void RequireStartedAtMatches(TaskState target, string label)
    {
        if (target == TaskState.InProgress)
        {
            Require(StartedAt is not null, $"{label}のタスクは、着手中へ戻るため、着手日時が必要です。");
        }
        else if (target == TaskState.NotStarted)
        {
            Require(StartedAt is null, $"{label}のタスクは、着手前へ戻るため、着手日時を持てません。");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidTaskSnapshotException(message);
        }
    }
}
