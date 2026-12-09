using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 期限の入力（yyyy-MM-dd）を、日付に読む規則（<see cref="DueDateInput"/>）を確かめる。要件2.3（期限は任意入力）。
/// </summary>
public sealed class DueDateInputTests
{
    /// <summary>
    /// 空（空白だけを含む）は、期限なし（null）として受け付けることを確かめる。期限は任意入力のため。
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void 空の入力は期限なしとして受け付ける(string text)
    {
        DueDateInputResult result = DueDateInput.Parse(text);

        Assert.True(result.IsValid);
        Assert.Null(result.Date);
    }

    /// <summary>
    /// yyyy-MM-dd の形は、日付として受け付けることを確かめる。前後の空白は除く。
    /// </summary>
    [Theory]
    [InlineData("2026-12-10", 2026, 12, 10)]
    [InlineData(" 2027-01-05 ", 2027, 1, 5)]
    public void yyyyMMddの形は日付として受け付ける(string text, int year, int month, int day)
    {
        DueDateInputResult result = DueDateInput.Parse(text);

        Assert.True(result.IsValid);
        Assert.Equal(new DateOnly(year, month, day), result.Date);
    }

    /// <summary>
    /// 読めない形（別の区切り、存在しない日付、文字など）は、拒否することを確かめる。保存に進ませない。
    /// </summary>
    [Theory]
    [InlineData("12/20")]
    [InlineData("2026/12/20")]
    [InlineData("2026-02-30")]
    [InlineData("明日")]
    public void 読めない形は拒否する(string text)
    {
        DueDateInputResult result = DueDateInput.Parse(text);

        Assert.False(result.IsValid);
        Assert.Null(result.Date);
    }
}
