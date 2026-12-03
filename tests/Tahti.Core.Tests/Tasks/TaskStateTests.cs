using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// <see cref="TaskState"/> の、状態の数、一覧に出る状態、保存する値を確かめる。
/// </summary>
public sealed class TaskStateTests
{
    /// <summary>
    /// 状態が、要件3章の5つ（着手前・着手中・保留・完了・中止）から増減していないことを確かめる。
    /// </summary>
    [Fact]
    public void 状態は5つある()
    {
        Assert.Equal(5, Enum.GetValues<TaskState>().Length);
    }

    /// <summary>
    /// 一覧に出るのは着手前・着手中・保留だけで、完了と中止は履歴へ移ることを確かめる（要件3章）。
    /// </summary>
    /// <param name="state">確かめる状態。</param>
    /// <param name="expected">一覧に出るなら true。</param>
    [Theory]
    [InlineData(TaskState.NotStarted, true)]
    [InlineData(TaskState.InProgress, true)]
    [InlineData(TaskState.OnHold, true)]
    [InlineData(TaskState.Completed, false)]
    [InlineData(TaskState.Cancelled, false)]
    public void 一覧に出るのは着手前_着手中_保留だけ(TaskState state, bool expected)
    {
        Assert.Equal(expected, state.IsShownInList());
    }

    /// <summary>
    /// 状態を保存するときの数値が、変わっていないことを確かめる。
    /// 数値が変わると、保存済みのデータの意味が変わってしまう。
    /// </summary>
    [Fact]
    public void 保存する値は固定されている()
    {
        // 保存した値の意味が変わらないように、数値を固定している。この値を変える場合は、保存データの移行も必要になる。
        Assert.Equal(0, (int)TaskState.NotStarted);
        Assert.Equal(1, (int)TaskState.InProgress);
        Assert.Equal(2, (int)TaskState.OnHold);
        Assert.Equal(3, (int)TaskState.Completed);
        Assert.Equal(4, (int)TaskState.Cancelled);
    }
}
