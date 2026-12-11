using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 秘密のメモの規則（<see cref="SecretMemo"/>）を確かめる。要件2.5。
/// 下書きがあるのは保存済みと違う編集のときだけ、「保存」と「下書きを破棄」は下書きがあるときだけ出す、を守る。
/// </summary>
public sealed class SecretMemoTests
{
    /// <summary>
    /// 保存済みのメモを開いたとき、下書きはなく、保存済みの本文を表示することを確かめる（要件2.5）。
    /// </summary>
    [Fact]
    public void 保存済みのメモを開くと_下書きはなく_保存済みの本文を表示する()
    {
        var memo = SecretMemo.FromSaved("Aさんの指摘は、仕様の誤解が原因。");

        Assert.False(memo.HasDraft);
        Assert.Equal("Aさんの指摘は、仕様の誤解が原因。", memo.DisplayText);
    }

    /// <summary>
    /// 保存済みと違う編集をすると、下書きがあり、下書きを優先して表示することを確かめる（要件2.5）。
    /// </summary>
    [Fact]
    public void 編集すると_下書きがあり_下書きを表示する()
    {
        var memo = SecretMemo.FromSaved("保存済み");

        memo.Edit("編集中の内容");

        Assert.True(memo.HasDraft);
        Assert.Equal("編集中の内容", memo.DisplayText);
        Assert.Equal("保存済み", memo.SavedText);
    }

    /// <summary>
    /// 保存済みと同じ文に戻すと、下書きは消えることを確かめる（要件2.5: 変更があるときだけ下書きがある）。
    /// 「保存」「下書きを破棄」を、変更がないのに出さないための規則。
    /// </summary>
    [Fact]
    public void 保存済みと同じ文に戻すと_下書きは消える()
    {
        var memo = SecretMemo.FromSaved("保存済み");
        memo.Edit("別の文");

        memo.Edit("保存済み");

        Assert.False(memo.HasDraft);
        Assert.Null(memo.DraftText);
    }

    /// <summary>
    /// 「保存」で、下書きが保存済みの本文になり、下書きが消えることを確かめる（要件2.5）。
    /// </summary>
    [Fact]
    public void 保存すると_下書きが保存済みの本文になり_下書きは消える()
    {
        var memo = SecretMemo.FromSaved("古い");
        memo.Edit("新しい");

        memo.Commit();

        Assert.Equal("新しい", memo.SavedText);
        Assert.False(memo.HasDraft);
        Assert.Equal("新しい", memo.DisplayText);
    }

    /// <summary>
    /// 下書きがないときに「保存」しても、何も変わらないことを確かめる。
    /// </summary>
    [Fact]
    public void 下書きがないときに保存しても_何も変わらない()
    {
        var memo = SecretMemo.FromSaved("保存済み");

        memo.Commit();

        Assert.Equal("保存済み", memo.SavedText);
        Assert.False(memo.HasDraft);
    }

    /// <summary>
    /// 「下書きを破棄」で、下書きが消え、保存済みの本文は変わらないことを確かめる（要件2.5）。
    /// </summary>
    [Fact]
    public void 下書きを破棄すると_保存済みの本文を表示する()
    {
        var memo = SecretMemo.FromSaved("保存済み");
        memo.Edit("捨てる内容");

        memo.Discard();

        Assert.False(memo.HasDraft);
        Assert.Equal("保存済み", memo.SavedText);
        Assert.Equal("保存済み", memo.DisplayText);
    }

    /// <summary>
    /// メモがない（保存済みが空）ところへ、内容を書いて保存すると、保存済みになることを確かめる。
    /// 空のメモと、メモがないことは、どちらも空として扱う。
    /// </summary>
    [Fact]
    public void 空のメモに書いて保存すると_保存済みになる()
    {
        var memo = SecretMemo.FromSaved(null);
        Assert.Equal(string.Empty, memo.SavedText);
        Assert.False(memo.HasDraft);

        memo.Edit("初めての内容");
        memo.Commit();

        Assert.Equal("初めての内容", memo.SavedText);
    }

    /// <summary>
    /// 空のメモに、空文字を入力しても、下書きは作られないことを確かめる。変更がないため。
    /// </summary>
    [Fact]
    public void 空のメモに空文字を入れても_下書きは作られない()
    {
        var memo = SecretMemo.FromSaved(null);

        memo.Edit(string.Empty);

        Assert.False(memo.HasDraft);
    }

    /// <summary>
    /// 保存した下書きが保存済みと同じ文でも、保存の読み込みでは下書きを持ったままにすることを確かめる。
    /// 保存したときの状態（下書きがある）を、読み直しても再現するため。通常の編集（Edit）では、この状態にならない。
    /// </summary>
    [Fact]
    public void 保存の読み込みでは_下書きが保存済みと同じ文でも_下書きを持つ()
    {
        SecretMemo memo = SecretMemo.FromSnapshot("同じ文", "同じ文");

        Assert.True(memo.HasDraft);
        Assert.Equal("同じ文", memo.DisplayText);
    }

    /// <summary>
    /// 保存の読み込みで、下書きがなければ、保存済みの本文だけを持つことを確かめる。
    /// </summary>
    [Fact]
    public void 保存の読み込みで下書きがなければ_下書きは持たない()
    {
        SecretMemo memo = SecretMemo.FromSnapshot("保存済み", null);

        Assert.False(memo.HasDraft);
        Assert.Equal("保存済み", memo.DisplayText);
    }

    /// <summary>
    /// 本文に null を渡すと、例外になることを確かめる。画面は、null を渡さない。
    /// </summary>
    [Fact]
    public void 編集の本文にnullを渡すと_例外になる()
    {
        var memo = SecretMemo.FromSaved("保存済み");

        Assert.Throws<ArgumentNullException>(() => memo.Edit(null!));
    }
}
