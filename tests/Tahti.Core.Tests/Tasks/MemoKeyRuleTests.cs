using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 秘密のメモの画面のキー操作の規則（<see cref="MemoKeyRule"/>）を確かめる。要件2.5、2.4、10章。
/// Esc で一覧へ戻る。ただし、日本語入力の変換中の Esc では戻らない。
/// </summary>
public sealed class MemoKeyRuleTests
{
    /// <summary>
    /// 変換中でない Esc で、一覧へ戻ることを確かめる。
    /// </summary>
    [Fact]
    public void 変換中でないEscで_一覧へ戻る()
    {
        Assert.True(MemoKeyRule.ShouldReturnToList(MemoKey.Escape, imeProcessing: false));
    }

    /// <summary>
    /// 日本語入力の変換中の Esc では、一覧へ戻らないことを確かめる（要件10章）。
    /// 変換の取り消しに使われるキーで、メモの入力途中の文字を失わないため。
    /// </summary>
    [Fact]
    public void 変換中のEscでは_一覧へ戻らない()
    {
        Assert.False(MemoKeyRule.ShouldReturnToList(MemoKey.Escape, imeProcessing: true));
    }

    /// <summary>
    /// Esc 以外のキーでは、変換中かどうかによらず、一覧へ戻らないことを確かめる。
    /// </summary>
    /// <param name="imeProcessing">日本語入力が処理中か。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Esc以外のキーでは_一覧へ戻らない(bool imeProcessing)
    {
        Assert.False(MemoKeyRule.ShouldReturnToList(MemoKey.Other, imeProcessing));
    }
}
