using System.IO;
using System.Windows;
using System.Windows.Media;
using Tahti.Core.Placement;
using Tahti.Storage;

namespace Tahti.App.Shell;

/// <summary>
/// 小窓の位置と大きさを、開くときに復元し、隠すときと終了するときに保存する（要件2.1）。
/// </summary>
/// <remarks>
/// 位置と大きさをどう決めるかの規則は <see cref="WindowPlacementRule"/>（Core）にある。
/// ここは、画面の値（ディスプレイの作業領域、小窓の位置）を集めて規則に渡し、結果を小窓に反映するだけにする。
/// </remarks>
internal sealed class WindowPlacementService
{
    private readonly Window window;
    private readonly WindowPlacementStore store;

    /// <summary>
    /// 小窓と保存先を指定して作る。
    /// </summary>
    /// <param name="window">位置を扱う小窓。</param>
    /// <param name="store">位置と大きさの保存先。</param>
    public WindowPlacementService(Window window, WindowPlacementStore store)
    {
        this.window = window;
        this.store = store;
    }

    /// <summary>
    /// 前回の位置と大きさで、小窓を配置する。収まらないときは、既定の位置と大きさにする。
    /// </summary>
    /// <remarks>
    /// 小窓のハンドルができたあと、表示される前（<see cref="Window.SourceInitialized"/>）に呼ぶ。
    /// 拡大率が、このときに確定するためである。
    /// </remarks>
    public void Restore()
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        (WindowBounds primary, IReadOnlyList<WindowBounds> all) = ScreenAreas.Get(dpi);
        WindowBounds bounds = WindowPlacementRule.Resolve(store.Load(), primary, all);

        // 縮められる最小の大きさは、規則の値に揃える（画面の定義に、同じ値を重ねて書かない）。
        // 小窓が置かれるディスプレイの作業領域より大きくしない。固定にすると、作業領域が小さいとき、
        // WPF が最小の大きさまで小窓を広げて、画面からはみ出す（レビュー R-002）
        WindowBounds workArea = WindowPlacementRule.WorkAreaOf(bounds, primary, all);
        WindowBounds minimum = WindowPlacementRule.MinimumSizeFor(workArea);
        window.MinWidth = minimum.Width;
        window.MinHeight = minimum.Height;

        window.WindowState = WindowState.Normal;
        window.Left = bounds.Left;
        window.Top = bounds.Top;
        window.Width = bounds.Width;
        window.Height = bounds.Height;
    }

    /// <summary>
    /// 小窓の位置と大きさを保存する。保存できなくても、例外にしない。
    /// </summary>
    /// <remarks>
    /// 位置は、失っても既定の位置に戻るだけである。保存に失敗したために、小窓を隠せない、終了できない、という状態にしない。
    /// 最大化や最小化の最中は、その前の通常の位置と大きさ（<see cref="Window.RestoreBounds"/>）を保存する。
    /// </remarks>
    public void Save()
    {
        Rect rect = window.RestoreBounds;
        if (rect.IsEmpty)
        {
            return;
        }

        var bounds = new WindowBounds(rect.Left, rect.Top, rect.Width, rect.Height);
        if (!bounds.IsValid)
        {
            return;
        }

        try
        {
            store.Save(bounds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 保存できなかった。次回は、既定の位置で開くだけなので、処理は続ける
        }
    }
}
