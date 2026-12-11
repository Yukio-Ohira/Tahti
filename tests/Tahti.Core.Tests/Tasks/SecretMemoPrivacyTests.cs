using System.Reflection;
using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 秘密のメモが、一覧、履歴、詳細の値に漏れないことを確かめる。要件2.2、2.4、2.6。
/// </summary>
/// <remarks>
/// 秘密のメモは、人に画面を見せるときに、メモがあること自体が伝わってはならない。
/// 一覧や履歴に、本文も、有無を示す値も出さない。履歴の検索の対象にもしない。
/// </remarks>
public sealed class SecretMemoPrivacyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateOnly Today = new(2026, 12, 2);

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    // メモの本文。ほかの表示や検索語と重ならない、特徴のある文字列にする
    private const string Secret = "上司には、まだ共有しない";
    private const string DraftSecret = "下書き中の機密メモ";

    private readonly FixedTimeProvider clock = new(Now);

    /// <summary>
    /// メモ（保存済みと下書き）を持つタスクを、一覧に1件、履歴に1件、持つ一覧を作る。
    /// </summary>
    private (TaskBoard Board, TaskItem Active, TaskItem Done) BoardWithMemos()
    {
        var board = new TaskBoard(clock);
        TaskItem active = board.AddTask("一覧にあるタスク", "案件A");
        TaskItem done = board.AddTask("履歴にあるタスク", "案件B");

        active.Memo.Edit(Secret);
        active.Memo.Commit();
        active.Memo.Edit(DraftSecret);
        done.Memo.Edit(Secret);
        done.Memo.Commit();
        board.Complete(done);
        return (board, active, done);
    }

    /// <summary>
    /// 表示の値（レコード）を、すべての公開プロパティの文字列にして、1つの文にする。
    /// 本文が、どの項目にも入っていないことを調べるために使う。
    /// </summary>
    private static string AllText(object value)
    {
        return string.Join(
            "|",
            value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => Convert.ToString(property.GetValue(value), System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// 一覧の行の値に、メモの本文（保存済みも下書きも）が含まれないことを確かめる（要件2.2）。
    /// </summary>
    [Theory]
    [InlineData(ListViewMode.Priority)]
    [InlineData(ListViewMode.ByProject)]
    public void 一覧の行に_メモの本文は含まれない(ListViewMode view)
    {
        (TaskBoard board, _, _) = BoardWithMemos();

        ListScreenModel model = ListScreenModel.Create(board, view, Today, Jst);

        IEnumerable<ListRow> rows = model.Rows.Concat(model.Groups.SelectMany(group => group.Rows));
        Assert.NotEmpty(rows);
        Assert.All(rows, row =>
        {
            string text = AllText(row);
            Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
            Assert.DoesNotContain(DraftSecret, text, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// メモを持つタスクと、持たないタスクで、一覧の行の値が同じ形になることを確かめる。
    /// 行の値から、メモの有無が分からない（要件2.2: 有無を示す印を出さない）。
    /// </summary>
    [Fact]
    public void メモの有無で_一覧の行の値は変わらない()
    {
        var withMemo = new TaskBoard(clock);
        TaskItem a = withMemo.AddTask("同じ本文", "案件A");
        a.Memo.Edit(Secret);
        a.Memo.Commit();
        a.Memo.Edit(DraftSecret);

        var withoutMemo = new TaskBoard(clock);
        withoutMemo.AddTask("同じ本文", "案件A");

        ListRow rowWith = ListScreenModel.Create(withMemo, ListViewMode.Priority, Today, Jst).Rows.Single();
        ListRow rowWithout = ListScreenModel.Create(withoutMemo, ListViewMode.Priority, Today, Jst).Rows.Single();

        // 識別子は、作るたびに変わるので、そろえて比べる
        Assert.Equal(rowWithout with { Id = rowWith.Id }, rowWith);
    }

    /// <summary>
    /// 詳細の値に、メモの本文が含まれないことを確かめる（要件2.2: メモの有無を示す印も出さない）。
    /// </summary>
    [Fact]
    public void 詳細の値に_メモの本文は含まれない()
    {
        (TaskBoard board, TaskItem active, _) = BoardWithMemos();

        DetailView detail = DetailView.Create(board, active.Id, Today, Jst);

        string text = AllText(detail);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(DraftSecret, text, StringComparison.Ordinal);
    }

    /// <summary>
    /// 履歴の行の値に、メモの本文が含まれないことを確かめる（要件2.4、2.6）。
    /// </summary>
    [Fact]
    public void 履歴の行に_メモの本文は含まれない()
    {
        (TaskBoard board, _, _) = BoardWithMemos();

        HistoryModel model = HistoryModel.Create(board, string.Empty, HistoryFilter.All, Today, Jst);

        HistoryRow row = Assert.Single(model.Rows);
        string text = AllText(row);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(DraftSecret, text, StringComparison.Ordinal);
    }

    /// <summary>
    /// 履歴の検索で、メモの本文（保存済みも下書きも）がヒットしないことを確かめる（要件2.4: 秘密のメモは検索の対象に含めない）。
    /// 検索で、メモの本文を探られると、メモの内容が漏れる。
    /// </summary>
    [Theory]
    [InlineData(Secret)]
    [InlineData("共有しない")]
    [InlineData(DraftSecret)]
    public void 履歴の検索で_メモの本文はヒットしない(string query)
    {
        (TaskBoard board, _, _) = BoardWithMemos();

        HistoryModel model = HistoryModel.Create(board, query, HistoryFilter.All, Today, Jst);

        Assert.Empty(model.Rows);
    }

    /// <summary>
    /// メモを持つ履歴のタスクと、持たない履歴のタスクで、履歴の行の値が同じ形になることを確かめる。
    /// 履歴の行から、メモの有無が分からない（要件2.2、2.6）。
    /// </summary>
    [Fact]
    public void メモの有無で_履歴の行の値は変わらない()
    {
        var withMemo = new TaskBoard(clock);
        TaskItem a = withMemo.AddTask("同じ本文", "案件A");
        a.Memo.Edit(Secret);
        a.Memo.Commit();
        withMemo.Complete(a);

        var withoutMemo = new TaskBoard(clock);
        withoutMemo.Complete(withoutMemo.AddTask("同じ本文", "案件A"));

        HistoryRow rowWith = HistoryModel.Create(withMemo, string.Empty, HistoryFilter.All, Today, Jst).Rows.Single();
        HistoryRow rowWithout = HistoryModel.Create(withoutMemo, string.Empty, HistoryFilter.All, Today, Jst).Rows.Single();

        Assert.Equal(rowWithout with { Id = rowWith.Id }, rowWith);
    }

    /// <summary>
    /// 一覧、履歴、詳細の値の型が、メモに関する項目（名前にメモ、下書きを含むもの）を持たないことを確かめる。
    /// 値を作る処理に、うっかりメモの項目を足しても、気づけるようにする。
    /// </summary>
    [Fact]
    public void 一覧と履歴と詳細の値は_メモに関する項目を持たない()
    {
        Type[] types = [typeof(ListRow), typeof(ListGroup), typeof(ListScreenModel), typeof(HistoryRow), typeof(HistoryModel), typeof(DetailView), typeof(DetailActions)];

        foreach (Type type in types)
        {
            IEnumerable<string> names = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name);
            Assert.DoesNotContain(names, name => name.Contains("Memo", StringComparison.OrdinalIgnoreCase) || name.Contains("Draft", StringComparison.OrdinalIgnoreCase));
        }
    }
}
