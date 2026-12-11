using Tahti.Core.Tasks;

namespace Tahti.Storage.Tests;

/// <summary>
/// 秘密のメモの操作（<see cref="ListSession.EditMemo"/>、<see cref="ListSession.CommitMemo"/>、<see cref="ListSession.DiscardMemoDraft"/>）を、
/// 実際の SQLite のファイルで確かめる。要件2.5、4章、10章。
/// </summary>
public sealed class MemoSessionTests : IDisposable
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

    private static SecretMemo MemoOf(ListSession session, Guid id) => session.Board.Tasks.Single(task => task.Id == id).Memo;

    /// <summary>
    /// タスクを1件作り、識別子を返す。
    /// </summary>
    private static Guid AddTask(ListSession session)
    {
        session.AddTask("設計レビューの指摘を取りまとめる");
        return session.Board.OrderedItems[0].Id;
    }

    /// <summary>
    /// メモを書いて保存すると、再起動しても、保存済みの本文が残ることを確かめる（要件2.5）。
    /// </summary>
    [Fact]
    public void メモを保存すると_再起動しても保存済みの本文が残る()
    {
        ListSession session = Open();
        Guid id = AddTask(session);
        session.EditMemo(id, "Aさんの指摘は、仕様の誤解が原因。");
        session.CommitMemo(id);

        SecretMemo reopened = MemoOf(Open(), id);

        Assert.Equal("Aさんの指摘は、仕様の誤解が原因。", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 編集中の内容（下書き）が、保存先に書き込まれ、再起動しても残ることを確かめる（要件2.5）。
    /// 開くと、下書きを優先して表示する。
    /// </summary>
    [Fact]
    public void 下書きは保存先へ書き込まれ_再起動しても残る()
    {
        ListSession session = Open();
        Guid id = AddTask(session);
        session.EditMemo(id, "保存済みの内容");
        session.CommitMemo(id);
        session.EditMemo(id, "編集中の内容（まだ保存していない）");

        SecretMemo reopened = MemoOf(Open(), id);

        Assert.True(reopened.HasDraft);
        Assert.Equal("編集中の内容（まだ保存していない）", reopened.DisplayText);
        Assert.Equal("保存済みの内容", reopened.SavedText);
    }

    /// <summary>
    /// 下書きを破棄すると、保存済みの本文に戻り、再起動しても下書きが戻らないことを確かめる（要件2.5）。
    /// </summary>
    [Fact]
    public void 下書きを破棄すると_再起動しても保存済みの本文だけになる()
    {
        ListSession session = Open();
        Guid id = AddTask(session);
        session.EditMemo(id, "保存済み");
        session.CommitMemo(id);
        session.EditMemo(id, "捨てる内容");

        session.DiscardMemoDraft(id);

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.False(reopened.HasDraft);
        Assert.Equal("保存済み", reopened.DisplayText);
    }

    /// <summary>
    /// 保存済みと同じ文に戻すと、下書きがなくなり、再起動しても下書きがないことを確かめる。
    /// </summary>
    [Fact]
    public void 保存済みと同じ文に戻すと_再起動しても下書きはない()
    {
        ListSession session = Open();
        Guid id = AddTask(session);
        session.EditMemo(id, "保存済み");
        session.CommitMemo(id);
        session.EditMemo(id, "別の文");
        session.EditMemo(id, "保存済み");

        Assert.False(MemoOf(Open(), id).HasDraft);
    }

    /// <summary>
    /// メモの操作が、タスクの状態、案件、並びを変えないことを確かめる（メモは、一覧の表示に影響しない）。
    /// </summary>
    [Fact]
    public void メモの操作は_タスクの状態と並びを変えない()
    {
        ListSession session = Open();
        session.AddTask("一件目");
        session.AddTask("二件目");
        Guid first = session.Board.OrderedItems[0].Id;
        Guid second = session.Board.OrderedItems[1].Id;
        session.AssignProject(first, "案件A");
        session.AdvanceNext(first);

        session.EditMemo(first, "メモ");
        session.CommitMemo(first);

        ListSession reopened = Open();
        Assert.Equal([first, second], reopened.Board.OrderedItems.Select(task => task.Id));
        Assert.Equal(TaskState.InProgress, reopened.Board.OrderedItems[0].State);
        Assert.Equal("案件A", reopened.Board.OrderedItems[0].Project);
    }

    /// <summary>
    /// 完了したタスクのメモも、タスクと一緒に保存され、再起動しても残ることを確かめる（要件2.5: 履歴からも開ける）。
    /// 一覧へ戻しても、メモは残る。
    /// </summary>
    [Fact]
    public void 完了したタスクのメモも残り_一覧へ戻しても残る()
    {
        ListSession session = Open();
        Guid id = AddTask(session);
        session.EditMemo(id, "完了後も残すメモ");
        session.CommitMemo(id);
        session.CompleteDirectly(id);

        Assert.Equal("完了後も残すメモ", MemoOf(Open(), id).SavedText);

        session.RestoreToList(id);

        Assert.Equal("完了後も残すメモ", MemoOf(Open(), id).SavedText);
    }

    /// <summary>
    /// 下書きの保存に失敗したとき、例外になり、保存済みの内容は変わらないことを確かめる。
    /// 解除後に、同じ操作を再試行して保存できる（要件10章: 再試行できる）。
    /// </summary>
    [Fact]
    public void 下書きの保存に失敗しても_保存済みは変わらず_再試行で保存できる()
    {
        ListSession session = Open();
        Guid id = AddTask(session);
        session.EditMemo(id, "保存済み");
        session.CommitMemo(id);
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        Assert.Throws<SaveFailedException>(() => session.EditMemo(id, "編集中の内容"));

        // 失敗したので、窓口の一覧は変わらない。保存先も、保存済みの内容のまま
        Assert.False(MemoOf(session, id).HasDraft);
        database.Execute("DROP TRIGGER fail_insert;");
        Assert.False(MemoOf(Open(), id).HasDraft);

        // 同じ操作を再試行すると、保存できる
        session.EditMemo(id, "編集中の内容");
        Assert.Equal("編集中の内容", MemoOf(Open(), id).DisplayText);
    }

    /// <summary>
    /// 「保存」の保存に失敗したとき、下書きが残り、再試行で保存できることを確かめる（要件10章）。
    /// 失敗しても、編集内容（下書き）を失わない。
    /// </summary>
    [Fact]
    public void 保存に失敗しても_下書きは残り_再試行で保存できる()
    {
        ListSession session = Open();
        Guid id = AddTask(session);
        session.EditMemo(id, "確定したい内容");
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        Assert.Throws<SaveFailedException>(() => session.CommitMemo(id));

        // 失敗しても、下書きは窓口にも保存先にも残る
        Assert.True(MemoOf(session, id).HasDraft);
        Assert.Equal("確定したい内容", MemoOf(session, id).DisplayText);
        database.Execute("DROP TRIGGER fail_insert;");
        Assert.Equal("確定したい内容", MemoOf(Open(), id).DisplayText);
        Assert.True(MemoOf(Open(), id).HasDraft);

        session.CommitMemo(id);

        SecretMemo reopened = MemoOf(Open(), id);
        Assert.Equal("確定したい内容", reopened.SavedText);
        Assert.False(reopened.HasDraft);
    }

    /// <summary>
    /// 下書きがないときの「保存」「下書きを破棄」は、何も変えず、保存もしないことを確かめる。
    /// 保存先を使えない状態でも、失敗しない（保存の操作が起きないため）。
    /// </summary>
    [Fact]
    public void 下書きがないときの保存と破棄は_保存せず何も変えない()
    {
        ListSession session = Open();
        Guid id = AddTask(session);
        // 保存を必ず失敗させる。保存の操作が起きなければ、例外にならない
        database.Execute("CREATE TRIGGER fail_insert BEFORE INSERT ON tasks BEGIN SELECT RAISE(ABORT, 'テスト用の保存失敗'); END;");

        session.CommitMemo(id);
        session.DiscardMemoDraft(id);

        Assert.False(MemoOf(session, id).HasDraft);
    }
}
