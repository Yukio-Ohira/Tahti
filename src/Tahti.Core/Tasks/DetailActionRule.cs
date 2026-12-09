namespace Tahti.Core.Tasks;

/// <summary>
/// 行の詳細に出せる操作の可否（要件2.2、3章）。
/// </summary>
/// <param name="CanHold">保留にできるか。着手前と着手中のとき。</param>
/// <param name="CanCancel">中止にできるか。着手前、着手中、保留のとき。</param>
/// <param name="CanComplete">直接完了にできるか。着手前と着手中のとき。保留からは直接完了できない（「再開」を経る）。</param>
/// <param name="CanResume">再開できるか。保留のとき。</param>
public readonly record struct DetailActions(bool CanHold, bool CanCancel, bool CanComplete, bool CanResume);

/// <summary>
/// 行の詳細に出す操作の可否の規則（要件3章）。
/// </summary>
/// <remarks>
/// <para>
/// 行の次の操作（<see cref="NextAction"/>）とは別に、詳細で出す操作を決める。
/// 画面は、この規則の結果を見て、できる操作だけを出す。画面に規則を書かない（AGENTS.md）。
/// </para>
/// <para>
/// 規則は、<see cref="TaskItem"/> の遷移の規則と一致させる。テストで、可否が実際の遷移の成否と一致することを確かめる。
/// </para>
/// </remarks>
public static class DetailActionRule
{
    /// <summary>
    /// 状態から、詳細に出せる操作の可否を返す。
    /// </summary>
    /// <param name="state">タスクの状態。</param>
    /// <returns>操作の可否。</returns>
    public static DetailActions For(TaskState state)
    {
        return state switch
        {
            // 着手前と着手中は、保留・中止・直接完了ができる（要件3章）
            TaskState.NotStarted => new DetailActions(CanHold: true, CanCancel: true, CanComplete: true, CanResume: false),
            TaskState.InProgress => new DetailActions(CanHold: true, CanCancel: true, CanComplete: true, CanResume: false),

            // 保留は、中止と再開ができる。直接完了はできない（再開を経る）
            TaskState.OnHold => new DetailActions(CanHold: false, CanCancel: true, CanComplete: false, CanResume: true),

            // 完了と中止は、一覧に出ず、詳細からも操作しない
            _ => new DetailActions(CanHold: false, CanCancel: false, CanComplete: false, CanResume: false),
        };
    }
}
