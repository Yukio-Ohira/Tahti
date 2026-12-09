namespace Tahti.Core.Tasks;

/// <summary>
/// 行の詳細を展開したときに、画面に渡す値（要件2.2、2.3、3章）。
/// </summary>
/// <remarks>
/// <para>
/// 画面は、この値を描き、操作を窓口（Tahti.Storage の ListSession）に渡すだけにする。
/// できる操作（<see cref="Actions"/>）、今の案件（<see cref="Project"/>）、今の期限（<see cref="DueText"/>）、案件の候補（<see cref="ProjectChoices"/>）を、画面で計算しない。
/// </para>
/// <para>
/// 作った時点の写しである。操作のあとは <see cref="Create"/> で作り直す。
/// </para>
/// </remarks>
/// <param name="Id">タスクの識別子。操作するときに使う。</param>
/// <param name="Actions">詳細に出せる操作の可否（<see cref="DetailActionRule"/> の結果）。</param>
/// <param name="Project">今の案件名。未分類は null。</param>
/// <param name="DueText">今の期限の表示（一覧と同じ書式。例: 12/10）。期限がなければ null。</param>
/// <param name="DueInput">期限の入力欄の初期値（入力の規則が読める yyyy-MM-dd）。期限がなければ空。</param>
/// <param name="ProjectChoices">案件の候補。一覧にある既存の案件名（未分類を除く、重複なし、出現順）。</param>
public sealed record DetailView(
    Guid Id,
    DetailActions Actions,
    string? Project,
    string? DueText,
    string DueInput,
    IReadOnlyList<string> ProjectChoices)
{
    /// <summary>
    /// 一覧の中のタスクから、詳細の値を作る。
    /// </summary>
    /// <param name="board">表示する一覧。</param>
    /// <param name="id">詳細を開くタスクの識別子。</param>
    /// <param name="today">今日の日付（期限の表示の年の判定に使う）。</param>
    /// <param name="timeZone">今日の日付を決めるタイムゾーン（呼び出し側が決めた日付を、そのまま使う）。</param>
    /// <returns>詳細の値。</returns>
    /// <exception cref="ArgumentException">一覧にないタスクの識別子のとき。</exception>
    public static DetailView Create(TaskBoard board, Guid id, DateOnly today, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(timeZone);

        TaskItem task = board.Tasks.FirstOrDefault(item => item.Id == id)
            ?? throw new ArgumentException("この一覧にないタスクです。", nameof(id));

        // 案件の候補は、一覧にある案件名のうち、未分類を除いて、出現順に重複なしで並べる
        List<string> choices = board.Tasks
            .Select(item => item.Project)
            .Where(project => project is not null)
            .Select(project => project!)
            .Distinct()
            .ToList();

        return new DetailView(
            Id: task.Id,
            Actions: DetailActionRule.For(task.State),
            Project: task.Project,
            DueText: board.DueText(task, today),
            // 入力欄は、入力の規則（DueDateInput）が読める形で渡す。表示用の書式（MM/dd）は渡さない（レビュー R-002）
            DueInput: task.DueDate is { } due ? due.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : string.Empty,
            ProjectChoices: choices.AsReadOnly());
    }
}
