using System.ComponentModel;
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
public sealed class RowView : INotifyPropertyChanged
{
    // 行の値と詳細は、操作のあとに差し替えられる。差し替えたときは、通知を出して、その行の表示だけを更新する（レビュー R-004）
    private ListRow row;
    private DetailView? detail;

    /// <summary>
    /// 行の値を、画面に描く形にする。
    /// </summary>
    /// <param name="row">表示の元になる行の値（Core が作ったもの）。</param>
    /// <param name="showProject">案件名を出すか。優先順の表示では出し、案件ごとの表示では見出しに出すため出さない（要件2.2）。</param>
    /// <param name="detail">詳細を展開するときの値。閉じているなら null。</param>
    public RowView(ListRow row, bool showProject, DetailView? detail = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.row = row;
        this.detail = detail;
        ShowProject = showProject;
    }

    /// <summary>
    /// 変化を画面に知らせる通知。値が変わったプロパティごとに出す。
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 行の値と詳細を差し替える。並びが変わらない操作（期限、案件など）の後に、その行だけを更新するために使う。
    /// </summary>
    /// <remarks>
    /// 変わったプロパティだけに通知を出す。一覧全体を作り直さないので、編集中の欄（期限の入力欄など）の入力とフォーカスは残る（レビュー R-004）。
    /// </remarks>
    /// <param name="newRow">差し替える行の値。</param>
    /// <param name="newDetail">差し替える詳細の値。展開していないなら null。</param>
    public void Update(ListRow newRow, DetailView? newDetail)
    {
        ArgumentNullException.ThrowIfNull(newRow);
        row = newRow;
        detail = newDetail;

        // 内容に関係するプロパティを、まとめて通知する（画面はそれぞれを読み直す）
        foreach (string name in ChangedPropertyNames)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>
    /// 日付が変わったときに、表示だけを更新する。入力欄の値（案件、期限の入力）には、通知を出さない。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 日付で変わる表示は、期限の文字（今日と同じ年かで書式が変わる）だけである。案件名や期限の入力欄の値は、日付に依存しない。
    /// <see cref="Update"/> は、入力欄の値にも通知を出して、保存済みの値へ戻す（保存に失敗したときに、入力を戻すための動作）。
    /// 日付の変化で同じ通知を出すと、入力途中の文字が、保存済みの値に上書きされて消える（レビュー R-001）。
    /// </para>
    /// <para>
    /// 並びと行の数は、日付で変わらないため、一覧は作り直さない。
    /// </para>
    /// </remarks>
    /// <param name="newRow">差し替える行の値（新しい日付で作ったもの）。</param>
    /// <param name="newDetail">差し替える詳細の値。展開していないなら null。</param>
    public void UpdateForNewDay(ListRow newRow, DetailView? newDetail)
    {
        ArgumentNullException.ThrowIfNull(newRow);
        row = newRow;
        detail = newDetail;

        // 期限の文字だけを通知する。詳細の値（detail）は差し替えるが、入力欄が読むプロパティ（案件、期限の入力）には通知しない
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DueText)));
    }

    /// <summary>
    /// 通知の対象になるプロパティ名。値が変わり得るものを並べる。
    /// </summary>
    private static readonly string[] ChangedPropertyNames =
    [
        nameof(Title), nameof(StateName), nameof(DueText), nameof(ProjectName),
        nameof(NextLabel), nameof(HasNext), nameof(ChipForeground), nameof(ChipBackground),
        nameof(Detail), nameof(IsExpanded), nameof(DetailVisibility),
        nameof(CanResume), nameof(CanHold), nameof(CanComplete), nameof(CanCancel),
        nameof(ProjectChoices), nameof(ProjectText), nameof(DueInput),
    ];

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

    /// <summary>
    /// 詳細の値（展開しているときだけ持つ）。展開していなければ null。
    /// </summary>
    public DetailView? Detail => detail;

    /// <summary>
    /// 詳細を展開しているか。展開しているときだけ、詳細の段を出す。
    /// </summary>
    public bool IsExpanded => Detail is not null;

    /// <summary>詳細の段の表示（展開していれば表示、していなければ非表示）。</summary>
    public System.Windows.Visibility DetailVisibility => IsExpanded ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    /// <summary>「再開」を出すか（保留のときだけ）。規則は DetailActionRule が決める。</summary>
    public bool CanResume => Detail?.Actions.CanResume ?? false;

    /// <summary>「保留」を出すか。規則は DetailActionRule が決める。</summary>
    public bool CanHold => Detail?.Actions.CanHold ?? false;

    /// <summary>「完了」（直接完了）を出すか。規則は DetailActionRule が決める。</summary>
    public bool CanComplete => Detail?.Actions.CanComplete ?? false;

    /// <summary>「中止」を出すか。規則は DetailActionRule が決める。</summary>
    public bool CanCancel => Detail?.Actions.CanCancel ?? false;

    /// <summary>案件の候補（既存の案件名）。展開していなければ空。</summary>
    public IReadOnlyList<string> ProjectChoices => Detail?.ProjectChoices ?? Array.Empty<string>();

    /// <summary>今の案件名（入力欄の初期値）。未分類は空。</summary>
    public string ProjectText => Detail?.Project ?? string.Empty;

    /// <summary>今の期限（入力欄の初期値）。期限がなければ空。</summary>
    /// <remarks>表示用の書式（MM/dd）ではなく、入力の規則が読める yyyy-MM-dd を使う（レビュー R-002）。</remarks>
    public string DueInput => Detail?.DueInput ?? string.Empty;
}
