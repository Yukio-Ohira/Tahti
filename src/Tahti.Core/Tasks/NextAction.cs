namespace Tahti.Core.Tasks;

/// <summary>
/// 行ごとに出す「次へ進める操作」（要件2.2、3章）。1行に1つだけ出す。
/// </summary>
/// <remarks>
/// 対応は次のとおり。着手前は「着手」、着手中は「完了」、保留は「再開」（要件3章。保留からは直接完了できないため、再開を出す）。
/// 完了と中止は一覧に出ないため、対応はない。中止と保留は、行の詳細から操作する。
/// </remarks>
public static class NextAction
{
    /// <summary>
    /// 状態から、行に出す次の操作を返す。一覧に出ない状態は、操作がないため null。
    /// </summary>
    /// <param name="state">タスクの状態。</param>
    /// <returns>次の操作。出さない場合は null。</returns>
    public static TaskTransition? For(TaskState state)
    {
        return state switch
        {
            TaskState.NotStarted => TaskTransition.Start,
            TaskState.InProgress => TaskTransition.Complete,
            TaskState.OnHold => TaskTransition.Resume,
            _ => null,
        };
    }
}
