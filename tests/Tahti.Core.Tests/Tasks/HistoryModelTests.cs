using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 履歴の表示の値（<see cref="HistoryModel"/>）が、要件2.4に沿って作られることを確かめる。
/// 履歴は、完了と中止を混ぜて新しい順に並べ、本文と案件名で検索でき、完了・中止で絞り込める。
/// </summary>
public sealed class HistoryModelTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 20, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateOnly Today = new(2026, 12, 2);

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly FixedTimeProvider clock = new(Start);

    /// <summary>
    /// 指定の日時に、タスクを完了または中止にする。時計をその日時に合わせてから、操作する。
    /// </summary>
    private void EndAt(TaskBoard board, TaskItem task, DateTimeOffset at, bool complete)
    {
        clock.Advance(at - clock.GetUtcNow());
        if (complete)
        {
            board.Complete(task);
        }
        else
        {
            board.Cancel(task);
        }
    }

    /// <summary>
    /// モックのサンプルデータ（mocks/shared/sample-data.md の履歴）と同じ内容の一覧を作る。
    /// 完了4件と中止1件を、完了日・中止日がばらばらの順で作る。
    /// </summary>
    private TaskBoard SampleBoard()
    {
        var board = new TaskBoard(clock);
        TaskItem old = board.AddTask("先月の議事録を整理する", "案件B");
        TaskItem cancelled = board.AddTask("旧システムの移行を検討する", "案件C");
        TaskItem order = board.AddTask("備品の発注書を作る", "案件C");
        TaskItem weekly = board.AddTask("週次報告を提出する", "案件B");
        TaskItem invoice = board.AddTask("請求書の宛名を修正する", "案件A");

        // 追加した順とは違う順で、完了・中止にする（並びが、操作の順ではなく、日時の順になることを確かめるため）
        EndAt(board, old, new DateTimeOffset(2026, 11, 20, 18, 0, 0, TimeSpan.FromHours(9)), complete: true);
        EndAt(board, cancelled, new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(9)), complete: false);
        EndAt(board, order, new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.FromHours(9)), complete: true);
        EndAt(board, weekly, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(9)), complete: true);
        EndAt(board, invoice, new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.FromHours(9)), complete: true);
        return board;
    }

    private static HistoryModel Create(TaskBoard board, string query = "", HistoryFilter filter = HistoryFilter.All)
    {
        return HistoryModel.Create(board, query, filter, Today, Jst);
    }

    /// <summary>
    /// 履歴は、完了と中止を混ぜて、完了日時または中止日時が新しい順に並ぶことを確かめる（要件2.4）。
    /// </summary>
    [Fact]
    public void 完了と中止を混ぜて_新しい順に並ぶ()
    {
        HistoryModel model = Create(SampleBoard());

        Assert.Equal(
            ["請求書の宛名を修正する", "週次報告を提出する", "備品の発注書を作る", "旧システムの移行を検討する", "先月の議事録を整理する"],
            model.Rows.Select(row => row.Title));
    }

    /// <summary>
    /// 行の状態の名前が、完了と中止になることを確かめる。
    /// </summary>
    [Fact]
    public void 行の状態の名前は_完了と中止になる()
    {
        HistoryModel model = Create(SampleBoard());

        Assert.Equal(["完了", "完了", "完了", "中止", "完了"], model.Rows.Select(row => row.StateName));
    }

    /// <summary>
    /// 一覧に出るタスク（着手前、着手中、保留）は、履歴に出ないことを確かめる。
    /// </summary>
    [Fact]
    public void 一覧に出るタスクは_履歴に出ない()
    {
        TaskBoard board = SampleBoard();
        TaskItem notStarted = board.AddTask("着手前のタスク");
        TaskItem working = board.AddTask("着手中のタスク");
        board.Start(working);
        TaskItem held = board.AddTask("保留のタスク");
        board.Hold(held);

        HistoryModel model = Create(board);

        Assert.Equal(5, model.Rows.Count);
        Assert.DoesNotContain(model.Rows, row => row.Id == notStarted.Id || row.Id == working.Id || row.Id == held.Id);
    }

    /// <summary>
    /// 履歴に、完了も中止もなければ、行は空になることを確かめる。
    /// </summary>
    [Fact]
    public void 完了も中止もないとき_履歴は空になる()
    {
        var board = new TaskBoard(clock);
        board.AddTask("まだ着手前");

        Assert.Empty(Create(board).Rows);
    }

    /// <summary>
    /// 絞り込みで、完了だけ、中止だけを出せることを確かめる（要件2.4）。
    /// </summary>
    [Theory]
    [InlineData(HistoryFilter.All, 5)]
    [InlineData(HistoryFilter.Completed, 4)]
    [InlineData(HistoryFilter.Cancelled, 1)]
    public void 絞り込みで_完了だけ_中止だけを出せる(HistoryFilter filter, int expectedCount)
    {
        HistoryModel model = Create(SampleBoard(), filter: filter);

        Assert.Equal(expectedCount, model.Rows.Count);
        if (filter == HistoryFilter.Completed)
        {
            Assert.All(model.Rows, row => Assert.Equal(TaskState.Completed, row.State));
        }

        if (filter == HistoryFilter.Cancelled)
        {
            Assert.All(model.Rows, row => Assert.Equal(TaskState.Cancelled, row.State));
        }
    }

    /// <summary>
    /// 本文で検索できることを確かめる（要件2.4）。部分一致で探す。
    /// </summary>
    [Fact]
    public void 本文で検索できる()
    {
        HistoryModel model = Create(SampleBoard(), query: "報告");

        Assert.Equal(["週次報告を提出する"], model.Rows.Select(row => row.Title));
    }

    /// <summary>
    /// 案件名で検索できることを確かめる（要件2.4）。
    /// </summary>
    [Fact]
    public void 案件名で検索できる()
    {
        HistoryModel model = Create(SampleBoard(), query: "案件C");

        Assert.Equal(["備品の発注書を作る", "旧システムの移行を検討する"], model.Rows.Select(row => row.Title));
    }

    /// <summary>
    /// 検索と絞り込みを、組み合わせられることを確かめる（モックの例: 「案件B」で検索し、完了に絞る）。
    /// </summary>
    [Fact]
    public void 検索と絞り込みを組み合わせられる()
    {
        HistoryModel model = Create(SampleBoard(), query: "案件C", filter: HistoryFilter.Completed);

        Assert.Equal(["備品の発注書を作る"], model.Rows.Select(row => row.Title));
    }

    /// <summary>
    /// 検索は、大文字と小文字を区別しないことと、検索語の前後の空白を取り除くことを確かめる。
    /// </summary>
    [Fact]
    public void 検索は_大文字小文字を区別せず_前後の空白を取り除く()
    {
        var board = new TaskBoard(clock);
        board.Complete(board.AddTask("Release ノートを書く", "Alpha"));

        Assert.Single(Create(board, query: "release").Rows);
        Assert.Single(Create(board, query: "  ALPHA  ").Rows);
        Assert.Single(Create(board, query: "   ").Rows);
    }

    /// <summary>
    /// 一致しない検索語のとき、行が空になることを確かめる。
    /// </summary>
    [Fact]
    public void 一致しない検索語のとき_行は空になる()
    {
        Assert.Empty(Create(SampleBoard(), query: "存在しない言葉").Rows);
    }

    /// <summary>
    /// 案件が未設定のタスクは、画面に出す名前「未分類」で検索できることを確かめる。
    /// 画面に見えている文字で探せるようにするため。
    /// </summary>
    [Fact]
    public void 案件が未設定のタスクは_未分類で検索できる()
    {
        var board = new TaskBoard(clock);
        board.Complete(board.AddTask("案件のないタスク"));
        board.Complete(board.AddTask("案件のあるタスク", "案件A"));

        HistoryModel model = Create(board, query: "未分類");

        Assert.Equal(["案件のないタスク"], model.Rows.Select(row => row.Title));
        Assert.Equal("未分類", model.Rows.Single().ProjectName);
    }

    /// <summary>
    /// 日付の書式を確かめる。同じ年は MM/dd、違う年は yyyy/MM/dd（期限の表示と同じ規則）。
    /// 完了日時は UTC などで保存されるため、利用者のタイムゾーンの日付に直してから書式にする。
    /// </summary>
    [Fact]
    public void 日付は_同じ年はMMdd_違う年はyyyyMMddで出す()
    {
        var board = new TaskBoard(clock);
        EndAt(board, board.AddTask("今年の完了"), new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(9)), complete: true);
        EndAt(board, board.AddTask("去年の中止"), new DateTimeOffset(2025, 3, 5, 10, 0, 0, TimeSpan.FromHours(9)), complete: false);

        HistoryModel model = Create(board);

        Assert.Equal("12/01", model.Rows.Single(row => row.Title == "今年の完了").DateText);
        Assert.Equal("2025/03/05", model.Rows.Single(row => row.Title == "去年の中止").DateText);
    }

    /// <summary>
    /// 日付は、利用者のタイムゾーンの日付で出すことを確かめる。
    /// 日本時間の月曜 00:30 は、UTC では日曜 15:30。UTC の日付のままだと、1日ずれる。
    /// </summary>
    [Fact]
    public void 日付は_利用者のタイムゾーンの日付で出す()
    {
        var board = new TaskBoard(clock);
        // UTC で記録した日時（日本時間では 12/01 の 00:30）
        EndAt(board, board.AddTask("日付をまたぐ完了"), new DateTimeOffset(2026, 11, 30, 15, 30, 0, TimeSpan.Zero), complete: true);

        HistoryModel model = Create(board);

        Assert.Equal("12/01", model.Rows.Single().DateText);
    }

    /// <summary>
    /// 中止日時のないタスク（保存の版 2 以前に中止したもの）は、日付を出さず、新しい順の最後に置くことを確かめる。
    /// </summary>
    [Fact]
    public void 中止日時のない中止のタスクは_日付を出さず_最後に置く()
    {
        var board = SampleBoard();
        var legacy = TaskItem.FromSnapshot(
            new TaskSnapshot(Guid.NewGuid(), TaskState.Cancelled, null, null, null, null, TaskState.NotStarted, "日時のない中止"),
            clock);
        // 履歴のタスクを含む一覧を、保存と読み込みと同じ方法（TaskBoard.From）で作る
        var all = board.Tasks.Append(legacy).ToList();
        var withLegacy = TaskBoard.From(all, board.OrderedItems, clock);

        HistoryModel model = Create(withLegacy);

        HistoryRow last = model.Rows[^1];
        Assert.Equal("日時のない中止", last.Title);
        Assert.Null(last.DateText);
        Assert.Equal(6, model.Rows.Count);
    }

    /// <summary>
    /// 同じ完了日時（または中止日時）のタスクは、識別子の順に並ぶことを確かめる（要件2.4、レビュー R-002）。
    /// 一覧に入れた順が、識別子の順と逆でも、並びは識別子の順になる。
    /// </summary>
    [Fact]
    public void 同じ日時のタスクは_一覧の順によらず識別子の順に並ぶ()
    {
        var small = new Guid("00000000-0000-0000-0000-000000000001");
        var large = new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff");
        DateTimeOffset endedAt = new(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(9));

        // 識別子の大きい方を、先に一覧へ入れる（一覧の順と、識別子の順を、逆にする）
        TaskItem first = TaskItem.FromSnapshot(
            new TaskSnapshot(large, TaskState.Completed, null, null, endedAt, null, TaskState.NotStarted, "先に入れた（識別子は大きい）"), clock);
        TaskItem second = TaskItem.FromSnapshot(
            new TaskSnapshot(small, TaskState.Cancelled, null, null, null, null, TaskState.NotStarted, "後に入れた（識別子は小さい）", null, endedAt), clock);
        var board = TaskBoard.From([first, second], [], clock);

        HistoryModel model = Create(board);

        Assert.Equal(["後に入れた（識別子は小さい）", "先に入れた（識別子は大きい）"], model.Rows.Select(row => row.Title));
    }

    /// <summary>
    /// 戻したタスクは、履歴から消えることを確かめる。再び完了すると、新しい日時で先頭に出る（要件3章）。
    /// </summary>
    [Fact]
    public void 一覧へ戻すと履歴から消え_再び完了すると先頭に出る()
    {
        TaskBoard board = SampleBoard();
        TaskItem target = board.Tasks.Single(task => task.Title == "備品の発注書を作る");

        board.Restore(target);
        Assert.DoesNotContain(Create(board).Rows, row => row.Id == target.Id);

        clock.Advance(TimeSpan.FromDays(30));
        board.Complete(target);
        Assert.Equal(target.Id, Create(board).Rows[0].Id);
    }
}
