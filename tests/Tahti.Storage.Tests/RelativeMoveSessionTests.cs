using Microsoft.Data.Sqlite;
using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>ドラッグの移動が非同期の保存と再読み込みでも同じ結果になることを確かめる。</summary>
public sealed class RelativeMoveSessionTests : IDisposable
{
    private readonly TempDatabase database = new();

    /// <summary>テストで使ったデータベースを消す。</summary>
    public void Dispose() => database.Dispose();

    /// <summary>両表示で、前後への移動を一度の保存で確定し、再読み込み後も保つ。</summary>
    [Theory]
    [InlineData(ListViewMode.Priority, true, "C,A,X,B,Y")]
    [InlineData(ListViewMode.Priority, false, "X,B,Y,C,A")]
    [InlineData(ListViewMode.ByProject, true, "C,X,A,Y,B")]
    [InlineData(ListViewMode.ByProject, false, "B,X,C,Y,A")]
    public async Task 移動を保存し_再読み込みしても表示ごとの順序を保つ(ListViewMode view, bool before, string expected)
    {
        ListSession session = CreateTasks();
        Guid a = Id(session, "A");
        Guid c = Id(session, "C");

        Assert.True(session.CanMoveRelative(a, c, view));
        await session.MoveRelativeAsync(before ? c : a, before ? a : c, view, before);

        Assert.Equal(expected.Split(','), session.Board.OrderedItems.Select(task => task.Title));
        Assert.Equal(expected.Split(','), Open().Board.OrderedItems.Select(task => task.Title));
    }

    /// <summary>移動の保存が失敗したら表示と保存先の両方を保ち、同じ操作を再試行できる。</summary>
    [Fact]
    public async Task 保存失敗時は順序を変えず_再試行して保存できる()
    {
        ListSession session = CreateTasks();
        Guid a = Id(session, "A");
        Guid c = Id(session, "C");
        TaskBoard original = session.Board;
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        await Assert.ThrowsAsync<SaveFailedException>(() => session.MoveRelativeAsync(c, a, ListViewMode.ByProject, before: true));

        Assert.Same(original, session.Board);
        Assert.Equal(["A", "X", "B", "Y", "C"], Open().Board.OrderedItems.Select(task => task.Title));

        database.Execute("DROP TRIGGER fail_insert;");
        await session.MoveRelativeAsync(c, a, ListViewMode.ByProject, before: true);

        Assert.Equal(["C", "X", "A", "Y", "B"], Open().Board.OrderedItems.Select(task => task.Title));
    }

    /// <summary>無効な移動と同じ位置への移動は、保存先が書けない場合も保存を試みない。</summary>
    [Fact]
    public async Task 無効な移動と順序が変わらない移動では保存せず_一覧を差し替えない()
    {
        ListSession session = CreateTasks();
        Guid a = Id(session, "A");
        Guid b = Id(session, "B");
        Guid x = Id(session, "X");
        TaskBoard original = session.Board;
        Guid missing = Guid.NewGuid();
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, '不要な保存'); END;");

        Assert.False(session.CanMoveRelative(a, a, ListViewMode.Priority));
        Assert.False(session.CanMoveRelative(a, missing, ListViewMode.Priority));
        Assert.False(session.CanMoveRelative(missing, a, ListViewMode.Priority));
        Assert.False(session.CanMoveRelative(a, x, ListViewMode.ByProject));

        await session.MoveRelativeAsync(a, a, ListViewMode.Priority, before: true);
        await session.MoveRelativeAsync(a, missing, ListViewMode.Priority, before: true);
        await session.MoveRelativeAsync(missing, a, ListViewMode.Priority, before: false);
        await session.MoveRelativeAsync(a, x, ListViewMode.ByProject, before: false);
        await session.MoveRelativeAsync(a, x, ListViewMode.Priority, before: true);
        await session.MoveRelativeAsync(x, a, ListViewMode.Priority, before: false);
        await session.MoveRelativeAsync(a, b, ListViewMode.ByProject, before: true);
        await session.MoveRelativeAsync(b, a, ListViewMode.ByProject, before: false);

        Assert.Same(original, session.Board);
    }

    /// <summary>保存待ちで対象が完了したら、実行時に判定し直し、履歴から一覧へ戻さない。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 先行する保存で対象が一覧から外れたら_待っていた移動は何もしない(bool completeMoved)
    {
        ListSession session = CreateTasks();
        Guid a = Id(session, "A");
        Guid c = Id(session, "C");
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        Assert.True(session.CanMoveRelative(c, a, ListViewMode.Priority));

        Task completed = session.CompleteDirectlyAsync(completeMoved ? c : a);
        Task moved = session.MoveRelativeAsync(c, a, ListViewMode.Priority, before: true);
        Assert.False(moved.IsCompleted);

        transaction.Rollback();
        await Task.WhenAll(completed, moved).WaitAsync(TimeSpan.FromSeconds(10));

        Guid completedId = completeMoved ? c : a;
        Assert.Equal(TaskState.Completed, session.Board.Tasks.Single(task => task.Id == completedId).State);
        Assert.DoesNotContain(session.Board.OrderedItems, task => task.Id == completedId);
        Assert.Equal(completeMoved ? ["A", "X", "B", "Y"] : ["X", "B", "Y", "C"], Open().Board.OrderedItems.Select(task => task.Title));
    }

    /// <summary>案件変更の保存を待って実行するため、古いドラッグが別案件への移動に変わらない。</summary>
    [Fact]
    public async Task 先行する保存で案件が変わったら_案件内の移動を実行しない()
    {
        ListSession session = CreateTasks();
        Guid a = Id(session, "A");
        Guid c = Id(session, "C");
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        Assert.True(session.CanMoveRelative(c, a, ListViewMode.ByProject));

        Task projectChanged = session.AssignProjectAsync(c, "案件B");
        Task moved = session.MoveRelativeAsync(c, a, ListViewMode.ByProject, before: true);
        transaction.Rollback();
        await Task.WhenAll(projectChanged, moved).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["A", "X", "B", "Y", "C"], Open().Board.OrderedItems.Select(task => task.Title));
        Assert.Equal("案件B", session.Board.Tasks.Single(task => task.Id == c).Project);
        Assert.False(session.CanMoveRelative(c, a, ListViewMode.ByProject));
    }

    /// <summary>保存中に次の並び替えを受け付けても、呼び出し順に最新の一覧へ適用する。</summary>
    [Fact]
    public async Task 保存待ち中も呼び出し元へ戻り_続く移動を最新の順序へ適用する()
    {
        ListSession session = CreateTasks();
        Guid a = Id(session, "A");
        Guid b = Id(session, "B");
        Guid c = Id(session, "C");
        TaskBoard original = session.Board;
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();

        Task first = session.MoveRelativeAsync(c, a, ListViewMode.Priority, before: true);
        Task second = session.MoveRelativeAsync(b, c, ListViewMode.Priority, before: false);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        Assert.Same(original, session.Board);

        transaction.Rollback();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["C", "B", "A", "X", "Y"], Open().Board.OrderedItems.Select(task => task.Title));
    }

    private ListSession CreateTasks()
    {
        ListSession session = Open();
        foreach ((string title, string project) in new[] { ("A", "案件A"), ("X", "案件B"), ("B", "案件A"), ("Y", "案件B"), ("C", "案件A") })
        {
            session.AddTask(title);
            session.AssignProject(Id(session, title), project);
        }

        return session;
    }

    private ListSession Open() => new(database.FilePath, TimeProvider.System, TimeZoneInfo.Utc);

    private SqliteConnection OpenConnection()
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = database.FilePath, Pooling = false };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private static Guid Id(ListSession session, string title) => session.Board.Tasks.Single(task => task.Title == title).Id;
}
