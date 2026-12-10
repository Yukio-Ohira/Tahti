namespace Tahti.Core.Placement;

/// <summary>
/// 小窓を開くときの位置と大きさを決める規則（要件2.1）。
/// </summary>
/// <remarks>
/// <para>
/// 前回の位置と大きさを使う。ただし、保存した位置と大きさが、いまのどれかのディスプレイの作業領域
/// （タスクバーを除いた領域）に収まらないときは、既定の位置と大きさに戻す。
/// ディスプレイの構成が変わっても、小窓が画面の外に出ないようにするためである（要件10章）。
/// </para>
/// <para>
/// 画面に依存しない値だけで判定するので、WPF なしでテストできる。ディスプレイの作業領域は、呼び出し側が渡す。
/// </para>
/// </remarks>
public static class WindowPlacementRule
{
    /// <summary>既定の幅。画面の端に置ける、幅の狭い縦長にする（モックで確定した値）。</summary>
    public const double DefaultWidth = 400;

    /// <summary>既定の高さ。作業領域より高いときは、作業領域の高さに縮める。</summary>
    public const double DefaultHeight = 720;

    /// <summary>縮められる最小の幅。</summary>
    public const double MinimumWidth = 300;

    /// <summary>縮められる最小の高さ。</summary>
    public const double MinimumHeight = 300;

    /// <summary>
    /// 作業領域からのはみ出しを、収まっているとみなす幅（論理単位）。
    /// </summary>
    /// <remarks>
    /// Windows 10 以降の窓は、見えない枠（左右と下に数ピクセル）を持つ。画面の端に寄せた窓は、
    /// この枠の分だけ、窓の四角形が作業領域からはみ出す。端に置いたままにする使い方で、
    /// 再起動のたびに既定へ戻らないよう、この程度のはみ出しは許す。
    /// </remarks>
    public const double EdgeTolerance = 16;

    /// <summary>
    /// 小窓を置いたとき、その四角形が収まるディスプレイの作業領域を返す。どれにも収まらなければ、主ディスプレイの作業領域を返す。
    /// </summary>
    /// <remarks>
    /// 最小の大きさ（<see cref="MinimumSizeFor"/>）を、小窓が実際に置かれるディスプレイに合わせて決めるために使う（レビュー R-002）。
    /// 拡大率の異なる複数のディスプレイでは、作業領域の論理単位の大きさが、ディスプレイごとに違うため。
    /// </remarks>
    /// <param name="bounds"><see cref="Resolve"/> が決めた、小窓の位置と大きさ。</param>
    /// <param name="primaryWorkArea">主ディスプレイの作業領域。</param>
    /// <param name="workAreas">いま接続しているすべてのディスプレイの作業領域。</param>
    /// <returns>小窓が置かれるディスプレイの作業領域。</returns>
    public static WindowBounds WorkAreaOf(WindowBounds bounds, WindowBounds primaryWorkArea, IReadOnlyList<WindowBounds> workAreas)
    {
        ArgumentNullException.ThrowIfNull(workAreas);
        foreach (WindowBounds area in workAreas)
        {
            if (Fits(bounds, area))
            {
                return area;
            }
        }

        return primaryWorkArea;
    }

    /// <summary>
    /// 小窓の最小の大きさを、作業領域に収まるように決める（レビュー R-002）。
    /// </summary>
    /// <remarks>
    /// 通常は <see cref="MinimumWidth"/> と <see cref="MinimumHeight"/> を使う。ただし、論理単位で見た作業領域が、
    /// これより小さいことがある（たとえば、高さ1080ピクセルの画面を、拡大率500%で使うと、高さは216になる）。
    /// そのとき最小の大きさを固定すると、小窓が作業領域からはみ出す。そのため、作業領域の大きさを上限にする。
    /// </remarks>
    /// <param name="workArea">小窓を置くディスプレイの作業領域。</param>
    /// <returns>最小の幅と高さ（<see cref="WindowBounds.Width"/> と <see cref="WindowBounds.Height"/>）。位置は 0 にしてある。</returns>
    public static WindowBounds MinimumSizeFor(WindowBounds workArea)
    {
        return new WindowBounds(0, 0, Math.Min(MinimumWidth, workArea.Width), Math.Min(MinimumHeight, workArea.Height));
    }

    /// <summary>
    /// 小窓を開く位置と大きさを決める。
    /// </summary>
    /// <param name="saved">前回保存した位置と大きさ。保存がない、または読めないときは null。</param>
    /// <param name="primaryWorkArea">主ディスプレイの作業領域。既定の位置の基準にする。</param>
    /// <param name="workAreas">いま接続しているすべてのディスプレイの作業領域（主ディスプレイを含む）。</param>
    /// <returns>小窓を開く位置と大きさ。</returns>
    /// <exception cref="ArgumentException">主ディスプレイの作業領域が不正なとき。</exception>
    public static WindowBounds Resolve(WindowBounds? saved, WindowBounds primaryWorkArea, IReadOnlyList<WindowBounds> workAreas)
    {
        ArgumentNullException.ThrowIfNull(workAreas);
        if (!primaryWorkArea.IsValid)
        {
            throw new ArgumentException("主ディスプレイの作業領域が不正です。", nameof(primaryWorkArea));
        }

        // 保存した値が使えて、どれかのディスプレイの作業領域に収まるときだけ、前回の値を使う。
        // 2つのディスプレイにまたがる位置は、どちらの作業領域にも収まらないので、既定に戻す。
        // 最小の大きさは、収まるかを確かめるディスプレイごとに決める（小さい作業領域では、最小の大きさも小さくなる。R-002）
        if (saved is { } bounds && bounds.IsValid && workAreas.Any(area => Fits(bounds, area) && IsAtLeastMinimum(bounds, area)))
        {
            return bounds;
        }

        return Default(primaryWorkArea);
    }

    /// <summary>
    /// 既定の位置と大きさ。主ディスプレイの作業領域の、右端の上に寄せる。
    /// </summary>
    /// <remarks>
    /// 作業領域が既定の大きさより小さいときは、作業領域に収まるまで縮める。
    /// </remarks>
    /// <param name="primaryWorkArea">主ディスプレイの作業領域。</param>
    /// <returns>既定の位置と大きさ。</returns>
    public static WindowBounds Default(WindowBounds primaryWorkArea)
    {
        double width = Math.Min(DefaultWidth, primaryWorkArea.Width);
        double height = Math.Min(DefaultHeight, primaryWorkArea.Height);
        return new WindowBounds(primaryWorkArea.Right - width, primaryWorkArea.Top, width, height);
    }

    /// <summary>
    /// 小窓の大きさが、そのディスプレイでの最小の大きさ（<see cref="MinimumSizeFor"/>）以上か。満たさない保存値は使わない。
    /// </summary>
    private static bool IsAtLeastMinimum(WindowBounds bounds, WindowBounds area)
    {
        WindowBounds minimum = MinimumSizeFor(area);
        return bounds.Width >= minimum.Width && bounds.Height >= minimum.Height;
    }

    /// <summary>
    /// 小窓の四角形が、作業領域に収まるか。見えない枠の分（<see cref="EdgeTolerance"/>）のはみ出しは許す。
    /// </summary>
    private static bool Fits(WindowBounds bounds, WindowBounds area)
    {
        return bounds.Left >= area.Left - EdgeTolerance
            && bounds.Top >= area.Top - EdgeTolerance
            && bounds.Right <= area.Right + EdgeTolerance
            && bounds.Bottom <= area.Bottom + EdgeTolerance;
    }
}
