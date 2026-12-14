using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Tahti.App;

/// <summary>並び替えの挿入位置を、行の上端または下端の線で示す。マウスの操作は妨げない。</summary>
internal sealed class RowDropAdorner : Adorner
{
    private readonly Pen pen;

    /// <summary>行と、その前後のどちらへ挿入するかを指定して、表示用の線を作る。</summary>
    public RowDropAdorner(UIElement row, bool before, Brush brush)
        : base(row)
    {
        Before = before;
        pen = new Pen(brush, 3);
        IsHitTestVisible = false;
    }

    /// <summary>行の前へ入れるときtrue。後ろへ入れるときfalse。</summary>
    public bool Before { get; }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        double y = Before ? 1.5 : Math.Max(1.5, AdornedElement.RenderSize.Height - 1.5);
        drawingContext.DrawLine(pen, new Point(4, y), new Point(Math.Max(4, AdornedElement.RenderSize.Width - 4), y));
    }
}
