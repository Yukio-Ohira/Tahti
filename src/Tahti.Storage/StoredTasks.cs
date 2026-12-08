using Tahti.Core.Tasks;

namespace Tahti.Storage;

/// <summary>
/// 保存から読み込んだ、すべてのタスクと優先順。
/// </summary>
/// <param name="Tasks">すべてのタスク。一覧に出るタスクと、履歴のタスクを含む。</param>
/// <param name="Order">優先順。一覧に出るタスクだけが含まれる。</param>
public sealed record StoredTasks(IReadOnlyList<TaskItem> Tasks, PriorityOrder Order);
