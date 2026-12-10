using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Drawing = System.Drawing;

namespace Tahti.App.Shell;

/// <summary>
/// タスクトレイのアイコンの絵を、星（Tahti は、フィンランド語の「星」に由来する）として描いて作る。
/// </summary>
/// <remarks>
/// 画像のファイルを持たず、必要な大きさで描く。拡大率の高い画面でも、にじまないようにするためである。
/// 色は、画面の配色（深い緑）に合わせる。
/// </remarks>
internal static class TrayIconImage
{
    private const int StarPoints = 5;

    // 星の中心から、外側の頂点までと、内側のくぼみまでの距離を、大きさに対する割合で表す
    private const float OuterRadiusRatio = 0.47f;
    private const float InnerRadiusRatio = 0.20f;

    private static readonly Drawing.Color Fill = Drawing.Color.FromArgb(0x2F, 0x8A, 0x7E);
    private static readonly Drawing.Color Outline = Drawing.Color.FromArgb(0xEA, 0xF4, 0xF2);

    /// <summary>
    /// 指定の大きさ（ピクセル）の、星のアイコンを作る。
    /// </summary>
    /// <param name="size">一辺のピクセル数。タスクトレイの小アイコンの大きさに合わせる。</param>
    /// <returns>星のアイコン。使い終わったら、呼び出し側で破棄する。</returns>
    public static Drawing.Icon Create(int size)
    {
        using var bitmap = new Drawing.Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Drawing.Graphics graphics = Drawing.Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Drawing.Color.Transparent);
            DrawStar(graphics, size);
        }

        // ビットマップから作ったアイコンのハンドルは、自分で破棄する必要がある。
        // 複製（Clone）は、自分のハンドルを持つので、元のハンドルは、複製したあとに破棄してよい
        nint handle = bitmap.GetHicon();
        try
        {
            using Drawing.Icon borrowed = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)borrowed.Clone();
        }
        finally
        {
            _ = DestroyIcon(handle);
        }
    }

    private static void DrawStar(Drawing.Graphics graphics, int size)
    {
        float center = size / 2f;
        float outer = size * OuterRadiusRatio;
        float inner = size * InnerRadiusRatio;

        // 頂点を、真上から時計回りに、外側と内側を交互に置く
        var points = new Drawing.PointF[StarPoints * 2];
        for (int i = 0; i < points.Length; i++)
        {
            double angle = -Math.PI / 2 + i * Math.PI / StarPoints;
            float radius = i % 2 == 0 ? outer : inner;
            points[i] = new Drawing.PointF(
                center + radius * (float)Math.Cos(angle),
                center + radius * (float)Math.Sin(angle));
        }

        using var fill = new Drawing.SolidBrush(Fill);
        using var outline = new Drawing.Pen(Outline, Math.Max(1f, size / 16f)) { LineJoin = LineJoin.Round };
        graphics.FillPolygon(fill, points);
        graphics.DrawPolygon(outline, points);
    }

    // 1回きりの単純な呼び出しなので、アンセーフの許可が要らない DllImport を使う（LibraryImport は AllowUnsafeBlocks が要る）
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint handle);
}
