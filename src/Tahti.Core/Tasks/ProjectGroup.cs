namespace Tahti.Core.Tasks;

/// <summary>
/// 案件ごとの表示で、1つの案件の見出しと、その中のタスク。
/// </summary>
/// <param name="Project">案件名。null は未分類。</param>
/// <param name="Tasks">その案件のタスク。優先順のまま並ぶ。</param>
public sealed record ProjectGroup(string? Project, IReadOnlyList<TaskItem> Tasks);
