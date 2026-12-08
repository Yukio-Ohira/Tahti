using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// <see cref="TaskSnapshot"/> の整合性の確認（<see cref="TaskSnapshot.EnsureConsistent"/>）と、
/// <see cref="TaskItem"/> との往復を、要件3章の状態の遷移に沿って確かめる。
/// </summary>
public sealed class TaskSnapshotTests
{
    private static readonly DateTimeOffset StartTime = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly FixedTimeProvider clock = new(StartTime);

    private static TaskSnapshot Snapshot(
        TaskState state,
        DateTimeOffset? startedAt = null,
        DateTimeOffset? completedAt = null,
        TaskState? resumeState = null,
        TaskState? restoreState = null)
    {
        return new TaskSnapshot(Guid.NewGuid(), state, null, startedAt, completedAt, resumeState, restoreState);
    }

    /// <summary>
    /// 実際の操作で作ったタスクは、どの経路でも、整合性の確認に合格し、往復しても同じ値になることを確かめる。
    /// 整合性の規則が、実際の遷移より厳しすぎないことの確認になる。
    /// </summary>
    /// <param name="path">状態の遷移の経路。操作を、カンマで区切る。</param>
    [Theory]
    [InlineData("")]
    [InlineData("start")]
    [InlineData("hold")]
    [InlineData("start,hold")]
    [InlineData("complete")]
    [InlineData("start,complete")]
    [InlineData("cancel")]
    [InlineData("start,cancel")]
    [InlineData("hold,cancel")]
    [InlineData("start,hold,cancel")]
    [InlineData("hold,resume")]
    [InlineData("start,hold,resume")]
    [InlineData("start,hold,resume,complete")]
    [InlineData("complete,restore")]
    [InlineData("start,complete,restore")]
    [InlineData("cancel,restore")]
    [InlineData("hold,cancel,restore")]
    [InlineData("start,hold,cancel,restore")]
    [InlineData("start,hold,cancel,restore,resume")]
    [InlineData("start,hold,cancel,restore,resume,complete")]
    [InlineData("start,complete,restore,hold,cancel,restore,resume,complete")]
    public void 実際の操作で作ったタスクは_整合性の確認に合格し_往復しても同じ値になる(string path)
    {
        var task = new TaskItem(clock);
        foreach (string step in path.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (step)
            {
                case "start": task.Start(); break;
                case "hold": task.Hold(); break;
                case "resume": task.Resume(); break;
                case "complete": task.Complete(); break;
                case "cancel": task.Cancel(); break;
                case "restore": task.Restore(); break;
                default: throw new ArgumentException("未知の操作です: " + step);
            }

            clock.Advance(TimeSpan.FromMinutes(5));
        }

        TaskSnapshot snapshot = task.ToSnapshot();
        snapshot.EnsureConsistent();
        TaskItem restored = TaskItem.FromSnapshot(snapshot, clock);

        Assert.Equal(snapshot, restored.ToSnapshot());
    }

    /// <summary>
    /// 作り直したタスクは、その後の操作を、元のタスクと同じように行えることを確かめる。
    /// </summary>
    [Fact]
    public void 作り直したタスクは_その後の操作を元と同じように行える()
    {
        var original = new TaskItem(clock);
        original.Start();
        original.Hold();
        original.Cancel();

        TaskItem restored = TaskItem.FromSnapshot(original.ToSnapshot(), clock);
        restored.Restore();
        restored.Resume();

        Assert.Equal(TaskState.InProgress, restored.State);
        Assert.Null(restored.ResumeState);
        Assert.Null(restored.RestoreState);
    }

    /// <summary>
    /// 新しく作ったタスクは、識別子が重ならず、作り直したタスクは、識別子を引き継ぐことを確かめる。
    /// </summary>
    [Fact]
    public void 識別子は重ならず_作り直しても引き継がれる()
    {
        var first = new TaskItem(clock);
        var second = new TaskItem(clock);
        Assert.NotEqual(first.Id, second.Id);

        TaskItem restored = TaskItem.FromSnapshot(first.ToSnapshot(), clock);
        Assert.Equal(first.Id, restored.Id);
    }

    /// <summary>
    /// 状態の遷移の規則に合わない値は、整合性の確認で拒否されることを確かめる。
    /// どの規則が破られても、同じ種類の例外になる。
    /// </summary>
    /// <param name="description">破られる規則の説明。失敗したときに、どの規則かが分かる。</param>
    /// <param name="snapshot">規則に合わない値。</param>
    [Theory]
    [MemberData(nameof(InconsistentSnapshots))]
    public void 規則に合わない値は拒否される(string description, TaskSnapshot snapshot)
    {
        Assert.Throws<InvalidTaskSnapshotException>(snapshot.EnsureConsistent);
        Assert.Throws<InvalidTaskSnapshotException>(() => TaskItem.FromSnapshot(snapshot, clock));
        Assert.NotNull(description);
    }

    /// <summary>
    /// 規則に合わない値の一覧。状態ごとに、持てない値と、必要な値が欠けた場合を並べる。
    /// </summary>
    public static TheoryData<string, TaskSnapshot> InconsistentSnapshots()
    {
        DateTimeOffset t = StartTime;
        var data = new TheoryData<string, TaskSnapshot>
        {
            // 着手前: 何も持てない
            { "着手前が着手日時を持つ", Snapshot(TaskState.NotStarted, startedAt: t) },
            { "着手前が完了日時を持つ", Snapshot(TaskState.NotStarted, completedAt: t) },
            { "着手前が再開先を持つ", Snapshot(TaskState.NotStarted, resumeState: TaskState.NotStarted) },
            { "着手前が復帰先を持つ", Snapshot(TaskState.NotStarted, restoreState: TaskState.NotStarted) },

            // 着手中: 着手日時が必要で、ほかは持てない
            { "着手中が着手日時を持たない", Snapshot(TaskState.InProgress) },
            { "着手中が完了日時を持つ", Snapshot(TaskState.InProgress, startedAt: t, completedAt: t) },
            { "着手中が再開先を持つ", Snapshot(TaskState.InProgress, startedAt: t, resumeState: TaskState.InProgress) },
            { "着手中が復帰先を持つ", Snapshot(TaskState.InProgress, startedAt: t, restoreState: TaskState.InProgress) },

            // 保留: 再開先（着手前または着手中）が必要
            { "保留が再開先を持たない", Snapshot(TaskState.OnHold) },
            { "保留の再開先が保留", Snapshot(TaskState.OnHold, resumeState: TaskState.OnHold) },
            { "保留の再開先が完了", Snapshot(TaskState.OnHold, resumeState: TaskState.Completed) },
            { "再開先が着手中の保留が、着手日時を持たない", Snapshot(TaskState.OnHold, resumeState: TaskState.InProgress) },
            { "再開先が着手前の保留が、着手日時を持つ", Snapshot(TaskState.OnHold, startedAt: t, resumeState: TaskState.NotStarted) },
            { "保留が完了日時を持つ", Snapshot(TaskState.OnHold, completedAt: t, resumeState: TaskState.NotStarted) },
            { "保留が復帰先を持つ", Snapshot(TaskState.OnHold, resumeState: TaskState.NotStarted, restoreState: TaskState.NotStarted) },

            // 完了: 完了日時と復帰先が必要
            { "完了が完了日時を持たない", Snapshot(TaskState.Completed, restoreState: TaskState.NotStarted) },
            { "完了が復帰先を持たない", Snapshot(TaskState.Completed, completedAt: t) },
            { "完了の復帰先が完了", Snapshot(TaskState.Completed, completedAt: t, restoreState: TaskState.Completed) },
            { "完了の復帰先が中止", Snapshot(TaskState.Completed, completedAt: t, restoreState: TaskState.Cancelled) },
            // 保留からは直接完了できないため、完了の復帰先は保留にならない（要件3章）。戻すと再開先のない保留になる
            { "完了の復帰先が保留", Snapshot(TaskState.Completed, completedAt: t, restoreState: TaskState.OnHold) },
            { "完了の復帰先が保留で、再開先を持つ", Snapshot(TaskState.Completed, completedAt: t, resumeState: TaskState.NotStarted, restoreState: TaskState.OnHold) },
            { "復帰先が着手中の完了が、着手日時を持たない", Snapshot(TaskState.Completed, completedAt: t, restoreState: TaskState.InProgress) },
            { "復帰先が着手前の完了が、着手日時を持つ", Snapshot(TaskState.Completed, startedAt: t, completedAt: t, restoreState: TaskState.NotStarted) },
            { "完了が再開先を持つ", Snapshot(TaskState.Completed, completedAt: t, resumeState: TaskState.NotStarted, restoreState: TaskState.NotStarted) },

            // 中止: 復帰先が必要で、完了日時は持てない
            { "中止が復帰先を持たない", Snapshot(TaskState.Cancelled) },
            { "中止が完了日時を持つ", Snapshot(TaskState.Cancelled, completedAt: t, restoreState: TaskState.NotStarted) },
            { "中止の復帰先が中止", Snapshot(TaskState.Cancelled, restoreState: TaskState.Cancelled) },
            { "復帰先が着手中の中止が、着手日時を持たない", Snapshot(TaskState.Cancelled, restoreState: TaskState.InProgress) },
            { "復帰先が着手前の中止が、着手日時を持つ", Snapshot(TaskState.Cancelled, startedAt: t, restoreState: TaskState.NotStarted) },
            { "復帰先が着手前の中止が、再開先を持つ", Snapshot(TaskState.Cancelled, resumeState: TaskState.NotStarted, restoreState: TaskState.NotStarted) },
            { "復帰先が保留の中止が、再開先を持たない", Snapshot(TaskState.Cancelled, restoreState: TaskState.OnHold) },
            { "復帰先が保留で再開先が着手中の中止が、着手日時を持たない", Snapshot(TaskState.Cancelled, resumeState: TaskState.InProgress, restoreState: TaskState.OnHold) },
            { "復帰先が保留で再開先が着手前の中止が、着手日時を持つ", Snapshot(TaskState.Cancelled, startedAt: t, resumeState: TaskState.NotStarted, restoreState: TaskState.OnHold) },
            { "未知の状態", Snapshot((TaskState)99) },
        };
        return data;
    }
}
