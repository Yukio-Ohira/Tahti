using Tahti.Core.Tasks;

namespace Tahti.Core.Tests.Tasks;

/// <summary>
/// 入力欄のキー操作の規則（<see cref="InputKeyRule"/>）を、要件2.3、8章、10章に沿って確かめる。
/// Enter で登録し、Shift+Enter で改行し、日本語入力の変換中の Enter では登録しない。
/// </summary>
public sealed class InputKeyRuleTests
{
    /// <summary>
    /// 通常の Enter は、登録することを確かめる（要件2.3）。
    /// </summary>
    [Fact]
    public void Enterだけなら登録する()
    {
        Assert.Equal(InputKeyAction.Register, InputKeyRule.Decide(InputKey.Enter, shiftPressed: false, imeProcessing: false));
    }

    /// <summary>
    /// Shift+Enter は、登録せず、改行として入力欄に任せることを確かめる（要件2.3、8章）。
    /// </summary>
    [Fact]
    public void ShiftとEnterなら改行を入力欄に任せる()
    {
        Assert.Equal(InputKeyAction.InsertNewLine, InputKeyRule.Decide(InputKey.Enter, shiftPressed: true, imeProcessing: false));
    }

    /// <summary>
    /// 日本語入力の変換中の Enter は、変換の確定に使われるため、登録しないことを確かめる（要件10章）。
    /// Shift が押されているかどうかにかかわらず、登録も改行もしない。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 変換中のEnterは登録も改行もしない(bool shiftPressed)
    {
        Assert.Equal(InputKeyAction.None, InputKeyRule.Decide(InputKey.Enter, shiftPressed, imeProcessing: true));
    }

    /// <summary>
    /// Enter 以外のキーは、何もせず、入力欄の既定の動作に任せることを確かめる。
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Enter以外のキーは何もしない(bool shiftPressed, bool imeProcessing)
    {
        Assert.Equal(InputKeyAction.None, InputKeyRule.Decide(InputKey.Other, shiftPressed, imeProcessing));
    }
}
