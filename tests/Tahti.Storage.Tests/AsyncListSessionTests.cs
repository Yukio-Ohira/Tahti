using Microsoft.Data.Sqlite;
using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>
/// 非同期の保存が、呼び出し元を止めず、成功時だけ一覧へ順に反映されることを確かめる。
/// </summary>
public sealed class AsyncListSessionTests : IDisposable
{
    private readonly TempDatabase database = new();
    private readonly TestClock clock = new(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));

    /// <summary>
    /// 一時的なデータベースのファイルを消す。
    /// </summary>
    public void Dispose() => database.Dispose();

    /// <summary>
    /// SQLite の書き込みロック中でも操作の Task を返し、完了までは一覧を差し替えない。
    /// 後続の変更は、最初の保存が成功した後の一覧へ適用する。
    /// </summary>
    [Fact]
    public async Task 書き込みロック中は呼び出し元へ戻り_後続の操作も順に保存する()
    {
        ListSession session = Open();
        session.AddTask("元のタスク");
        Guid id = session.Board.OrderedItems[0].Id;
        TaskBoard before = session.Board;
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();

        Task first = session.AddTaskAsync("後から追加するタスク");
        Task second = session.AssignProjectAsync(id, "案件A");
        Task pending = session.WaitForPendingOperationsAsync();

        // ロックは、この呼び出し元で解除する。保存が同期なら、ここまで戻ってこられない。
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        Assert.False(pending.IsCompleted);
        Assert.Same(before, session.Board);
        Assert.Single(session.Board.Tasks);

        transaction.Rollback();
        await Task.WhenAll(first, second, pending).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotSame(before, session.Board);
        Assert.Equal(["元のタスク", "後から追加するタスク"], session.Board.OrderedItems.Select(task => task.Title));
        Assert.Equal("案件A", session.Board.Tasks.Single(task => task.Id == id).Project);
        ListSession reopened = Open();
        Assert.Equal(2, reopened.Board.Tasks.Count);
        Assert.Equal("案件A", reopened.Board.Tasks.Single(task => task.Id == id).Project);
    }

    /// <summary>
    /// 保存に失敗しても元の一覧と下書きを保ち、待機列を解放して再試行できる。
    /// </summary>
    [Fact]
    public async Task 保存が失敗しても下書きと元の一覧を保ち_再試行できる()
    {
        ListSession session = Open();
        await session.AddTaskAsync("タスク");
        Guid id = session.Board.OrderedItems[0].Id;
        await session.EditMemoAsync(id, "既に記録した下書き");
        TaskBoard before = session.Board;
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        await Assert.ThrowsAsync<SaveFailedException>(() => session.SaveMemoAsync(id, "確定したい最新の内容"));
        await session.WaitForPendingOperationsAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Same(before, session.Board);
        Assert.Equal("既に記録した下書き", MemoOf(session, id).DraftText);
        Assert.Equal("既に記録した下書き", MemoOf(Open(), id).DraftText);

        database.Execute("DROP TRIGGER fail_insert;");
        await session.SaveMemoAsync(id, "確定したい最新の内容").WaitAsync(TimeSpan.FromSeconds(10));

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("確定したい最新の内容", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 編集欄から直接確定するとき、下書きを途中で保存せずに本文と確定を一度に保存する。
    /// </summary>
    [Fact]
    public async Task 保存は編集欄の内容を一度に確定し_途中の下書きを書き込まない()
    {
        ListSession session = Open();
        await session.AddTaskAsync("タスク");
        Guid id = session.Board.OrderedItems[0].Id;
        database.Execute("CREATE TRIGGER reject_draft BEFORE INSERT ON tasks WHEN NEW.memo_draft IS NOT NULL BEGIN SELECT RAISE(ABORT, '途中の下書きは保存しない'); END;");

        await session.SaveMemoAsync(id, "直接確定する内容");

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("直接確定する内容", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 記録済みの下書きから保存済みと同じ文へ戻して保存しても、下書きの削除を保存する。
    /// </summary>
    [Fact]
    public async Task 保存済みと同じ文を確定すると_以前の下書きは消える()
    {
        ListSession session = Open();
        await session.AddTaskAsync("タスク");
        Guid id = session.Board.OrderedItems[0].Id;
        await session.SaveMemoAsync(id, "保存済み");
        await session.EditMemoAsync(id, "以前の下書き");

        await session.SaveMemoAsync(id, "保存済み");

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("保存済み", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 先行する下書きの保存を待って破棄し、破棄が後から上書きされないことを確かめる。
    /// </summary>
    [Fact]
    public async Task 下書きの保存中に破棄を受け付けても_最後に下書きが消える()
    {
        ListSession session = Open();
        await session.AddTaskAsync("タスク");
        Guid id = session.Board.OrderedItems[0].Id;
        await session.SaveMemoAsync(id, "保存済み");
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();

        Task edit = session.EditMemoAsync(id, "破棄する下書き");
        Task discard = session.DiscardMemoDraftAsync(id);
        Task pending = session.WaitForPendingOperationsAsync();
        Assert.False(discard.IsCompleted);

        transaction.Rollback();
        await pending.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.WhenAll(edit, discard);

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("保存済み", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 規則違反で保存前に失敗した操作も、後続の操作を止めない。
    /// </summary>
    [Fact]
    public async Task 操作が規則違反で失敗しても_後続の操作を保存できる()
    {
        ListSession session = Open();

        await Assert.ThrowsAsync<ArgumentException>(() => session.AdvanceNextAsync(Guid.NewGuid()));
        await session.AddTaskAsync("後続のタスク").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("後続のタスク", Assert.Single(Open().Board.Tasks).Title);
    }

    private ListSession Open() => new(database.FilePath, clock, TimeZoneInfo.Utc);

    private SqliteConnection OpenConnection()
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = database.FilePath, Pooling = false };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private static SecretMemo MemoOf(ListSession session, Guid id) => session.Board.Tasks.Single(task => task.Id == id).Memo;
}
