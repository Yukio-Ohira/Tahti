using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 行の詳細の表示の値（<see cref="DetailView"/>）が、要件2.3、3章に沿って作られることを確かめる。
/// 画面は、この値を描いて操作を呼ぶだけにする。
/// </summary>
public sealed class DetailViewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateOnly Today = new(2026, 12, 9);

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly FixedTimeProvider clock = new(Now);

    /// <summary>
    /// 詳細の値は、行の識別子と、状態に応じた操作の可否を持つことを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 詳細は行の識別子と状態に応じた操作の可否を持つ()
    {
        var board = new TaskBoard(clock);
        TaskItem first = board.AddTask("一件目");
        board.Start(first);

        DetailView detail = DetailView.Create(board, first.Id, Today, Jst);

        Assert.Equal(first.Id, detail.Id);
        Assert.Equal(DetailActionRule.For(TaskState.InProgress), detail.Actions);
    }

    /// <summary>
    /// 詳細は、現在の案件と期限を持つことを確かめる。未分類は null、期限がなければ null。
    /// </summary>
    [Fact]
    public void 詳細は現在の案件と期限を持つ()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("一件目");
        board.AssignProject(task, "案件A");
        board.SetDueDate(task, new DateOnly(2026, 12, 10));

        DetailView detail = DetailView.Create(board, task.Id, Today, Jst);

        Assert.Equal("案件A", detail.Project);
        Assert.Equal("12/10", detail.DueText);
    }

    /// <summary>
    /// 未分類のタスクは、案件が null で、期限がなければ期限の文字も null であることを確かめる。
    /// </summary>
    [Fact]
    public void 未分類で期限のないタスクは_案件も期限も空になる()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("一件目");

        DetailView detail = DetailView.Create(board, task.Id, Today, Jst);

        Assert.Null(detail.Project);
        Assert.Null(detail.DueText);
    }

    /// <summary>
    /// 案件の候補は、一覧にある既存の案件名（未分類を除く、重複なし、出現順）であることを確かめる（要件2.3）。
    /// 既存の案件を選ぶか、新しい案件名を入力するため。
    /// </summary>
    [Fact]
    public void 案件の候補は既存の案件名を重複なしで出現順に持つ()
    {
        var board = new TaskBoard(clock);
        board.AddTask("一件目", "案件B");
        board.AddTask("二件目");
        board.AddTask("三件目", "案件A");
        board.AddTask("四件目", "案件B");
        TaskItem fifth = board.AddTask("五件目");

        DetailView detail = DetailView.Create(board, fifth.Id, Today, Jst);

        Assert.Equal(["案件B", "案件A"], detail.ProjectChoices);
    }

    /// <summary>
    /// 一覧にないタスクの識別子を渡したときは、拒否することを確かめる。
    /// </summary>
    [Fact]
    public void 一覧にないタスクの詳細は作れない()
    {
        var board = new TaskBoard(clock);
        board.AddTask("一件目");

        Assert.Throws<ArgumentException>(() => DetailView.Create(board, Guid.NewGuid(), Today, Jst));
    }

    /// <summary>
    /// 期限の入力欄の初期値は、入力の規則（DueDateInput）が読める形（yyyy-MM-dd）であることを確かめる（レビュー R-002）。
    /// 同じ年でも別の年でも、初期値を無編集で受け付け、元の期限のままになる。
    /// </summary>
    [Theory]
    [InlineData(2026, 12, 10)]
    [InlineData(2027, 1, 5)]
    public void 期限の入力欄の初期値は_無編集で読める形で_元の期限と同じになる(int year, int month, int day)
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("一件目");
        var due = new DateOnly(year, month, day);
        board.SetDueDate(task, due);

        DetailView detail = DetailView.Create(board, task.Id, Today, Jst);

        DueDateInputResult read = DueDateInput.Parse(detail.DueInput);
        Assert.True(read.IsValid);
        Assert.Equal(due, read.Date);
    }

    /// <summary>
    /// 期限がないタスクの入力欄の初期値は空で、無編集で離れても期限なしのままになることを確かめる。
    /// </summary>
    [Fact]
    public void 期限がなければ入力欄の初期値は空になる()
    {
        var board = new TaskBoard(clock);
        TaskItem task = board.AddTask("一件目");

        DetailView detail = DetailView.Create(board, task.Id, Today, Jst);

        Assert.Equal(string.Empty, detail.DueInput);
        DueDateInputResult read = DueDateInput.Parse(detail.DueInput);
        Assert.True(read.IsValid);
        Assert.Null(read.Date);
    }
}
