namespace Tahti.Core.Tasks;

/// <summary>
/// 秘密のメモの画面に渡す表示の値（要件2.5、モック: memo.html）。
/// </summary>
/// <remarks>
/// <para>
/// 画面は、この値を描き、操作（編集、保存、破棄）を窓口（Tahti.Storage の ListSession）に渡すだけにする。
/// 何を出すか（注記、ボタンの可否）は、ここで決める。画面に規則を書かない（AGENTS.md）。
/// </para>
/// <para>
/// 秘密のメモの画面だけが使う。一覧や履歴の値には含めない（要件2.2、2.4）。
/// </para>
/// </remarks>
/// <param name="Id">タスクの識別子。操作するときに使う。</param>
/// <param name="TaskTitle">対象のタスクの本文（画面の見出しの下に出す）。</param>
/// <param name="StateName">対象のタスクの状態の名前（一覧と同じ字面）。</param>
/// <param name="ProjectName">対象のタスクの案件名。未分類は「未分類」。</param>
/// <param name="Text">画面に出す本文。下書きがあれば下書き、なければ保存済みの本文。</param>
/// <param name="SavedText">確定済みの本文（「保存」で確定した内容）。欄の文字が確定済みと違うかの判断に使う。</param>
/// <param name="HasDraft">下書きがあるか。「保存」「下書きを破棄」を出すかの判断に使う。</param>
/// <param name="Note">注記（下書きの有無などの状態を伝える文）。</param>
public sealed record MemoView(
    Guid Id,
    string TaskTitle,
    string StateName,
    string ProjectName,
    string Text,
    string SavedText,
    bool HasDraft,
    string Note)
{
    /// <summary>
    /// 注記の文（要件2.5、モックの文）。保存に失敗したときは、<see cref="Create"/> の引数で切り替える。
    /// </summary>
    public const string SavedNote = "保存済みの内容です。編集すると、下書きとして残ります。";

    /// <summary>
    /// 下書きがあるときの注記（「保存」で確定する）。
    /// </summary>
    public const string DraftNote = "下書きを表示しています。「保存」で確定します。";

    /// <summary>
    /// 保存に失敗したときの注記（編集内容は残っている）。
    /// </summary>
    public const string FailedNote = "保存できませんでした。編集内容は残っています。";

    /// <summary>
    /// 対象のタスクから、メモの画面の値を作る。
    /// </summary>
    /// <param name="task">対象のタスク。</param>
    /// <param name="saveFailed">直前の「保存」が失敗したか。失敗したときの注記に切り替える。</param>
    /// <returns>メモの画面の値。</returns>
    public static MemoView Create(TaskItem task, bool saveFailed = false)
    {
        ArgumentNullException.ThrowIfNull(task);

        // 注記は、保存に失敗した、下書きがある、下書きがない、の順で決める。失敗は、下書きがあるときにだけ起きるため
        string note = saveFailed
            ? FailedNote
            : task.Memo.HasDraft ? DraftNote : SavedNote;

        return new MemoView(
            Id: task.Id,
            TaskTitle: task.Title,
            StateName: StateNameOf(task.State),
            ProjectName: ListScreenModel.ProjectTitle(task.Project),
            Text: task.Memo.DisplayText,
            SavedText: task.Memo.SavedText,
            HasDraft: task.Memo.HasDraft,
            Note: note);
    }

    /// <summary>
    /// 「保存」と「下書きを破棄」を出すかを決める（要件2.5: 変更があるときだけ出す。レビュー R-003）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 欄の文字が、確定済みの本文と違うときだけ出す。「変更がある」とは、確定済みの本文からの違いのことで、
    /// 保存先に下書きがあるかどうかではない。
    /// </para>
    /// <para>
    /// 下書きを優先して表示した値（<see cref="Text"/>）とは比べない。比べると、既存の下書きを開いて、
    /// 1文字入力してから元の下書きへ戻したときに、保存も破棄もできる下書きがあるのに、ボタンが消える。
    /// 逆に、保存先の下書きの有無（<see cref="HasDraft"/>）で出すと、欄を確定済みの本文へ戻したときに、
    /// 保存する変更がないのにボタンが出る。欄が確定済みの本文と同じなら、保存先の下書きは、画面を離れるときに消える
    /// （確定済みと同じ文は、下書きを作らない。<see cref="SecretMemo.Edit"/>）。
    /// </para>
    /// </remarks>
    /// <param name="editingText">いま欄にある文字。</param>
    /// <returns>ボタンを出すなら true。</returns>
    public bool ShouldShowButtons(string editingText)
    {
        ArgumentNullException.ThrowIfNull(editingText);
        return editingText != SavedText;
    }

    /// <summary>
    /// 画面の再描画のとき、欄の文字を、出すべき文字に書き換えてよいかを決める（レビュー R-002 の再回帰）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 欄の文字が、この画面が最後に出した文字から変わっていれば、利用者が新しく入力した文字なので、書き換えない。
    /// 書き込みを後回しにしているとき、古い保存が終わったあとの再描画が、開き直したあとの新しい入力を消すのを防ぐ。
    /// </para>
    /// <para>
    /// 開いた直後（最後に出した文字がない）は、欄にまだ何も出していないので、利用者の入力とは見なさず、必ず合わせる。
    /// 欄が空なのは、利用者が消したのではなく、まだ出していないだけだからである。
    /// </para>
    /// </remarks>
    /// <param name="fieldText">いま欄にある文字。</param>
    /// <param name="lastShownText">この画面が、欄へ最後に出した文字。まだ出していないときは null。</param>
    /// <returns>書き換えてよいなら true。</returns>
    public static bool CanOverwriteField(string fieldText, string? lastShownText)
    {
        ArgumentNullException.ThrowIfNull(fieldText);

        // まだ何も出していない（開いた直後）なら、利用者の入力ではない
        if (lastShownText is null)
        {
            return true;
        }

        // 最後に出した文字のままなら、利用者は触っていない。違うなら、利用者が編集した
        return fieldText == lastShownText;
    }

    /// <summary>
    /// 状態の名前。一覧に出る状態は一覧の字面（着手前・着手中・保留）、履歴の状態は履歴の字面（完了・中止）。
    /// メモは、一覧からも履歴からも開けるため、どちらの状態にも名前を出す。
    /// </summary>
    /// <param name="state">タスクの状態。</param>
    /// <returns>状態の名前。</returns>
    private static string StateNameOf(TaskState state)
    {
        return state switch
        {
            TaskState.Completed => HistoryModel.StateName(state),
            TaskState.Cancelled => HistoryModel.StateName(state),
            _ => ListScreenModel.StateName(state),
        };
    }
}
