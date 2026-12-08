namespace Tahti.Core.Tasks;

/// <summary>
/// 入力欄が受け取るキー。画面の技術（WPF のキー）に依存しないよう、規則に必要な区別だけを持つ。
/// </summary>
public enum InputKey
{
    /// <summary>Enter キー。</summary>
    Enter,

    /// <summary>Enter 以外のキー。</summary>
    Other,
}

/// <summary>
/// 入力欄のキーを受けたときの動作。
/// </summary>
public enum InputKeyAction
{
    /// <summary>何もしない。入力欄の既定の動作に任せる。</summary>
    None,

    /// <summary>入力した本文を、タスクとして登録する。</summary>
    Register,

    /// <summary>改行を入れる。入力欄の既定の動作（改行）に任せる。</summary>
    InsertNewLine,
}

/// <summary>
/// 入力欄のキー操作の規則（要件2.3、8章、10章）。
/// </summary>
/// <remarks>
/// <para>
/// 入力は、既定が1行で、必要なときだけ複数行にできる。Enter で登録し、Shift+Enter で改行する。
/// 日本語入力の変換中の Enter は、変換の確定に使われるため、登録しない（要件10章）。
/// </para>
/// <para>
/// この判定は、画面から切り離して、キーの組み合わせごとに確かめる。画面は、判定の結果に従うだけにする。
/// </para>
/// </remarks>
public static class InputKeyRule
{
    /// <summary>
    /// キーの組み合わせから、入力欄の動作を決める。
    /// </summary>
    /// <param name="key">押されたキー。</param>
    /// <param name="shiftPressed">Shift が押されているか。</param>
    /// <param name="imeProcessing">日本語入力（IME）が、そのキーを処理中か（変換中、確定など）。</param>
    /// <returns>入力欄の動作。</returns>
    public static InputKeyAction Decide(InputKey key, bool shiftPressed, bool imeProcessing)
    {
        // 日本語入力が処理中のキーは、変換の確定などに使われる。登録も改行もしない
        if (imeProcessing)
        {
            return InputKeyAction.None;
        }

        if (key != InputKey.Enter)
        {
            return InputKeyAction.None;
        }

        return shiftPressed ? InputKeyAction.InsertNewLine : InputKeyAction.Register;
    }
}
