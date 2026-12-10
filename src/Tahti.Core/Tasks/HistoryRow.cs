namespace Tahti.Core.Tasks;

/// <summary>
/// 履歴の1行に表示する値（要件2.4）。画面は、この値を表示するだけにする。
/// </summary>
/// <remarks>
/// 一覧の行（<see cref="ListRow"/>）と違い、期限、次の操作、並び替えの可否を持たない。
/// 履歴の行にできる操作は「一覧へ戻す」だけで、どの行にもできるため、可否の値は要らない。
/// 秘密のメモや下書きの有無を示す値は、持たない（要件2.2、2.6）。
/// </remarks>
/// <param name="Id">タスクの識別子。「一覧へ戻す」で使う。</param>
/// <param name="Title">本文。</param>
/// <param name="State">状態（完了または中止）。</param>
/// <param name="StateName">状態の名前（完了、中止）。</param>
/// <param name="DateText">完了日または中止日の表示。日時がないとき（保存の版 2 以前に中止したタスク）は null。</param>
/// <param name="ProjectName">案件名。未分類は「未分類」。</param>
public sealed record HistoryRow(
    Guid Id,
    string Title,
    TaskState State,
    string StateName,
    string? DateText,
    string ProjectName);
