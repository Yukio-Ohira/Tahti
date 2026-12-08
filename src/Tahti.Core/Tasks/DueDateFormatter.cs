using System.Globalization;

namespace Tahti.Core.Tasks;

/// <summary>
/// 期限の表示の規則（要件2.2、モックで決めたB1）。
/// </summary>
/// <remarks>
/// <para>
/// 期限は、日付だけを出す（例: 「12/01」）。「切れた」「今日」などの言葉は付けない。期限切れを色や言葉で目立たせないという方針による（要件2.2）。
/// 同じ年なら「MM/dd」、別の年なら「yyyy/MM/dd」とする。
/// </para>
/// <para>
/// 表示は、この規則だけに従う。見え方の判定（切れたかどうか）は、画面で行わない。
/// </para>
/// </remarks>
public static class DueDateFormatter
{
    /// <summary>
    /// 期限を、表示する文字列にする。期限がなければ null（何も出さない。「なし」とも書かない）。
    /// </summary>
    /// <param name="dueDate">期限。null なら何も出さない。</param>
    /// <param name="today">今日の日付。同じ年かどうかを決めるため。</param>
    /// <returns>表示する文字列。期限がなければ null。</returns>
    public static string? Format(DateOnly? dueDate, DateOnly today)
    {
        if (dueDate is null)
        {
            return null;
        }

        DateOnly due = dueDate.Value;
        return due.Year == today.Year
            ? due.ToString("MM/dd", CultureInfo.InvariantCulture)
            : due.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
    }
}
