namespace Tahti.Core.Tasks;

/// <summary>
/// 案件ごとの表示の、1つの見出しと、その下の行（要件2.2）。
/// </summary>
/// <param name="Title">見出しの名前。案件名。未分類は「未分類」。</param>
/// <param name="Rows">その案件のタスクの行。優先順のまま並ぶ。</param>
public sealed record ListGroup(string Title, IReadOnlyList<ListRow> Rows)
{
    /// <summary>
    /// 見出しに出す件数（その案件の行の数）。
    /// </summary>
    public int Count => Rows.Count;
}
