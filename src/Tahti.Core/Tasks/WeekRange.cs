namespace Tahti.Core.Tasks;

/// <summary>
/// 今週の範囲。月曜日を週の始まりとする（要件3章）。
/// </summary>
/// <remarks>
/// 「今週の完了件数」は、完了日が今週に入るタスクを数える。今週の判定は、呼び出し側が渡す「今日」で行う。
/// 時刻から日付を取る変換（タイムゾーン）は、呼び出し側が決める。
/// </remarks>
public readonly record struct WeekRange(DateOnly Start, DateOnly End)
{
    /// <summary>
    /// 今日を含む週の範囲を返す。月曜日から日曜日まで。
    /// </summary>
    /// <param name="today">今日の日付。</param>
    /// <returns>今週の範囲（月曜日から日曜日）。</returns>
    public static WeekRange Containing(DateOnly today)
    {
        // DayOfWeek は日曜を 0 とする。月曜を週の先頭にするため、日曜は 6 日戻す
        int offset = ((int)today.DayOfWeek + 6) % 7;
        DateOnly monday = today.AddDays(-offset);
        return new WeekRange(monday, monday.AddDays(6));
    }

    /// <summary>
    /// 日付が、この週に入るかを返す。両端を含む。
    /// </summary>
    /// <param name="date">確かめる日付。</param>
    /// <returns>この週に入るなら true。</returns>
    public bool Contains(DateOnly date)
    {
        return date >= Start && date <= End;
    }
}
