using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 一覧の表示と操作の規則（期限、今週の範囲、次の操作、件数、本文と期限）を、要件2.2、2.3、3章に沿って確かめる。
/// </summary>
public sealed class BoardRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateOnly Today = new(2026, 12, 2);

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly FixedTimeProvider clock = new(Now);

    /// <summary>
    /// 期限は日付だけを出し、同じ年なら MM/dd、別の年なら yyyy/MM/dd にすることを確かめる（B1）。
    /// 切れたかどうかの言葉は付けない（要件2.2）。
    /// </summary>
    [Theory]
    [InlineData(2026, 12, 1, "12/01")]
    [InlineData(2026, 12, 2, "12/02")]
    [InlineData(2026, 12, 10, "12/10")]
    [InlineData(2027, 1, 5, "2027/01/05")]
    public void 期限は日付だけを出す(int year, int month, int day, string expected)
    {
        Assert.Equal(expected, DueDateFormatter.Format(new DateOnly(year, month, day), Today));
    }

    /// <summary>
    /// 期限がないときは、何も出さないことを確かめる。「なし」とも書かない（要件2.2）。
    /// </summary>
    [Fact]
    public void 期限がなければ何も出さない()
    {
        Assert.Null(DueDateFormatter.Format(null, Today));
    }

    /// <summary>
    /// 今週は、月曜日から日曜日までであることを、週の途中と、週の境目（日曜、月曜）で確かめる（要件3章）。
    /// </summary>
    [Theory]
    [InlineData("2026-11-30", "2026-11-30", "2026-12-06")]
    [InlineData("2026-12-02", "2026-11-30", "2026-12-06")]
    [InlineData("2026-12-06", "2026-11-30", "2026-12-06")]
    [InlineData("2026-12-07", "2026-12-07", "2026-12-13")]
    [InlineData("2026-11-29", "2026-11-23", "2026-11-29")]
    public void 今週は月曜日から日曜日(string today, string start, string end)
    {
        WeekRange week = WeekRange.Containing(DateOnly.ParseExact(today, "yyyy-MM-dd"));

        Assert.Equal(DateOnly.ParseExact(start, "yyyy-MM-dd"), week.Start);
        Assert.Equal(DateOnly.ParseExact(end, "yyyy-MM-dd"), week.End);
    }

    /// <summary>
    /// 行に出す次の操作は、状態で決まり、一覧に出ない状態には無いことを確かめる（要件2.2、3章）。
    /// 保留は「再開」（直接完了できないため）。
    /// </summary>
    [Theory]
    [InlineData(TaskState.NotStarted, TaskTransition.Start)]
    [InlineData(TaskState.InProgress, TaskTransition.Complete)]
    [InlineData(TaskState.OnHold, TaskTransition.Resume)]
    [InlineData(TaskState.Completed, null)]
    [InlineData(TaskState.Cancelled, null)]
    public void 行の次の操作は状態で決まる(TaskState state, TaskTransition? expected)
    {
        Assert.Equal(expected, NextAction.For(state));
    }

    /// <summary>
    /// 下端の件数は、着手中の件数と、今週の完了件数であることを確かめる（要件2.2）。
    /// 今週の範囲の外の完了（先週、来週）と、完了していないものは数えない。
    /// </summary>
    [Fact]
    public void 下端の件数は着手中と今週の完了を数える()
    {
        var inProgress = new TaskItem(clock);
        inProgress.Start();
        var held = new TaskItem(clock);
        held.Hold();
        var lastWeek = Completed(new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.FromHours(9)));
        var thisWeek = Completed(new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(9)));
        var thisWeekLate = Completed(new DateTimeOffset(2026, 12, 6, 23, 0, 0, TimeSpan.FromHours(9)));
        var nextWeek = Completed(new DateTimeOffset(2026, 12, 7, 0, 30, 0, TimeSpan.FromHours(9)));
        var cancelled = new TaskItem(clock);
        cancelled.Cancel();

        ListFooter footer = ListFooter.Count([inProgress, held, lastWeek, thisWeek, thisWeekLate, nextWeek, cancelled], Today, Jst);

        Assert.Equal(new ListFooter(InProgressCount: 1, CompletedThisWeekCount: 2), footer);
    }

    /// <summary>
    /// 完了日時を、その日付の判定に使うことを確かめる。タイムゾーンのずれ（オフセット）は、完了日時が持つ値のまま使う。
    /// </summary>
    [Fact]
    public void 完了日時のオフセットは_その時刻の日付で数える()
    {
        // 2026-12-06 の 23:30（+09:00）は、UTC では 12-06 14:30。日付は 12-06 のまま
        var task = Completed(new DateTimeOffset(2026, 12, 6, 23, 30, 0, TimeSpan.FromHours(9)));

        Assert.Equal(1, ListFooter.Count([task], Today, Jst).CompletedThisWeekCount);
    }

    /// <summary>
    /// 完了日時を UTC で記録しても、利用者が見る日付（日本時間）で、今週かどうかを判定することを確かめる（R-002）。
    /// 日本時間の月曜 00:30 は、UTC では日曜 15:30 になる。UTC の日付のまま比べると、先週の完了になってしまう。
    /// 同じ瞬間を +09:00 で表しても、同じ結果になる。
    /// </summary>
    [Fact]
    public void 完了日時をUTCで記録しても_日本時間の日付で今週を判定する()
    {
        // 日本時間 2026-12-07（月）00:30 = UTC 2026-12-06（日）15:30
        var utcClock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 6, 15, 30, 0, TimeSpan.Zero));
        var utcRecorded = new TaskItem(utcClock);
        utcRecorded.Complete();
        Assert.Equal(TimeSpan.Zero, utcRecorded.CompletedAt!.Value.Offset);

        TaskItem jstRecorded = TaskItem.FromSnapshot(
            utcRecorded.ToSnapshot() with { CompletedAt = utcRecorded.CompletedAt.Value.ToOffset(TimeSpan.FromHours(9)) },
            utcClock);

        var mondayJst = new DateOnly(2026, 12, 7);
        Assert.Equal(1, ListFooter.Count([utcRecorded], mondayJst, Jst).CompletedThisWeekCount);
        Assert.Equal(1, ListFooter.Count([jstRecorded], mondayJst, Jst).CompletedThisWeekCount);

        // 前の週（日本時間の日曜）の今日からは、まだ今週に入らない。来週の月曜の完了は数えない
        var sundayJst = new DateOnly(2026, 12, 6);
        Assert.Equal(0, ListFooter.Count([utcRecorded], sundayJst, Jst).CompletedThisWeekCount);
    }

    /// <summary>
    /// 日本時間の日曜の深夜（23:30）の完了は、UTC では同じ日曜の 14:30 で、どちらの表し方でも今週に入ることを確かめる。
    /// 週の終わりの境目で、日本時間と UTC の日付が一致する場合の確認。
    /// </summary>
    [Fact]
    public void 週の終わりの深夜の完了は_UTCでも日本時間でも今週に入る()
    {
        var utcClock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 6, 14, 30, 0, TimeSpan.Zero));
        var task = new TaskItem(utcClock);
        task.Complete();

        Assert.Equal(1, ListFooter.Count([task], new DateOnly(2026, 12, 6), Jst).CompletedThisWeekCount);
    }

    /// <summary>
    /// 日本時間では日曜でも、UTC では翌週の月曜になる場合は、利用者が見る日付（日本時間）で判定することを確かめる。
    /// 日本時間 2026-12-06（日）23:30 は UTC 14:30 なので同じ日だが、別のタイムゾーン（UTC-5）では日曜の午前になる。
    /// タイムゾーンを変えると、同じ瞬間でも、別の日付として数えられる（呼び出し側が決める）。
    /// </summary>
    [Fact]
    public void 同じ瞬間でも_渡したタイムゾーンの日付で判定する()
    {
        var utcClock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 7, 3, 0, 0, TimeSpan.Zero));
        var task = new TaskItem(utcClock);
        task.Complete();
        TimeZoneInfo newYork = TimeZoneInfo.CreateCustomTimeZone("NY", TimeSpan.FromHours(-5), "NY", "NY");

        // UTC 12-07 03:00 は、日本時間では 12-07（月）12:00 = 今週。ニューヨーク（-5）では 12-06（日）22:00 = 先週
        Assert.Equal(1, ListFooter.Count([task], new DateOnly(2026, 12, 7), Jst).CompletedThisWeekCount);
        Assert.Equal(0, ListFooter.Count([task], new DateOnly(2026, 12, 7), newYork).CompletedThisWeekCount);
    }

    /// <summary>
    /// 本文は、前後の空白を除き、空になる変更は拒否することを確かめる（要件2.3）。
    /// </summary>
    [Theory]
    [InlineData("  見積書  ", "見積書")]
    [InlineData("経費精算を出す", "経費精算を出す")]
    public void 本文は前後の空白を除く(string input, string expected)
    {
        var task = new TaskItem(clock);
        task.ChangeTitle(input);
        Assert.Equal(expected, task.Title);
    }

    /// <summary>
    /// 空の本文（空白だけを含む）は、拒否することを確かめる。
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void 本文が空になる変更は拒否する(string input)
    {
        var task = new TaskItem(clock);
        Assert.ThrowsAny<ArgumentException>(() => task.ChangeTitle(input));
    }

    /// <summary>
    /// 期限を設定し、解除できることを確かめる。期限を変えても、状態と優先順の位置は変わらない（要件2.3）。
    /// </summary>
    [Fact]
    public void 期限は設定と解除ができ_状態は変わらない()
    {
        var task = new TaskItem(clock);
        task.Start();

        task.SetDueDate(new DateOnly(2026, 12, 10));
        Assert.Equal(new DateOnly(2026, 12, 10), task.DueDate);
        Assert.Equal(TaskState.InProgress, task.State);

        task.SetDueDate(null);
        Assert.Null(task.DueDate);
    }

    /// <summary>
    /// 本文と期限が、保存の値に含まれ、作り直しても戻ることを確かめる。
    /// </summary>
    [Fact]
    public void 本文と期限は_保存の値を通して戻る()
    {
        var task = new TaskItem(clock);
        task.ChangeTitle("見積書の金額を最終確認する");
        task.SetDueDate(new DateOnly(2026, 12, 1));

        TaskItem restored = TaskItem.FromSnapshot(task.ToSnapshot(), clock);

        Assert.Equal("見積書の金額を最終確認する", restored.Title);
        Assert.Equal(new DateOnly(2026, 12, 1), restored.DueDate);
    }

    /// <summary>
    /// 作ったタスクは、本文が空で、期限がないことを確かめる（移行前のデータと同じ既定値）。
    /// </summary>
    [Fact]
    public void 作ったタスクは本文が空で_期限がない()
    {
        var task = new TaskItem(clock);

        Assert.Equal(string.Empty, task.Title);
        Assert.Null(task.DueDate);
    }

    /// <summary>
    /// 完了したタスクを作る（完了日時を指定するため、時刻を固定してから完了する）。
    /// </summary>
    private static TaskItem Completed(DateTimeOffset at)
    {
        var at_clock = new FixedTimeProvider(at);
        var task = new TaskItem(at_clock);
        task.Complete();
        return task;
    }
}
