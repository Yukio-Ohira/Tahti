namespace Tahti.Core.Tasks;

/// <summary>
/// 現在の状態では実行できない操作を、タスクに対して行おうとしたときの例外。
/// </summary>
/// <remarks>
/// 画面は、許された操作だけを出す前提である。この例外が出るのは、プログラムの誤りを意味する。
/// </remarks>
public sealed class InvalidTaskTransitionException : InvalidOperationException
{
    /// <summary>
    /// 操作と、操作を試みたときの状態を指定して作る。
    /// </summary>
    /// <param name="transition">実行しようとした操作。</param>
    /// <param name="currentState">操作を試みたときの状態。</param>
    public InvalidTaskTransitionException(TaskTransition transition, TaskState currentState)
        : base($"状態 {currentState} のタスクには、操作 {transition} を実行できません。")
    {
        Transition = transition;
        CurrentState = currentState;
    }

    /// <summary>実行しようとした操作。</summary>
    public TaskTransition Transition { get; }

    /// <summary>操作を試みたときの状態。</summary>
    public TaskState CurrentState { get; }
}
