namespace Tahti.Core.Tasks;

/// <summary>
/// 秘密のメモの画面が受け取るキー。画面の技術（WPF のキー）に依存しないよう、規則に必要な区別だけを持つ。
/// </summary>
public enum MemoKey
{
    /// <summary>Esc キー。</summary>
    Escape,

    /// <summary>Esc 以外のキー。</summary>
    Other,
}

/// <summary>
/// 秘密のメモの画面のキー操作の規則（要件2.5、2.4、10章）。
/// </summary>
/// <remarks>
/// <para>
/// メモの画面から一覧へは、「← 一覧へ戻る」ボタンと Esc キーで戻る（要件2.4、2.5）。
/// 日本語入力の変換中の Esc は、変換の取り消しに使われるため、一覧へ戻らない（要件10章）。
/// 変換中の Esc で戻ると、メモの入力途中の文字を、意図せず失う。
/// </para>
/// <para>
/// 履歴の画面（<see cref="HistoryKeyRule"/>）と同じ規則を、メモの画面にも当てる。
/// </para>
/// </remarks>
public static class MemoKeyRule
{
    /// <summary>
    /// Esc を受けたとき、一覧へ戻るべきかを決める。
    /// </summary>
    /// <param name="key">押されたキー。</param>
    /// <param name="imeProcessing">日本語入力（IME）が、そのキーを処理中か（変換中の取り消しなど）。</param>
    /// <returns>一覧へ戻るなら true。</returns>
    public static bool ShouldReturnToList(MemoKey key, bool imeProcessing)
    {
        // 日本語入力が処理中のキーは、変換の取り消しなどに使われる。一覧へは戻らない
        if (imeProcessing)
        {
            return false;
        }

        return key == MemoKey.Escape;
    }
}
