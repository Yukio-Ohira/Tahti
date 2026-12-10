namespace Tahti.Core.Tasks;

/// <summary>
/// 履歴の画面が受け取るキー。画面の技術（WPF のキー）に依存しないよう、規則に必要な区別だけを持つ。
/// </summary>
public enum HistoryKey
{
    /// <summary>Esc キー。</summary>
    Escape,

    /// <summary>Esc 以外のキー。</summary>
    Other,
}

/// <summary>
/// 履歴の画面のキー操作の規則（要件2.4、10章）。
/// </summary>
/// <remarks>
/// <para>
/// 履歴から一覧へは、「一覧へ戻る」ボタンと Esc キーで戻る。
/// 日本語入力の変換中の Esc は、変換の取り消しに使われるため、一覧へ戻らない（要件10章）。
/// 変換中の Esc で戻ると、検索欄に入力している途中の文字を、意図せず失う。
/// </para>
/// <para>
/// この判定は、画面から切り離して、キーの組み合わせごとに確かめる（<see cref="InputKeyRule"/> と同じ作り）。
/// 画面は、判定の結果に従うだけにする。
/// </para>
/// </remarks>
public static class HistoryKeyRule
{
    /// <summary>
    /// Esc を受けたとき、一覧へ戻るべきかを決める。
    /// </summary>
    /// <param name="key">押されたキー。</param>
    /// <param name="imeProcessing">日本語入力（IME）が、そのキーを処理中か（変換中の取り消しなど）。</param>
    /// <returns>一覧へ戻るなら true。</returns>
    public static bool ShouldReturnToList(HistoryKey key, bool imeProcessing)
    {
        // 日本語入力が処理中のキーは、変換の取り消しなどに使われる。一覧へは戻らない
        if (imeProcessing)
        {
            return false;
        }

        return key == HistoryKey.Escape;
    }
}
