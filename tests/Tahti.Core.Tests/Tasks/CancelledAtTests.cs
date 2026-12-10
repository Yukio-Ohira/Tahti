using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 中止日時（<see cref="TaskItem.CancelledAt"/>）を確かめる。要件2.4、3章、4章。
/// 履歴で、完了と中止を混ぜて新しい順に並べ、中止の行に日付を出すために持つ。
/// </summary>
public sealed class CancelledAtTests
{
    private static readonly DateTimeOffset StartTime = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly FixedTimeProvider clock = new(StartTime);

    /// <summary>
    /// 中止にしたとき、中止日時を記録し、完了日時は持たないことを確かめる。
    /// </summary>
    [Fact]
    public void 中止にすると_中止日時を記録し_完了日時は持たない()
    {
        var task = new TaskItem(clock);

        task.Cancel();

        Assert.Equal(StartTime, task.CancelledAt);
        Assert.Null(task.CompletedAt);
    }

    /// <summary>
    /// 完了にしたとき、中止日時を持たないことを確かめる。中止日時は中止のタスクだけが持つ。
    /// </summary>
    [Fact]
    public void 完了にしても_中止日時は持たない()
    {
        var task = new TaskItem(clock);

        task.Complete();

        Assert.Null(task.CancelledAt);
        Assert.Equal(StartTime, task.CompletedAt);
    }

    /// <summary>
    /// 一覧へ戻すと、中止日時が消えることを確かめる（要件3章: 戻すときは、完了日または中止日を消す）。
    /// </summary>
    [Fact]
    public void 中止から一覧へ戻すと_中止日時が消える()
    {
        var task = new TaskItem(clock);
        task.Cancel();

        task.Restore();

        Assert.Null(task.CancelledAt);
        Assert.Equal(TaskState.NotStarted, task.State);
    }

    /// <summary>
    /// 戻してから再び中止すると、新しい中止日時が記録されることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 戻してから再び中止すると_新しい中止日時が記録される()
    {
        var task = new TaskItem(clock);
        task.Cancel();
        task.Restore();
        clock.Advance(TimeSpan.FromDays(3));

        task.Cancel();

        Assert.Equal(StartTime.AddDays(3), task.CancelledAt);
    }

    /// <summary>
    /// 保留から中止して戻し、再開すると、中止日時が消えたままであることを確かめる。
    /// 保留を経由する流れでも、中止日時が残らない。
    /// </summary>
    [Fact]
    public void 保留から中止して戻し再開しても_中止日時は残らない()
    {
        var task = new TaskItem(clock);
        task.Start();
        task.Hold();
        task.Cancel();
        Assert.NotNull(task.CancelledAt);

        task.Restore();
        task.Resume();

        Assert.Null(task.CancelledAt);
        Assert.Equal(TaskState.InProgress, task.State);
    }

    /// <summary>
    /// 中止のタスクは、今週の完了件数に数えないことを確かめる。
    /// 中止日時を持たせたことで、完了日時のように今週の件数に混ざらないことの確認。
    /// </summary>
    [Fact]
    public void 中止のタスクは_今週の完了件数に数えない()
    {
        var done = new TaskItem(clock);
        done.Complete();
        var cancelled = new TaskItem(clock);
        cancelled.Cancel();

        ListFooter footer = ListFooter.Count([done, cancelled], new DateOnly(2026, 12, 2), Jst);

        Assert.Equal(1, footer.CompletedThisWeekCount);
    }

    /// <summary>
    /// 中止日時を持つ中止のタスクを、保存用の値へ取り出して作り直すと、同じ中止日時になることを確かめる。
    /// </summary>
    [Fact]
    public void 保存用の値に取り出して作り直しても_中止日時が保たれる()
    {
        var task = new TaskItem(clock);
        task.Start();
        task.Cancel();

        TaskItem restored = TaskItem.FromSnapshot(task.ToSnapshot(), clock);

        Assert.Equal(task.CancelledAt, restored.CancelledAt);
        Assert.Equal(TaskState.Cancelled, restored.State);
    }

    /// <summary>
    /// 中止日時のない中止のタスク（保存の版 2 以前に中止したもの）も、受け入れることを確かめる。
    /// 必須にすると、移行したデータが読み込めず、起動が止まるため。
    /// </summary>
    [Fact]
    public void 中止日時のない中止のタスクも_受け入れる()
    {
        var snapshot = new TaskSnapshot(Guid.NewGuid(), TaskState.Cancelled, null, null, null, null, TaskState.NotStarted);

        TaskItem task = TaskItem.FromSnapshot(snapshot, clock);

        Assert.Equal(TaskState.Cancelled, task.State);
        Assert.Null(task.CancelledAt);
    }

    /// <summary>
    /// 中止のタスク以外が中止日時を持つ値は、拒否することを確かめる。保存データの食い違いを、黙って受け入れないため。
    /// </summary>
    /// <param name="state">中止日時を持たせる状態。</param>
    [Theory]
    [InlineData(TaskState.NotStarted)]
    [InlineData(TaskState.InProgress)]
    [InlineData(TaskState.OnHold)]
    [InlineData(TaskState.Completed)]
    public void 中止のタスク以外が中止日時を持つ値は_拒否する(TaskState state)
    {
        TaskSnapshot snapshot = state switch
        {
            TaskState.NotStarted => new(Guid.NewGuid(), state, null, null, null, null, null, CancelledAt: StartTime),
            TaskState.InProgress => new(Guid.NewGuid(), state, null, StartTime, null, null, null, CancelledAt: StartTime),
            TaskState.OnHold => new(Guid.NewGuid(), state, null, null, null, TaskState.NotStarted, null, CancelledAt: StartTime),
            _ => new(Guid.NewGuid(), state, null, null, StartTime, null, TaskState.NotStarted, CancelledAt: StartTime),
        };

        Assert.Throws<InvalidTaskSnapshotException>(snapshot.EnsureConsistent);
    }
}
