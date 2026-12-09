using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 行の詳細に出す操作の可否（<see cref="DetailActionRule"/>）を、要件3章と2.2（行の詳細から保留・中止を操作する）に沿って確かめる。
/// </summary>
public sealed class DetailActionRuleTests
{
    /// <summary>
    /// 状態ごとに、詳細で保留、中止、直接完了ができるかを確かめる（要件3章）。
    /// 保留から直接完了はできない（「再開」を経る）。
    /// </summary>
    [Theory]
    [InlineData(TaskState.NotStarted, true, true, true)]
    [InlineData(TaskState.InProgress, true, true, true)]
    [InlineData(TaskState.OnHold, false, true, false)]
    [InlineData(TaskState.Completed, false, false, false)]
    [InlineData(TaskState.Cancelled, false, false, false)]
    public void 状態ごとに保留と中止と直接完了の可否が決まる(TaskState state, bool canHold, bool canCancel, bool canComplete)
    {
        DetailActions actions = DetailActionRule.For(state);

        Assert.Equal(canHold, actions.CanHold);
        Assert.Equal(canCancel, actions.CanCancel);
        Assert.Equal(canComplete, actions.CanComplete);
    }

    /// <summary>
    /// 保留のタスクは「再開」を出すことを確かめる（再開の可否は、保留のときだけ真）。
    /// </summary>
    [Theory]
    [InlineData(TaskState.NotStarted, false)]
    [InlineData(TaskState.InProgress, false)]
    [InlineData(TaskState.OnHold, true)]
    [InlineData(TaskState.Completed, false)]
    [InlineData(TaskState.Cancelled, false)]
    public void 再開は保留のときだけ可能になる(TaskState state, bool canResume)
    {
        Assert.Equal(canResume, DetailActionRule.For(state).CanResume);
    }

    /// <summary>
    /// 規則の可否は、実際の操作（TaskItem）が成功する状態と一致することを確かめる。
    /// 画面に「できない操作」を出さないための規則が、実際の遷移の規則とずれないようにする。
    /// </summary>
    [Theory]
    [InlineData(TaskState.NotStarted)]
    [InlineData(TaskState.InProgress)]
    [InlineData(TaskState.OnHold)]
    [InlineData(TaskState.Completed)]
    [InlineData(TaskState.Cancelled)]
    public void 可否は実際の遷移の成否と一致する(TaskState state)
    {
        DetailActions actions = DetailActionRule.For(state);
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.FromHours(9)));

        Assert.Equal(actions.CanHold, TrySucceeds(state, task => task.Hold()));
        Assert.Equal(actions.CanCancel, TrySucceeds(state, task => task.Cancel()));
        Assert.Equal(actions.CanComplete, TrySucceeds(state, task => task.Complete()));
        Assert.Equal(actions.CanResume, TrySucceeds(state, task => task.Resume()));

        // 状態を作るための補助（TaskItem を指定の状態にする）
        bool TrySucceeds(TaskState target, Action<TaskItem> operation)
        {
            TaskItem task = Build(target, clock);
            try
            {
                operation(task);
                return true;
            }
            catch (InvalidTaskTransitionException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 指定の状態の、テスト用のタスクを作る。完了・中止は、着手前から遷移させて作る。
    /// </summary>
    private static TaskItem Build(TaskState state, TimeProvider clock)
    {
        var task = new TaskItem(clock);
        switch (state)
        {
            case TaskState.NotStarted:
                break;
            case TaskState.InProgress:
                task.Start();
                break;
            case TaskState.OnHold:
                task.Hold();
                break;
            case TaskState.Completed:
                task.Complete();
                break;
            case TaskState.Cancelled:
                task.Cancel();
                break;
        }

        return task;
    }
}
