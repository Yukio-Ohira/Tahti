using System.Windows.Media;
using Tahti.Core.Tasks;

namespace Tahti.App;

/// <summary>
/// 履歴の1行を画面に描くための値。<see cref="HistoryRow"/> に、見た目（色）を足したもの。
/// </summary>
/// <remarks>
/// 業務の規則（並び、日付の文字、状態の名前）は <see cref="HistoryModel"/> が決める。ここでは、それを色に変えるだけにする。
/// 秘密のメモや下書きの有無を示す値は、持たない（要件2.2、2.6）。
/// </remarks>
public sealed class HistoryRowView
{
    private readonly HistoryRow row;

    /// <summary>
    /// 履歴の行の値を、画面に描く形にする。
    /// </summary>
    /// <param name="row">表示の元になる行の値（Core が作ったもの）。</param>
    public HistoryRowView(HistoryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.row = row;
    }

    /// <summary>識別子。「一覧へ戻す」で使う。</summary>
    public Guid Id => row.Id;

    /// <summary>本文。</summary>
    public string Title => row.Title;

    /// <summary>状態の名前（完了、中止）。</summary>
    public string StateName => row.StateName;

    /// <summary>完了日または中止日。日時がないときは null。</summary>
    public string? DateText => row.DateText;

    /// <summary>案件名。未分類は「未分類」。</summary>
    public string ProjectName => row.ProjectName;

    /// <summary>状態の印の文字の色。</summary>
    public SolidColorBrush ChipForeground => ListRowStyle.ChipForeground(row.State);

    /// <summary>状態の印の塗りの色。</summary>
    public SolidColorBrush ChipBackground => ListRowStyle.ChipBackground(row.State);
}
