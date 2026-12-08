namespace Tahti.Core.Tasks;

/// <summary>
/// 一覧の下端に出す件数（要件2.2、3章）。
/// </summary>
/// <param name="InProgressCount">着手中のタスクの件数。</param>
/// <param name="CompletedThisWeekCount">今週の完了件数。現在の状態が完了で、完了日が今週に入るタスクの件数。</param>
public readonly record struct ListFooter(int InProgressCount, int CompletedThisWeekCount)
{
    /// <summary>
    /// 下端に出す件数を数える。
    /// </summary>
    /// <remarks>
    /// 今週の判定は、完了日時を、<paramref name="timeZone"/> の日付に直してから行う。
    /// 完了日時は UTC で記録されるため、そのままの日付で比べると、利用者から見た日付とずれる。
    /// たとえば、日本時間の月曜 00:30 は UTC では日曜 15:30 で、そのままでは先週の完了になってしまう。
    /// 同じ瞬間なら、完了日時を UTC で持っていても、+09:00 で持っていても、同じ結果になる。
    /// </remarks>
    /// <param name="tasks">すべてのタスク（一覧に出るものと、履歴のものを含む）。</param>
    /// <param name="today">今日の日付。<paramref name="timeZone"/> での日付で渡す。今週の範囲を決める。</param>
    /// <param name="timeZone">今日と完了日時の日付を決めるタイムゾーン。利用者が見る日付に合わせる（通常は <see cref="TimeZoneInfo.Local"/>）。</param>
    /// <returns>下端の件数。</returns>
    public static ListFooter Count(IEnumerable<TaskItem> tasks, DateOnly today, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(timeZone);
        WeekRange week = WeekRange.Containing(today);

        int inProgress = 0;
        int completedThisWeek = 0;
        foreach (TaskItem task in tasks)
        {
            if (task.State == TaskState.InProgress)
            {
                inProgress++;
            }

            // 完了日時を、利用者が見るタイムゾーンの日付に直してから、今週かどうかを見る
            if (task.State == TaskState.Completed
                && task.CompletedAt is { } completedAt
                && week.Contains(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(completedAt, timeZone).DateTime)))
            {
                completedThisWeek++;
            }
        }

        return new ListFooter(inProgress, completedThisWeek);
    }
}
