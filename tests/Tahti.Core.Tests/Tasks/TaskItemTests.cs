using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// <see cref="TaskItem"/> の状態遷移を、要件3章と4章の規則に沿って確かめる。
/// </summary>
public sealed class TaskItemTests
{
    private static readonly DateTimeOffset StartTime = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly FixedTimeProvider clock = new(StartTime);

    /// <summary>
    /// 作ったばかりのタスクは着手前で、日時も戻り先も持たないことを確かめる。
    /// </summary>
    [Fact]
    public void 作ったタスクは着手前で_日時も戻り先も持たない()
    {
        var task = new TaskItem(clock);

        Assert.Equal(TaskState.NotStarted, task.State);
        Assert.Null(task.StartedAt);
        Assert.Null(task.CompletedAt);
        Assert.Null(task.ResumeState);
        Assert.Null(task.RestoreState);
    }

    /// <summary>
    /// 本線（着手前、着手中、完了）を進めると、着手日時と完了日時が、それぞれの時刻で記録されることを確かめる。
    /// </summary>
    [Fact]
    public void 本線を進めると_着手日時と完了日時が記録される()
    {
        var task = new TaskItem(clock);

        task.Start();
        DateTimeOffset startedAt = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromHours(2));
        task.Complete();

        Assert.Equal(TaskState.Completed, task.State);
        Assert.Equal(startedAt, task.StartedAt);
        Assert.Equal(startedAt.AddHours(2), task.CompletedAt);
    }

    /// <summary>
    /// 着手前から直接完了すると、着手日時は空のままになることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 着手前から直接完了すると_着手日時は空のまま()
    {
        var task = new TaskItem(clock);

        task.Complete();

        Assert.Equal(TaskState.Completed, task.State);
        Assert.Null(task.StartedAt);
        Assert.Equal(StartTime, task.CompletedAt);
    }

    /// <summary>
    /// 保留にしてから再開すると、保留にする前の状態へ戻り、再開先が消えることを確かめる。
    /// </summary>
    /// <param name="before">保留にする前の状態を作るために、着手するか。</param>
    /// <param name="expected">再開したあとの状態。</param>
    [Theory]
    [InlineData(false, TaskState.NotStarted)]
    [InlineData(true, TaskState.InProgress)]
    public void 保留から再開すると_保留前の状態に戻る(bool before, TaskState expected)
    {
        var task = new TaskItem(clock);
        if (before)
        {
            task.Start();
        }

        task.Hold();
        Assert.Equal(TaskState.OnHold, task.State);
        Assert.Equal(expected, task.ResumeState);

        task.Resume();
        Assert.Equal(expected, task.State);
        Assert.Null(task.ResumeState);
    }

    /// <summary>
    /// 完了から一覧へ戻すと、完了の直前の状態へ戻り、完了日時だけが消えることを確かめる（要件3章）。
    /// 着手日時は、戻したあとも残る。
    /// </summary>
    [Fact]
    public void 完了から一覧へ戻すと_直前の状態に戻り_完了日時だけが消える()
    {
        var task = new TaskItem(clock);
        task.Start();
        DateTimeOffset startedAt = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromHours(1));
        task.Complete();

        task.Restore();

        Assert.Equal(TaskState.InProgress, task.State);
        Assert.Equal(startedAt, task.StartedAt);
        Assert.Null(task.CompletedAt);
        Assert.Null(task.RestoreState);
    }

    /// <summary>
    /// 着手前から直接完了したタスクを一覧へ戻すと、着手中ではなく着手前へ戻ることを確かめる（要件3章）。
    /// 戻した直後の状態、着手日時、完了日時、復帰先を確かめる。
    /// </summary>
    [Fact]
    public void 着手前から直接完了したタスクを一覧へ戻すと_着手前に戻る()
    {
        var task = new TaskItem(clock);
        task.Complete();
        Assert.Equal(TaskState.NotStarted, task.RestoreState);

        task.Restore();

        Assert.Equal(TaskState.NotStarted, task.State);
        Assert.Null(task.StartedAt);
        Assert.Null(task.CompletedAt);
        Assert.Null(task.RestoreState);
    }

    /// <summary>
    /// 一覧へ戻したタスクを再び完了すると、新しい完了日時が記録されることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 戻してから再び完了すると_新しい完了日時が記録される()
    {
        var task = new TaskItem(clock);
        task.Complete();
        task.Restore();
        clock.Advance(TimeSpan.FromDays(3));

        task.Complete();

        Assert.Equal(StartTime.AddDays(3), task.CompletedAt);
    }

    /// <summary>
    /// 中止から一覧へ戻すと、中止の直前の状態へ戻ることを確かめる。
    /// </summary>
    /// <param name="start">中止の前に着手するか。</param>
    /// <param name="expected">戻したあとの状態。</param>
    [Theory]
    [InlineData(false, TaskState.NotStarted)]
    [InlineData(true, TaskState.InProgress)]
    public void 中止から一覧へ戻すと_直前の状態に戻る(bool start, TaskState expected)
    {
        var task = new TaskItem(clock);
        if (start)
        {
            task.Start();
        }

        task.Cancel();
        Assert.Equal(TaskState.Cancelled, task.State);
        Assert.Null(task.CompletedAt);

        task.Restore();
        Assert.Equal(expected, task.State);
        Assert.Null(task.RestoreState);
    }

    /// <summary>
    /// 要件4章の受け入れ条件のうち、再起動を除いた流れを確かめる。
    /// 「着手中のタスクを保留にし、中止にする。履歴から戻すと保留に戻り、再開すると着手中に戻る。」
    /// 再起動をはさむ確認は、保存の機能を作るときに行う。
    /// </summary>
    [Fact]
    public void 着手中から保留して中止したタスクは_戻すと保留になり_再開すると着手中に戻る()
    {
        var task = new TaskItem(clock);
        task.Start();
        task.Hold();
        task.Cancel();

        Assert.Equal(TaskState.Cancelled, task.State);
        Assert.Equal(TaskState.OnHold, task.RestoreState);
        Assert.Equal(TaskState.InProgress, task.ResumeState);

        task.Restore();
        Assert.Equal(TaskState.OnHold, task.State);
        Assert.Equal(TaskState.InProgress, task.ResumeState);

        task.Resume();
        Assert.Equal(TaskState.InProgress, task.State);
        Assert.Null(task.ResumeState);
        Assert.Null(task.RestoreState);
    }

    /// <summary>
    /// すべての状態と操作の組み合わせについて、許されない遷移が例外になり、状態が変わらないことを確かめる。
    /// </summary>
    /// <param name="state">操作を試みる前の状態。</param>
    /// <param name="transition">試みる操作。</param>
    [Theory]
    [MemberData(nameof(InvalidTransitions))]
    public void 許されない遷移は例外になり_状態は変わらない(TaskState state, TaskTransition transition)
    {
        TaskItem task = CreateInState(state);

        var exception = Assert.Throws<InvalidTaskTransitionException>(() => Apply(task, transition));

        Assert.Equal(transition, exception.Transition);
        Assert.Equal(state, exception.CurrentState);
        Assert.Equal(state, task.State);
    }

    /// <summary>
    /// 許される遷移の一覧が、要件3章の表と一致していることを確かめる。
    /// 許されない遷移のテストと合わせて、5つの状態と6つの操作の、すべての組み合わせを確かめる。
    /// </summary>
    [Fact]
    public void 許される遷移は要件3章のとおり()
    {
        var expected = new HashSet<(TaskState, TaskTransition)>
        {
            (TaskState.NotStarted, TaskTransition.Start),
            (TaskState.NotStarted, TaskTransition.Complete),
            (TaskState.NotStarted, TaskTransition.Hold),
            (TaskState.NotStarted, TaskTransition.Cancel),
            (TaskState.InProgress, TaskTransition.Complete),
            (TaskState.InProgress, TaskTransition.Hold),
            (TaskState.InProgress, TaskTransition.Cancel),
            (TaskState.OnHold, TaskTransition.Resume),
            (TaskState.OnHold, TaskTransition.Cancel),
            (TaskState.Completed, TaskTransition.Restore),
            (TaskState.Cancelled, TaskTransition.Restore),
        };

        var actual = new HashSet<(TaskState, TaskTransition)>();
        foreach (TaskState state in Enum.GetValues<TaskState>())
        {
            foreach (TaskTransition transition in Enum.GetValues<TaskTransition>())
            {
                TaskItem task = CreateInState(state);
                try
                {
                    Apply(task, transition);
                    actual.Add((state, transition));
                }
                catch (InvalidTaskTransitionException)
                {
                    // 許されない遷移。actual に入れない
                }
            }
        }

        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// 許されない遷移（状態と操作の組み合わせ）の一覧。
    /// </summary>
    public static TheoryData<TaskState, TaskTransition> InvalidTransitions()
    {
        var data = new TheoryData<TaskState, TaskTransition>
        {
            { TaskState.NotStarted, TaskTransition.Resume },
            { TaskState.NotStarted, TaskTransition.Restore },
            { TaskState.InProgress, TaskTransition.Start },
            { TaskState.InProgress, TaskTransition.Resume },
            { TaskState.InProgress, TaskTransition.Restore },
            { TaskState.OnHold, TaskTransition.Start },
            { TaskState.OnHold, TaskTransition.Complete },
            { TaskState.OnHold, TaskTransition.Hold },
            { TaskState.OnHold, TaskTransition.Restore },
            { TaskState.Completed, TaskTransition.Start },
            { TaskState.Completed, TaskTransition.Complete },
            { TaskState.Completed, TaskTransition.Hold },
            { TaskState.Completed, TaskTransition.Resume },
            { TaskState.Completed, TaskTransition.Cancel },
            { TaskState.Cancelled, TaskTransition.Start },
            { TaskState.Cancelled, TaskTransition.Complete },
            { TaskState.Cancelled, TaskTransition.Hold },
            { TaskState.Cancelled, TaskTransition.Resume },
            { TaskState.Cancelled, TaskTransition.Cancel },
        };
        return data;
    }

    /// <summary>
    /// 指定した状態のタスクを、許された操作だけで作る。
    /// </summary>
    private TaskItem CreateInState(TaskState state)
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
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, "テストで扱わない状態です。");
        }

        return task;
    }

    /// <summary>
    /// 操作を、対応するメソッドの呼び出しに変える。
    /// </summary>
    private static void Apply(TaskItem task, TaskTransition transition)
    {
        switch (transition)
        {
            case TaskTransition.Start:
                task.Start();
                break;
            case TaskTransition.Complete:
                task.Complete();
                break;
            case TaskTransition.Hold:
                task.Hold();
                break;
            case TaskTransition.Resume:
                task.Resume();
                break;
            case TaskTransition.Cancel:
                task.Cancel();
                break;
            case TaskTransition.Restore:
                task.Restore();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(transition), transition, "テストで扱わない操作です。");
        }
    }
}
