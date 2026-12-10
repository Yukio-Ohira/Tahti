using System.Windows;
using Tahti.Core.Placement;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Tahti.App.Shell;

/// <summary>
/// いま接続しているディスプレイの作業領域（タスクバーを除いた領域）を、WPF の論理単位（DIP）で取得する。
/// </summary>
/// <remarks>
/// <para>
/// ディスプレイの情報は、WinForms の <see cref="Forms.Screen"/> から得る（WPF には、ディスプレイごとの作業領域がない）。
/// 値はピクセルなので、小窓の位置（<see cref="Window.Left"/> など）と同じ DIP に換算する。
/// 換算は、小窓の拡大率（<see cref="DpiScale"/>）で行う。このアプリは、全ディスプレイで1つの拡大率（システムの拡大率）で動くため、
/// 位置の保存と読み込みで、同じ換算を使えば、拡大率の異なるディスプレイの間でも、位置がずれない（要件10章）。
/// </para>
/// <para>
/// 判定の規則は <see cref="WindowPlacementRule"/>（Core）にある。ここは、画面から値を集めるだけにする。
/// </para>
/// </remarks>
internal static class ScreenAreas
{
    /// <summary>
    /// 主ディスプレイと、すべてのディスプレイの作業領域を返す。
    /// </summary>
    /// <param name="dpi">小窓の拡大率。ピクセルを DIP に換算するために使う。</param>
    /// <returns>主ディスプレイの作業領域と、主ディスプレイを含む全ディスプレイの作業領域。</returns>
    public static (WindowBounds Primary, IReadOnlyList<WindowBounds> All) Get(DpiScale dpi)
    {
        Forms.Screen[] screens = Forms.Screen.AllScreens;
        List<WindowBounds> all = screens.Select(screen => ToDips(screen.WorkingArea, dpi)).ToList();

        // 主ディスプレイが取れないときは、先頭のディスプレイを主として扱う
        Forms.Screen primary = screens.FirstOrDefault(screen => screen.Primary) ?? screens[0];
        return (ToDips(primary.WorkingArea, dpi), all);
    }

    private static WindowBounds ToDips(Drawing.Rectangle pixels, DpiScale dpi)
    {
        return new WindowBounds(
            pixels.Left / dpi.DpiScaleX,
            pixels.Top / dpi.DpiScaleY,
            pixels.Width / dpi.DpiScaleX,
            pixels.Height / dpi.DpiScaleY);
    }
}
