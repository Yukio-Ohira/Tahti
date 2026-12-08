namespace Tahti.Core.Tasks;

/// <summary>
/// 一覧の表示の切り替え（要件2.2）。
/// </summary>
public enum ListViewMode
{
    /// <summary>優先順。案件をまたいだ優先順の1列で並べ、各行に案件名を出す。</summary>
    Priority,

    /// <summary>案件ごと。案件名の見出しの下に、その案件のタスクを優先順で並べる。行には案件名を出さない。</summary>
    ByProject,
}
