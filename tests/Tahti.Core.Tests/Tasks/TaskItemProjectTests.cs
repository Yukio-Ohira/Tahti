using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// <see cref="TaskItem.AssignProject"/> の規則（案件名の扱いと、状態との関係）を確かめる。
/// </summary>
public sealed class TaskItemProjectTests
{
    private static readonly DateTimeOffset StartTime = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 作ったばかりのタスクは、案件を持たず、未分類であることを確かめる（要件2.3）。
    /// </summary>
    [Fact]
    public void 作ったタスクは未分類である()
    {
        var task = new TaskItem(new FixedTimeProvider(StartTime));

        Assert.Null(task.Project);
    }

    /// <summary>
    /// 案件名は前後の空白を除いて持ち、空白だけの名前と null は未分類になることを確かめる。
    /// </summary>
    /// <param name="input">割り当てる案件名。</param>
    /// <param name="expected">割り当てたあとの案件名。null は未分類。</param>
    [Theory]
    [InlineData("案件A", "案件A")]
    [InlineData("  案件A  ", "案件A")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void 案件名は前後の空白を除き_空白だけなら未分類になる(string? input, string? expected)
    {
        var task = new TaskItem(new FixedTimeProvider(StartTime));

        task.AssignProject(input);

        Assert.Equal(expected, task.Project);
    }

    /// <summary>
    /// 案件は、完了したタスクでも変えられ、状態は変わらないことを確かめる。
    /// 履歴の検索で案件名を使うため、完了や中止のタスクも案件を持つ。
    /// </summary>
    [Fact]
    public void 完了したタスクでも案件を変えられ_状態は変わらない()
    {
        var task = new TaskItem(new FixedTimeProvider(StartTime));
        task.Complete();

        task.AssignProject("案件A");

        Assert.Equal(TaskState.Completed, task.State);
        Assert.Equal("案件A", task.Project);
    }
}
