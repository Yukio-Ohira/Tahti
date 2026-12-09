using System.Globalization;

namespace Tahti.Core.Tasks;

/// <summary>
/// 期限の入力を読んだ結果（<see cref="DueDateInput.Parse"/> の戻り値）。
/// </summary>
/// <param name="IsValid">入力が受け付けられるか。空も、読める日付も受け付ける。</param>
/// <param name="Date">読んだ期限。期限なし（空）や、読めない入力のときは null。</param>
public readonly record struct DueDateInputResult(bool IsValid, DateOnly? Date);

/// <summary>
/// 期限の入力を、日付に読む規則（要件2.3）。
/// </summary>
/// <remarks>
/// <para>
/// 期限は任意入力で、空なら期限なし（解除）になる。値は yyyy-MM-dd の形で入力する。
/// 読めない形（別の区切り、存在しない日付、文字など）は受け付けず、保存に進ませない。
/// </para>
/// <para>
/// 入力の読み取りを画面から切り離して、画面なしでテストできるようにしている。
/// </para>
/// </remarks>
public static class DueDateInput
{
    /// <summary>
    /// 期限の入力を読む。前後の空白は除く。
    /// </summary>
    /// <param name="text">画面に入力された文字。</param>
    /// <returns>読んだ結果。</returns>
    public static DueDateInputResult Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            // 空は期限なし（解除）
            return new DueDateInputResult(IsValid: true, Date: null);
        }

        // 形式（yyyy-MM-dd）と、存在する日付かを、同時に確かめる（2月30日などは読めない）
        bool ok = DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date);
        return ok
            ? new DueDateInputResult(IsValid: true, Date: date)
            : new DueDateInputResult(IsValid: false, Date: null);
    }
}
