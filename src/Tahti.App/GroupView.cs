namespace Tahti.App;

/// <summary>
/// 案件ごとの表示の見出しと、その下の行を、画面に描くための値。
/// </summary>
/// <param name="Title">見出しの名前（案件名。未分類は「未分類」）。</param>
/// <param name="Rows">その案件の行。</param>
public sealed record GroupView(string Title, IReadOnlyList<RowView> Rows);
