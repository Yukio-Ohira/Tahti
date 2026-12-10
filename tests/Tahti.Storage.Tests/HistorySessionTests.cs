using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>
/// 履歴の操作（<see cref="ListSession.History"/> と <see cref="ListSession.RestoreToList"/>）を、実際の SQLite のファイルで確かめる。
/// 要件2.4、3章、4章。
/// </summary>
public sealed class HistorySessionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));

    // 日本時間（+09:00）。実行する環境のタイムゾーンに左右されないよう、固定のオフセットで作る
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    private readonly TestClock clock = new(Now);
    private readonly TempDatabase database = new();

    /// <summary>
    /// 一時的なデータベースのファイルを消す。
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }

    private ListSession Open() => new(database.FilePath, clock, Jst);

    /// <summary>
    /// 履歴の先頭の行の識別子。
    /// </summary>
    private static Guid FirstHistoryId(ListSession session) => session.History(string.Empty, HistoryFilter.All).Rows[0].Id;

    /// <summary>
    /// 要件4章の受け入れ条件を、再起動をはさんで確かめる。
    /// 「着手中のタスクを保留にし、中止にする。アプリを再起動する。履歴から戻すと保留に戻り、再開すると着手中に戻る。」
    /// </summary>
    [Fact]
    public void 着手中から保留して中止し_再起動して戻すと保留に戻り_再開すると着手中に戻る()
    {
        ListSession session = Open();
        session.AddTask("見積書を確認する");
        Guid id = session.Board.OrderedItems[0].Id;
        session.AdvanceNext(id);
        session.Hold(id);
        session.Cancel(id);

        // 再起動（新しい窓口で、保存先から読み直す）
        ListSession reopened = Open();
        Assert.Empty(reopened.Board.OrderedItems);
        Assert.Equal(id, FirstHistoryId(reopened));

        reopened.RestoreToList(id);
        Assert.Equal(TaskState.OnHold, Open().Board.OrderedItems.Single().State);

        reopened.Resume(id);
        TaskItem resumed = Open().Board.OrderedItems.Single();
        Assert.Equal(TaskState.InProgress, resumed.State);
        Assert.Null(resumed.CancelledAt);
        Assert.Null(resumed.ResumeState);
        Assert.Null(resumed.RestoreState);
    }

    /// <summary>
    /// 中止日時が保存され、再起動しても、履歴に中止の日付が出ることを確かめる。
    /// </summary>
    [Fact]
    public void 中止日時は保存され_再起動後の履歴に中止の日付が出る()
    {
        ListSession session = Open();
        session.AddTask("旧システムの移行を検討する");
        session.Cancel(session.Board.OrderedItems[0].Id);

        HistoryRow row = Open().History(string.Empty, HistoryFilter.All).Rows.Single();

        Assert.Equal("中止", row.StateName);
        Assert.Equal("12/02", row.DateText);
    }

    /// <summary>
    /// 一覧へ戻すと、優先順の末尾に置かれ、完了日が消えて、期限は変わらないことを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 一覧へ戻すと_優先順の末尾に置かれ_期限は変わらない()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        session.AddTask("二件目");
        Guid first = session.Board.OrderedItems[0].Id;
        Guid second = session.Board.OrderedItems[1].Id;
        session.SetDueDate(first, new DateOnly(2026, 12, 20));
        session.CompleteDirectly(first);
        Assert.Equal([second], session.Board.OrderedItems.Select(task => task.Id));

        session.RestoreToList(first);

        ListSession reopened = Open();
        Assert.Equal([second, first], reopened.Board.OrderedItems.Select(task => task.Id));
        TaskItem restored = reopened.Board.OrderedItems[1];
        Assert.Null(restored.CompletedAt);
        Assert.Equal(new DateOnly(2026, 12, 20), restored.DueDate);
        Assert.Empty(reopened.History(string.Empty, HistoryFilter.All).Rows);
    }

    /// <summary>
    /// 戻したタスクを再び完了すると、新しい完了日が記録されることを確かめる（要件3章）。
    /// </summary>
    [Fact]
    public void 戻して再び完了すると_新しい完了日が記録される()
    {
        ListSession session = Open();
        session.AddTask("やり直すタスク");
        Guid id = session.Board.OrderedItems[0].Id;
        session.CompleteDirectly(id);
        session.RestoreToList(id);
        clock.Advance(TimeSpan.FromDays(5));

        session.CompleteDirectly(id);

        HistoryRow row = Open().History(string.Empty, HistoryFilter.All).Rows.Single();
        Assert.Equal("12/07", row.DateText);
    }

    /// <summary>
    /// 一覧へ戻す操作の保存に失敗したとき、タスクは履歴に残り、解除後の再試行が二重にならないことを確かめる。
    /// 戻したのに保存されていない、という食い違いを残さない。
    /// </summary>
    [Fact]
    public void 一覧へ戻す保存に失敗しても_履歴に残り_再試行は二重にならない()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        Guid id = session.Board.OrderedItems[0].Id;
        session.CompleteDirectly(id);
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        Assert.Throws<SaveFailedException>(() => session.RestoreToList(id));

        // 失敗しても、履歴に残り、一覧には出ない
        Assert.Equal(id, FirstHistoryId(session));
        Assert.Empty(session.Board.OrderedItems);

        database.Execute("DROP TRIGGER fail_insert;");
        session.RestoreToList(id);

        Assert.Equal([id], Open().Board.OrderedItems.Select(task => task.Id));
        Assert.Empty(Open().History(string.Empty, HistoryFilter.All).Rows);
    }

    /// <summary>
    /// 履歴にないタスク（一覧に出ているタスク）を戻そうとすると、拒否され、一覧は変わらないことを確かめる。
    /// </summary>
    [Fact]
    public void 履歴にないタスクを戻そうとすると_拒否され_一覧は変わらない()
    {
        ListSession session = Open();
        session.AddTask("一覧にあるタスク");
        Guid id = session.Board.OrderedItems[0].Id;

        Assert.Throws<InvalidTaskTransitionException>(() => session.RestoreToList(id));

        Assert.Equal(TaskState.NotStarted, Open().Board.OrderedItems.Single().State);
    }

    /// <summary>
    /// 同じ日時の完了・中止2件の並びが、保存して読み直しても、入れ替わらないことを確かめる（要件2.4、レビュー R-002）。
    /// 履歴のタスクは並び順を保存しないため、読み込みの順は識別子の順になる。一覧に入れた順と識別子の順が逆でも、
    /// 保存の前と、読み直したあとで、履歴の並びが同じになる。
    /// </summary>
    [Fact]
    public void 同じ日時の履歴の並びは_保存して読み直しても変わらない()
    {
        var small = new Guid("00000000-0000-0000-0000-000000000001");
        var large = new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff");
        DateTimeOffset endedAt = Now.AddDays(-1);

        // 識別子の大きい方（完了）を先に入れ、小さい方（中止）を後に入れる。一覧の順と識別子の順が逆になる
        TaskItem completed = TaskItem.FromSnapshot(
            new TaskSnapshot(large, TaskState.Completed, null, null, endedAt, null, TaskState.NotStarted, "完了した方"), clock);
        TaskItem cancelled = TaskItem.FromSnapshot(
            new TaskSnapshot(small, TaskState.Cancelled, null, null, null, null, TaskState.NotStarted, "中止した方", null, endedAt), clock);
        var board = TaskBoard.From([completed, cancelled], [], clock);
        new TaskRepository(database.FilePath).Save(board);

        string[] titles = ["中止した方", "完了した方"];
        Assert.Equal(titles, HistoryModel.Create(board, string.Empty, HistoryFilter.All, new DateOnly(2026, 12, 2), Jst).Rows.Select(row => row.Title));

        // 再起動（新しい窓口で、保存先から読み直す）しても、同じ順になる
        Assert.Equal(titles, Open().History(string.Empty, HistoryFilter.All).Rows.Select(row => row.Title));
    }

    /// <summary>
    /// 検索と絞り込みが、保存したデータに対して働くことを確かめる。
    /// </summary>
    [Fact]
    public void 履歴の検索と絞り込みは_保存したデータに対して働く()
    {
        ListSession session = Open();
        session.AddTask("請求書を直す");
        session.AddTask("旧システムを検討する");
        session.AssignProject(session.Board.OrderedItems[1].Id, "案件C");
        session.CompleteDirectly(session.Board.OrderedItems[0].Id);
        session.Cancel(session.Board.OrderedItems[0].Id);

        ListSession reopened = Open();

        Assert.Equal(2, reopened.History(string.Empty, HistoryFilter.All).Rows.Count);
        Assert.Equal(["旧システムを検討する"], reopened.History("案件C", HistoryFilter.All).Rows.Select(row => row.Title));
        Assert.Equal(["請求書を直す"], reopened.History(string.Empty, HistoryFilter.Completed).Rows.Select(row => row.Title));
        Assert.Empty(reopened.History("案件C", HistoryFilter.Completed).Rows);
    }
}
