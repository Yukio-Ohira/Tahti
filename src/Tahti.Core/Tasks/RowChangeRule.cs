namespace Tahti.Core.Tasks;

/// <summary>
/// 操作の前後で、一覧の表示をどう変えるかの結果（<see cref="RowChangeRule.Between"/> の戻り値）。
/// </summary>
/// <param name="RebuildList">一覧を作り直す必要があるか。並びや行の数が変わったとき。</param>
/// <param name="UpdatedIds">作り直さずに、その行の内容だけを更新する行の識別子。並びが同じで、内容が変わった行。</param>
public sealed record RowChange(bool RebuildList, IReadOnlyList<Guid> UpdatedIds);

/// <summary>
/// 操作の前後の表示を比べて、一覧をどう更新するかを決める規則（レビュー R-004）。
/// </summary>
/// <remarks>
/// <para>
/// 期限や案件のように、並びが変わらない操作は、その行の内容だけを更新する。一覧全体を作り直すと、
/// 編集中の欄（期限の入力欄など）の入力とフォーカスが失われるためである。
/// </para>
/// <para>
/// 並びや行の数が変わる操作（上へ、入力、完了、中止）は、一覧を作り直す。
/// </para>
/// <para>
/// この規則は、表示の値（<see cref="ListScreenModel"/>）だけを比べる。画面の技術には依存しない。
/// </para>
/// </remarks>
public static class RowChangeRule
{
    /// <summary>
    /// 操作の前後の表示を比べ、更新の仕方を決める。
    /// </summary>
    /// <param name="before">操作の前の表示。</param>
    /// <param name="after">操作の後の表示。</param>
    /// <returns>更新の仕方。</returns>
    public static RowChange Between(ListScreenModel before, ListScreenModel after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        // 表示の形（優先順か、案件ごとか）が変わるなら、作り直す
        if (before.View != after.View)
        {
            return Rebuild();
        }

        // 行の並びと数を、表示の形ごとに比べる。並びが変わったら、作り直す
        List<ListRow> beforeRows;
        List<ListRow> afterRows;
        if (after.View == ListViewMode.Priority)
        {
            // 優先順は1列。行の識別子の順と数を比べる
            if (!before.Rows.Select(row => row.Id).SequenceEqual(after.Rows.Select(row => row.Id)))
            {
                return Rebuild();
            }

            beforeRows = before.Rows.ToList();
            afterRows = after.Rows.ToList();
        }
        else
        {
            // 案件ごとは、見出しの名前と順序、各見出しの中の行の識別子の順を比べる（レビュー R-006）
            if (before.Groups.Count != after.Groups.Count)
            {
                return Rebuild();
            }

            for (int g = 0; g < before.Groups.Count; g++)
            {
                if (before.Groups[g].Title != after.Groups[g].Title
                    || !before.Groups[g].Rows.Select(row => row.Id).SequenceEqual(after.Groups[g].Rows.Select(row => row.Id)))
                {
                    return Rebuild();
                }
            }

            // 見出しと並びが同じなら、行の値を、見出しの順に並べて比べる
            beforeRows = before.Groups.SelectMany(group => group.Rows).ToList();
            afterRows = after.Groups.SelectMany(group => group.Rows).ToList();
        }

        // 並びが同じなら、内容が変わった行だけを更新する
        var updated = new List<Guid>();
        for (int i = 0; i < beforeRows.Count; i++)
        {
            if (beforeRows[i] != afterRows[i])
            {
                updated.Add(afterRows[i].Id);
            }
        }

        return new RowChange(RebuildList: false, UpdatedIds: updated.AsReadOnly());
    }

    /// <summary>
    /// 一覧を作り直す結果を作る（更新する行は指定しない）。
    /// </summary>
    private static RowChange Rebuild() => new(RebuildList: true, UpdatedIds: Array.Empty<Guid>());
}
