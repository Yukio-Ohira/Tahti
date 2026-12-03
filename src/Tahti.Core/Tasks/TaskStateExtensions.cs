namespace Tahti.Core.Tasks;

/// <summary>
/// <see cref="TaskState"/> に対する、状態ごとの問い合わせ。
/// </summary>
public static class TaskStateExtensions
{
    /// <summary>
    /// 一覧に出る状態かを返す。着手前・着手中・保留は一覧に出て、完了・中止は履歴へ移る（要件3章）。
    /// </summary>
    public static bool IsShownInList(this TaskState state)
    {
        return state is TaskState.NotStarted or TaskState.InProgress or TaskState.OnHold;
    }
}
