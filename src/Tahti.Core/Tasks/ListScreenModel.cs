namespace Tahti.Core.Tasks;

/// <summary>
/// 一覧の画面に渡す、表示の値（要件2.2、2.3）。
/// </summary>
/// <remarks>
/// <para>
/// 画面は、この値を表示し、操作を <see cref="TaskBoard"/> に渡すだけにする。並び、件数、次の操作、期限の文字、上下の可否を、画面で計算しない。
/// 規則を画面に書くと、テストできず、画面ごとにずれるためである（AGENTS.md の方針）。
/// </para>
/// <para>
/// 作った時点の写しである。操作のあとは <see cref="Create"/> で作り直して描き直す。
/// </para>
/// </remarks>
/// <param name="View">表示の切り替え。</param>
/// <param name="Rows">優先順の表示の行。案件ごとの表示では空。</param>
/// <param name="Groups">案件ごとの表示の見出しと行。優先順の表示では空。</param>
/// <param name="Footer">下端の件数。</param>
public sealed record ListScreenModel(
    ListViewMode View,
    IReadOnlyList<ListRow> Rows,
    IReadOnlyList<ListGroup> Groups,
    ListFooter Footer)
{
    /// <summary>
    /// 一覧から、表示の値を作る。
    /// </summary>
    /// <param name="board">表示する一覧。</param>
    /// <param name="view">表示の切り替え。</param>
    /// <param name="today">今日の日付（<paramref name="timeZone"/> での日付）。期限の表示と、今週の件数に使う。</param>
    /// <param name="timeZone">今日と完了日時の日付を決めるタイムゾーン。</param>
    /// <returns>表示の値。</returns>
    public static ListScreenModel Create(TaskBoard board, ListViewMode view, DateOnly today, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(timeZone);

        ListFooter footer = board.Footer(today, timeZone);

        if (view == ListViewMode.Priority)
        {
            // 優先順のまま1列。各行に案件名を出す
            List<ListRow> rows = board.OrderedItems.Select(task => ToRow(board, task, today)).ToList();
            return new ListScreenModel(view, rows.AsReadOnly(), Array.Empty<ListGroup>(), footer);
        }

        // 案件ごと。見出しの順は、その案件で最も上のタスクの位置（GroupByProject の結果）で決まる
        List<ListGroup> groups = board.GroupByProject()
            .Select(group => new ListGroup(
                ProjectTitle(group.Project),
                group.Tasks.Select(task => ToRow(board, task, today)).ToList().AsReadOnly()))
            .ToList();
        return new ListScreenModel(view, Array.Empty<ListRow>(), groups.AsReadOnly(), footer);
    }

    /// <summary>
    /// 案件名を、表示する名前にする。未分類（null）は「未分類」。
    /// </summary>
    /// <param name="project">案件名。null は未分類。</param>
    /// <returns>表示する名前。</returns>
    public static string ProjectTitle(string? project) => project ?? UnclassifiedName;

    /// <summary>
    /// 未分類の表示名。要件2.2で、見出しと行の案件名の欄に出す文言。
    /// </summary>
    public const string UnclassifiedName = "未分類";

    /// <summary>
    /// 1つのタスクを、行の値にする。
    /// </summary>
    private static ListRow ToRow(TaskBoard board, TaskItem task, DateOnly today)
    {
        return new ListRow(
            Id: task.Id,
            Title: task.Title,
            State: task.State,
            StateName: StateName(task.State),
            NextAction: NextAction.For(task.State),
            DueText: board.DueText(task, today),
            ProjectName: ProjectTitle(task.Project),
            CanMoveUp: board.CanMoveUp(task),
            CanMoveDown: board.CanMoveDown(task),
            CanMoveUpInProject: board.CanMoveUpInProject(task),
            CanMoveDownInProject: board.CanMoveDownInProject(task));
    }

    /// <summary>
    /// 状態の名前（要件2.2。モックで選んだ A1 の字面）。一覧に出ない状態は、名前を持たない。
    /// </summary>
    /// <param name="state">状態。</param>
    /// <returns>状態の名前。</returns>
    /// <exception cref="ArgumentOutOfRangeException">一覧に出ない状態（完了・中止）のとき。</exception>
    public static string StateName(TaskState state)
    {
        return state switch
        {
            TaskState.NotStarted => "着手前",
            TaskState.InProgress => "着手中",
            TaskState.OnHold => "保留",
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "一覧に出ない状態には、名前がありません。"),
        };
    }
}
