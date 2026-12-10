namespace Tahti.Core.Tasks;

/// <summary>
/// 履歴の表示の値（要件2.4）。完了と中止のタスクを、検索語と絞り込みに従って、新しい順に並べたもの。
/// </summary>
/// <remarks>
/// <para>
/// 並び順、検索、絞り込み、日付の文字は、ここ（Core）で決める。画面は、結果を表示するだけにする。
/// </para>
/// <para>
/// 秘密のメモと下書きは、検索の対象にも、行の値にも含めない（要件2.4、2.6）。
/// そもそも、この型が受け取る値（<see cref="TaskItem"/>）は、まだ秘密のメモを持たない。持つようになっても、検索に使わない。
/// </para>
/// </remarks>
/// <param name="Rows">履歴の行。新しい順。</param>
public sealed record HistoryModel(IReadOnlyList<HistoryRow> Rows)
{
    /// <summary>
    /// 履歴の表示の値を作る。
    /// </summary>
    /// <param name="board">すべてのタスクを持つ一覧。</param>
    /// <param name="query">検索語。本文と案件名に対して、部分一致で探す。空なら、検索しない。</param>
    /// <param name="filter">絞り込み。</param>
    /// <param name="today">今日の日付（<paramref name="timeZone"/> での日付）。日付の書式（同じ年かどうか）を決める。</param>
    /// <param name="timeZone">完了日時と中止日時を、利用者が見る日付にするためのタイムゾーン（通常は <see cref="TimeZoneInfo.Local"/>）。</param>
    /// <returns>履歴の表示の値。</returns>
    public static HistoryModel Create(TaskBoard board, string query, HistoryFilter filter, DateOnly today, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(timeZone);

        string needle = query.Trim();

        // 新しい順に並べる。完了日時と中止日時のうち、持っているほうで比べる。
        // どちらも持たないタスク（保存の版 2 以前に中止したもの）は、最後に置く。
        // 同じ日時のタスクは、識別子の順で並べる（要件2.4）。履歴のタスクは並び順を保存しないため、
        // 一覧の順（読み込みの順）に頼ると、再起動したときに順が入れ替わる（レビュー R-002）
        IEnumerable<HistoryRow> rows = board.Tasks
            .Where(task => IsInHistory(task) && Matches(task, filter) && Contains(task, needle))
            .OrderByDescending(task => EndedAt(task) ?? DateTimeOffset.MinValue)
            .ThenBy(task => task.Id)
            .Select(task => ToRow(task, today, timeZone));

        return new HistoryModel(rows.ToList().AsReadOnly());
    }

    /// <summary>
    /// 履歴に出るタスクか。完了と中止だけが、履歴に出る（要件2.4）。
    /// </summary>
    private static bool IsInHistory(TaskItem task)
    {
        return task.State is TaskState.Completed or TaskState.Cancelled;
    }

    /// <summary>
    /// 絞り込みに合うか。
    /// </summary>
    private static bool Matches(TaskItem task, HistoryFilter filter)
    {
        return filter switch
        {
            HistoryFilter.All => true,
            HistoryFilter.Completed => task.State == TaskState.Completed,
            HistoryFilter.Cancelled => task.State == TaskState.Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, "未知の絞り込みです。"),
        };
    }

    /// <summary>
    /// 本文または案件名に、検索語が含まれるか。大文字と小文字は区別しない。検索語が空なら、すべて合う。
    /// </summary>
    /// <remarks>
    /// 案件名は、画面に出す名前（未分類は「未分類」）で探す。画面に見えている文字で探せるようにするため。
    /// </remarks>
    private static bool Contains(TaskItem task, string needle)
    {
        if (needle.Length == 0)
        {
            return true;
        }

        const StringComparison comparison = StringComparison.CurrentCultureIgnoreCase;
        return task.Title.Contains(needle, comparison)
            || ListScreenModel.ProjectTitle(task.Project).Contains(needle, comparison);
    }

    /// <summary>
    /// 完了または中止にした日時。どちらも持たなければ null。
    /// </summary>
    private static DateTimeOffset? EndedAt(TaskItem task)
    {
        return task.State == TaskState.Completed ? task.CompletedAt : task.CancelledAt;
    }

    /// <summary>
    /// 1つのタスクを、履歴の行の値にする。
    /// </summary>
    private static HistoryRow ToRow(TaskItem task, DateOnly today, TimeZoneInfo timeZone)
    {
        DateOnly? date = EndedAt(task) is { } endedAt
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(endedAt, timeZone).DateTime)
            : null;

        return new HistoryRow(
            Id: task.Id,
            Title: task.Title,
            State: task.State,
            StateName: StateName(task.State),
            // 日付の書式（同じ年は MM/dd、違う年は yyyy/MM/dd）は、期限の表示と同じ規則（モックで確定）。同じ規則を重ねて書かないため、期限の書式を使う
            DateText: DueDateFormatter.Format(date, today),
            ProjectName: ListScreenModel.ProjectTitle(task.Project));
    }

    /// <summary>
    /// 履歴の状態の名前（要件2.2。モックの字面）。
    /// </summary>
    /// <param name="state">状態。完了または中止。</param>
    /// <returns>状態の名前。</returns>
    /// <exception cref="ArgumentOutOfRangeException">履歴に出ない状態のとき。</exception>
    public static string StateName(TaskState state)
    {
        return state switch
        {
            TaskState.Completed => "完了",
            TaskState.Cancelled => "中止",
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "履歴に出ない状態には、名前がありません。"),
        };
    }
}
