namespace Tahti.Core.Tasks;

/// <summary>
/// タスクの秘密のメモ（要件2.5）。保存済みの本文と、保存していない編集（下書き）を持つ。
/// </summary>
/// <remarks>
/// <para>
/// 秘密のメモは、一覧、履歴の検索、AIへ渡す情報、画面に見せる内容に含めない（要件2.2、2.4、2.6、5章）。
/// この型は、メモの画面と保存だけが使う。一覧や履歴の値（<see cref="ListRow"/>、<see cref="HistoryRow"/>）には入れない。
/// </para>
/// <para>
/// 下書きは、保存済みの本文と違う編集があるときだけ存在する。保存済みと同じ文に戻すと、下書きは消す。
/// 「保存」と「下書きを破棄」の表示は、<see cref="HasDraft"/> で決める（要件2.5: 変更があるときだけ出す）。
/// </para>
/// <para>
/// メモがない（一度も書いていない）状態と、空のメモは、どちらも本文が空として扱う。
/// </para>
/// </remarks>
public sealed class SecretMemo
{
    /// <summary>
    /// 保存済みの本文。空文字なら、メモはまだ空。
    /// </summary>
    public string SavedText { get; private set; } = string.Empty;

    /// <summary>
    /// 下書きの本文。保存していない編集の内容。下書きがないときは null。
    /// </summary>
    public string? DraftText { get; private set; }

    /// <summary>
    /// 下書きがあるか（保存していない編集があるか）。「保存」「下書きを破棄」を出すかの判断に使う。
    /// </summary>
    public bool HasDraft => DraftText is not null;

    /// <summary>
    /// 画面に出す本文。下書きがあれば下書き、なければ保存済みの本文（要件2.5: 開くと下書きを優先して表示する）。
    /// </summary>
    public string DisplayText => DraftText ?? SavedText;

    /// <summary>
    /// 保存済みの本文を読み込む。保存の読み込みで使う。下書きは持たない。
    /// </summary>
    /// <param name="savedText">保存済みの本文。null は空として扱う。</param>
    /// <returns>読み込んだメモ。</returns>
    public static SecretMemo FromSaved(string? savedText)
    {
        return new SecretMemo { SavedText = savedText ?? string.Empty };
    }

    /// <summary>
    /// 保存した値（保存済みの本文と、下書き）から、メモを作り直す。保存の読み込みで使う。
    /// </summary>
    /// <remarks>
    /// <see cref="Edit"/> と違い、下書きを保存済みと同じ文でも、そのまま持つ。
    /// 保存したときに下書きがあった、という状態を、読み直しても再現するため。
    /// 下書きが保存済みと同じ文になるのは、通常の編集（<see cref="Edit"/>）だけで起こらないので、読み込みでだけ使う。
    /// </remarks>
    /// <param name="savedText">保存済みの本文。null は空として扱う。</param>
    /// <param name="draftText">保存していた下書き。下書きがなければ null。</param>
    /// <returns>読み込んだメモ。</returns>
    public static SecretMemo FromSnapshot(string? savedText, string? draftText)
    {
        return new SecretMemo
        {
            SavedText = savedText ?? string.Empty,
            DraftText = draftText,
        };
    }

    /// <summary>
    /// 下書きを、保存済みの本文とは別の内容で持つ。内容が保存済みと同じなら、下書きは消す。
    /// </summary>
    /// <param name="text">編集後の本文。</param>
    public void Edit(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        DraftText = text == SavedText ? null : text;
    }

    /// <summary>
    /// 下書きを保存済みの本文にする（「保存」）。下書きがなければ、何もしない。
    /// </summary>
    /// <remarks>
    /// 保存先への書き込みは、この型の外（窓口）が行う。ここでは、保存する値（<see cref="SavedText"/>）を、下書きの内容に合わせるだけにする。
    /// 書き込みに失敗したときは、この型の値を変えない（窓口が、下書きを残したまま例外を外へ伝える）。
    /// </remarks>
    public void Commit()
    {
        if (DraftText is null)
        {
            return;
        }

        SavedText = DraftText;
        DraftText = null;
    }

    /// <summary>
    /// 下書きを破棄する（「下書きを破棄」）。保存済みの本文は変えない。
    /// </summary>
    public void Discard()
    {
        DraftText = null;
    }
}
