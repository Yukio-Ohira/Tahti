namespace Tahti.Core.Tasks;

/// <summary>
/// 一覧の1行に表示する値（要件2.2）。画面は、この値を表示するだけにする。
/// </summary>
/// <param name="Id">タスクの識別子。操作するときに使う。</param>
/// <param name="Title">本文。</param>
/// <param name="State">状態。</param>
/// <param name="StateName">状態の名前（A1 の字面: 着手前・着手中・保留）。</param>
/// <param name="NextAction">行に出す次の操作。出さない状態は null。</param>
/// <param name="DueText">期限の表示（日付だけ）。期限がなければ null。</param>
/// <param name="ProjectName">案件名。未分類は「未分類」。</param>
/// <param name="CanMoveUp">優先順の全体で、1つ上へ動かせるか。</param>
/// <param name="CanMoveDown">優先順の全体で、1つ下へ動かせるか。</param>
/// <param name="CanMoveUpInProject">同じ案件の中で、1つ上へ動かせるか。</param>
/// <param name="CanMoveDownInProject">同じ案件の中で、1つ下へ動かせるか。</param>
public sealed record ListRow(
    Guid Id,
    string Title,
    TaskState State,
    string StateName,
    TaskTransition? NextAction,
    string? DueText,
    string ProjectName,
    bool CanMoveUp,
    bool CanMoveDown,
    bool CanMoveUpInProject,
    bool CanMoveDownInProject);
