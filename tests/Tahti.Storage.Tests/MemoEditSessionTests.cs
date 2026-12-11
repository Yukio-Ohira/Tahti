using Microsoft.Data.Sqlite;
using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>保存待ち・失敗・破棄が重なっても、最新の入力と確定した本文を失わないことを確かめる。</summary>
public sealed class MemoEditSessionTests : IDisposable
{
    private readonly TempDatabase database = new();

    /// <summary>一時データベースを消す。</summary>
    public void Dispose() => database.Dispose();

    /// <summary>保存開始後に追記した本文は、古い保存完了では消えず、次の保存で永続化される。</summary>
    [Fact]
    public async Task 下書きの保存中に追記しても_最新入力を保持する()
    {
        (ListSession session, MemoEditSession editor, Guid id) = CreateEditor();
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        editor.RememberEdit(id, "最初の下書き");
        Task<bool> first = editor.FlushAsync(id);
        Assert.False(first.IsCompleted);

        editor.RememberEdit(id, "追記した最新の下書き");
        transaction.Rollback();
        Assert.True(await first.WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("追記した最新の下書き", editor.View(id)!.Text);
        Assert.Equal("最初の下書き", session.Memo(id)!.Text);
        Assert.True(await editor.FlushAllAsync());
        Assert.Equal("追記した最新の下書き", Open().Memo(id)!.Text);
    }

    /// <summary>古い自動保存は、後の破棄で捨てる対象や、破棄後の新入力を取り違えない。</summary>
    [Fact]
    public async Task 自動保存と破棄が待機中に追記しても_新しい入力は破棄されない()
    {
        (_, MemoEditSession editor, Guid id) = CreateEditor();
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        editor.RememberEdit(id, "破棄する入力");
        Task<bool> first = editor.FlushAsync(id);
        Task<bool> stale = editor.FlushAsync(id);
        Task<bool> discard = editor.DiscardAsync(id, "破棄する入力");
        editor.RememberEdit(id, "破棄要求の後の新入力");
        Task<bool> exitSave = editor.FlushAllAsync();

        transaction.Rollback();
        Assert.All(await Task.WhenAll(first, stale, discard, exitSave).WaitAsync(TimeSpan.FromSeconds(10)), Assert.True);

        MemoView view = Open().Memo(id)!;
        Assert.Equal("保存済み", view.SavedText);
        Assert.Equal("破棄要求の後の新入力", view.Text);
        Assert.True(view.HasDraft);
    }

    /// <summary>終了直前に破棄を要求した入力を、終了の全保存が復活させない。</summary>
    [Fact]
    public async Task 保存待ちの破棄後に全保存しても_捨てた下書きは復活しない()
    {
        (_, MemoEditSession editor, Guid id) = CreateEditor();
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        editor.RememberEdit(id, "破棄する入力");
        Task<bool> save = editor.FlushAsync(id);
        Task<bool> discard = editor.DiscardAsync(id, "破棄する入力");
        Task<bool> exitSave = editor.FlushAllAsync();

        transaction.Rollback();
        await Task.WhenAll(save, discard, exitSave).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("保存済み", editor.View(id)!.Text);
        Assert.False(Open().Memo(id)!.HasDraft);
        Assert.False(editor.HasPendingEdit(id));
    }

    /// <summary>確定する本文はクリック時点の値にし、待機中の新入力は下書きとして別に残す。</summary>
    [Fact]
    public async Task 確定の保存中の追記は_確定本文と分けて下書きに残る()
    {
        (_, MemoEditSession editor, Guid id) = CreateEditor();
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        Task<bool> save = editor.SaveAsync(id, "今回確定する本文");
        editor.RememberEdit(id, "確定要求の後の追記");
        Task<bool> pending = editor.FlushAllAsync();
        transaction.Rollback();
        await Task.WhenAll(save, pending).WaitAsync(TimeSpan.FromSeconds(10));

        MemoView view = Open().Memo(id)!;
        Assert.Equal("今回確定する本文", view.SavedText);
        Assert.Equal("確定要求の後の追記", view.Text);
        Assert.True(view.HasDraft);
    }

    /// <summary>保存待ちは失敗と区別し、実際の失敗から確定で復旧した後は失敗注記を消す。</summary>
    [Fact]
    public async Task 保存失敗の入力を再試行でき_確定成功後は失敗の注記が消える()
    {
        (_, MemoEditSession editor, Guid id) = CreateEditor();
        editor.RememberEdit(id, "保存したい本文");
        Assert.Equal(MemoView.SavedNote, editor.View(id)!.Note);
        FailWrites();

        Assert.False(await editor.FlushAsync(id));
        Assert.Equal("保存したい本文", editor.View(id)!.Text);
        Assert.Equal(MemoView.FailedNote, editor.View(id)!.Note);
        Assert.Equal("保存済み", Open().Memo(id)!.Text);

        AllowWrites();
        Assert.True(await editor.SaveAsync(id, "保存したい本文"));
        Assert.Equal(MemoView.SavedNote, editor.View(id)!.Note);
        Assert.False(editor.HasPendingEdit(id));
        Assert.Equal("保存したい本文", Open().Memo(id)!.SavedText);
    }

    /// <summary>破棄自体が保存に失敗しても入力を残し、再度の破棄で確定本文に戻せる。</summary>
    [Fact]
    public async Task 破棄に失敗しても入力を保持し_再試行で破棄できる()
    {
        (ListSession session, MemoEditSession editor, Guid id) = CreateEditor();
        await session.EditMemoAsync(id, "ディスク上の下書き");
        editor.RememberEdit(id, "まだ書いていない編集");
        FailWrites();

        Assert.False(await editor.DiscardAsync(id, "まだ書いていない編集"));
        Assert.Equal("まだ書いていない編集", editor.View(id)!.Text);
        Assert.Equal(MemoView.FailedNote, editor.View(id)!.Note);

        AllowWrites();
        Assert.True(await editor.DiscardAsync(id, "まだ書いていない編集"));
        Assert.Equal("保存済み", editor.View(id)!.Text);
        Assert.Equal(MemoView.SavedNote, editor.View(id)!.Note);
        Assert.True(await editor.FlushAllAsync());
        Assert.False(Open().Memo(id)!.HasDraft);
    }

    /// <summary>保存中に別のメモを開いて入力しても、両方の内容をそれぞれのタスクに保存する。</summary>
    [Fact]
    public async Task 別タスクの入力を混ぜずに全保存できる()
    {
        (ListSession session, MemoEditSession editor, Guid firstId) = CreateEditor();
        await session.AddTaskAsync("別タスク");
        Guid secondId = session.Board.Tasks.Single(task => task.Id != firstId).Id;
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        editor.RememberEdit(firstId, "最初のタスクのメモ");
        Task<bool> first = editor.FlushAsync(firstId);
        editor.RememberEdit(secondId, "別タスクのメモ");
        Task<bool> all = editor.FlushAllAsync();
        transaction.Rollback();
        await Task.WhenAll(first, all).WaitAsync(TimeSpan.FromSeconds(10));

        ListSession reopened = Open();
        Assert.Equal("最初のタスクのメモ", reopened.Memo(firstId)!.Text);
        Assert.Equal("別タスクのメモ", reopened.Memo(secondId)!.Text);
    }

    private (ListSession Session, MemoEditSession Editor, Guid Id) CreateEditor()
    {
        ListSession session = Open();
        session.AddTask("タスク");
        Guid id = session.Board.Tasks.Single().Id;
        session.EditMemo(id, "保存済み");
        session.CommitMemo(id);
        return (session, new MemoEditSession(session), id);
    }

    private ListSession Open() => new(database.FilePath, TimeProvider.System, TimeZoneInfo.Utc);

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database.FilePath, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private void FailWrites() => database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, '保存失敗'); END;");

    private void AllowWrites() => database.Execute("DROP TRIGGER fail_insert;");
}
