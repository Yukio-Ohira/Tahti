using System.Windows.Media;
using Tahti.Core.Tasks;

namespace Tahti.App;

/// <summary>
/// 状態と次の操作を、画面の見た目（文字と塗りの色、ボタンの文言）に変える。
/// </summary>
/// <remarks>
/// <para>
/// ここにあるのは、見た目の決定だけである（mocks/claude/styles.css の A1 の色と、モックの次の操作の文言）。
/// 次の操作そのもの（どの状態から何ができるか）は <see cref="NextAction"/> が決め、ここでは文言に変えるだけにする。
/// </para>
/// </remarks>
public static class ListRowStyle
{
    /// <summary>
    /// 状態の印の文字の色（A1）。履歴の完了・中止は、一覧の3状態と混ざらない灰色系（モックの値）。
    /// </summary>
    public static SolidColorBrush ChipForeground(TaskState state) => ToBrush(state switch
    {
        TaskState.NotStarted => "#2E5577",
        TaskState.InProgress => "#2C6A48",
        TaskState.Completed => "#46463F",
        TaskState.Cancelled => "#6B4A3F",
        _ => "#6E5210",
    });

    /// <summary>
    /// 状態の印の塗りの色（A1、淡い塗り）。履歴の完了・中止は、一覧の3状態と混ざらない灰色系（モックの値）。
    /// </summary>
    public static SolidColorBrush ChipBackground(TaskState state) => ToBrush(state switch
    {
        TaskState.NotStarted => "#DCE8F4",
        TaskState.InProgress => "#D9EEE0",
        TaskState.Completed => "#E7E7E2",
        TaskState.Cancelled => "#EDE4DF",
        _ => "#F6E9C8",
    });

    /// <summary>
    /// 行の次の操作の文言（モック: 着手前は「着手」、着手中は「完了」、保留は「再開」）。
    /// 操作がない状態は null。
    /// </summary>
    public static string? NextLabel(TaskTransition? next) => next switch
    {
        TaskTransition.Start => "着手",
        TaskTransition.Complete => "完了",
        TaskTransition.Resume => "再開",
        _ => null,
    };

    /// <summary>
    /// #RRGGBB の色を、凍結した単色のブラシにする。凍結すると、描画の性能が上がる。
    /// </summary>
    /// <param name="hex">#RRGGBB の色。</param>
    /// <returns>単色のブラシ。</returns>
    private static SolidColorBrush ToBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
