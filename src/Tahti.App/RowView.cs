using System.Windows.Media;
using Tahti.Core.Tasks;

namespace Tahti.App;

/// <summary>
/// 一覧の1行を画面に描くための値。<see cref="ListRow"/> に、見た目（色と文言）を足したもの。
/// </summary>
/// <remarks>
/// <para>
/// 業務の規則（次の操作が何か、並び、件数）は <see cref="ListRow"/> が持つ。ここでは、それを色と文言に変えるだけにする。
/// </para>
/// <para>
/// 画面は、この値を <see cref="System.Windows.DataTemplate"/> に結びつけて描く。
/// </para>
/// </remarks>
public sealed class RowView
{
    private readonly ListRow row;

    /// <summary>
    /// 行の値を、画面に描く形にする。
    /// </summary>
    /// <param name="row">表示の元になる行の値（Core が作ったもの）。</param>
    /// <param name="showProject">案件名を出すか。優先順の表示では出し、案件ごとの表示では見出しに出すため出さない（要件2.2）。</param>
    public RowView(ListRow row, bool showProject)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.row = row;
        ShowProject = showProject;
    }

    /// <summary>行の元の値。操作のときに、識別子を取り出すために使う。</summary>
    public ListRow Source => row;

    /// <summary>案件名を出すか。</summary>
    public bool ShowProject { get; }

    /// <summary>識別子。</summary>
    public Guid Id => row.Id;

    /// <summary>本文。</summary>
    public string Title => row.Title;

    /// <summary>状態の名前（着手前・着手中・保留）。</summary>
    public string StateName => row.StateName;

    /// <summary>期限の表示。期限がなければ null。</summary>
    public string? DueText => row.DueText;

    /// <summary>案件名。未分類は「未分類」。</summary>
    public string ProjectName => row.ProjectName;

    /// <summary>次の操作の文言。操作がない状態は null。</summary>
    public string? NextLabel => ListRowStyle.NextLabel(row.NextAction);

    /// <summary>次の操作のボタンを出すか。操作がなければ出さない。</summary>
    public bool HasNext => row.NextAction is not null;

    /// <summary>状態の印の文字の色。</summary>
    public SolidColorBrush ChipForeground => ListRowStyle.ChipForeground(row.State);

    /// <summary>状態の印の塗りの色。</summary>
    public SolidColorBrush ChipBackground => ListRowStyle.ChipBackground(row.State);
}
