using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Tahti.Core.Tasks;

namespace Tahti.App;

public partial class MainWindow
{
    // 自分の小窓で始めたドラッグだけを受ける。本文やメモはドラッグのデータに入れない。
    private const string TaskDragFormat = "Tahti.TaskReorder";
    private PendingTaskDrag? pendingTaskDrag;
    private TaskDragData? activeTaskDrag;
    private RowDropAdorner? dropAdorner;
    private AdornerLayer? dropAdornerLayer;
    private long lastDragScroll;

    /// <summary>つまみの押下位置を覚える。押しただけでは並び替えず、通常の移動量のしきい値を待つ。</summary>
    private void OnDragHandleDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border { Tag: Guid id } handle || preparingToExit || activeTaskDrag is not null || operatingIds.Contains(id))
        {
            return;
        }

        pendingTaskDrag = new PendingTaskDrag(handle, id, e.GetPosition(this));
        handle.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>つまみを十分に動かしたときだけ、WPFのドラッグを開始する。</summary>
    private void OnDragHandleMove(object sender, MouseEventArgs e)
    {
        if (pendingTaskDrag is not { } pending || !ReferenceEquals(sender, pending.Handle))
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ReleasePendingTaskDrag();
            return;
        }

        Point current = e.GetPosition(this);
        if (Math.Abs(current.X - pending.Start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - pending.Start.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        ReleasePendingTaskDrag();
        if (preparingToExit || !ListPanel.IsVisible || operatingIds.Contains(pending.Id) || FindRow(pending.Id) is null)
        {
            return;
        }

        var data = new TaskDragData(pending.Id, view);
        activeTaskDrag = data;
        lastDragScroll = 0;
        try
        {
            // ここでは一覧を変えない。Esc、窓の外へのドロップ、別案件へのドロップでは保存もしない。
            DragDrop.DoDragDrop(pending.Handle, new DataObject(TaskDragFormat, data), DragDropEffects.Move);
        }
        finally
        {
            activeTaskDrag = null;
            ClearDropIndicator();
        }

        e.Handled = true;
    }

    private void OnDragHandleUp(object sender, MouseButtonEventArgs e)
    {
        ReleasePendingTaskDrag();
        e.Handled = true;
    }

    private void OnDragHandleLostCapture(object sender, MouseEventArgs e)
    {
        pendingTaskDrag = null;
    }

    private void ReleasePendingTaskDrag()
    {
        Border? handle = pendingTaskDrag?.Handle;
        pendingTaskDrag = null;
        handle?.ReleaseMouseCapture();
    }

    /// <summary>ドラッグ中に一覧が閉じたり、先行する操作で対象が一覧から消えたりしたら取り消す。</summary>
    private void OnTaskQueryContinueDrag(object sender, QueryContinueDragEventArgs e)
    {
        if (e.EscapePressed || activeTaskDrag is not { } drag || preparingToExit || !ListPanel.IsVisible
            || view != drag.View || FindRow(drag.Id) is null)
        {
            e.Action = DragAction.Cancel;
            e.Handled = true;
            ClearDropIndicator();
        }
    }

    /// <summary>移動できる相手の上半分なら前、下半分なら後ろに、挿入位置の線を出す。</summary>
    private void OnRowDragOver(object sender, DragEventArgs e)
    {
        // 外部テキストは入力欄の標準処理へ渡す。並び替え以外のイベントを処理済みにしない（R-001）。
        if (!IsOwnTaskDrag(e))
        {
            return;
        }

        RowDropTarget? target = GetRowDropTarget(sender, e);
        e.Effects = target is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
        if (target is null)
        {
            ClearDropIndicator();
            return;
        }

        ShowDropIndicator(target.Row, target.Before);
    }

    private void OnRowDragLeave(object sender, DragEventArgs e)
    {
        if (!IsOwnTaskDrag(e))
        {
            return;
        }

        ClearDropIndicator();
        e.Handled = true;
    }

    /// <summary>ドロップで確定した1回の移動を、既存の非同期の更新と同じ経路で保存する。</summary>
    private async void OnRowDrop(object sender, DragEventArgs e)
    {
        if (!IsOwnTaskDrag(e))
        {
            return;
        }

        RowDropTarget? target = GetRowDropTarget(sender, e);
        ClearDropIndicator();
        e.Effects = target is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
        if (target is not null)
        {
            // 更新の順番待ちの間に、対象の状態や案件が変わる場合も、窓口で改めて検証する。
            await RunOperationAsync(
                () => session.MoveRelativeAsync(target.Drag.Id, target.TargetId, target.Drag.View, target.Before),
                target.Drag.Id);
        }
    }

    /// <summary>画面は座標を前後に変換する。移動できるかどうかの規則はCore/Storageに任せる。</summary>
    private RowDropTarget? GetRowDropTarget(object sender, DragEventArgs e)
    {
        if (sender is not Border { Tag: Guid targetId } row || !IsOwnTaskDrag(e) || activeTaskDrag is not { } drag
            || preparingToExit || !ListPanel.IsVisible || view != drag.View
            || operatingIds.Contains(drag.Id) || operatingIds.Contains(targetId)
            || !session.CanMoveRelative(drag.Id, targetId, drag.View))
        {
            return null;
        }

        return new RowDropTarget(row, drag, targetId, e.GetPosition(row).Y < row.ActualHeight / 2);
    }

    private bool IsOwnTaskDrag(DragEventArgs e)
    {
        return activeTaskDrag is not null
            && e.Data.GetDataPresent(TaskDragFormat, autoConvert: false)
            && ReferenceEquals(e.Data.GetData(TaskDragFormat, autoConvert: false), activeTaskDrag);
    }

    /// <summary>一覧の余白では挿入位置を消す。上下の端に近づけると、画面外の行へ向けてスクロールする。</summary>
    private void OnListPreviewDragOver(object sender, DragEventArgs e)
    {
        // 行へ届く前のプレビューでも、外部のドラッグのEffectsを上書きしない。
        if (!IsOwnTaskDrag(e))
        {
            return;
        }

        if (dropAdorner is not null)
        {
            UIElement row = dropAdorner.AdornedElement;
            if (!new Rect(row.RenderSize).Contains(e.GetPosition(row)))
            {
                ClearDropIndicator();
            }
        }

        e.Effects = DragDropEffects.None;
        if (preparingToExit || !ListPanel.IsVisible)
        {
            return;
        }

        double y = e.GetPosition(TaskListScroller).Y;
        double edge = Math.Min(28, TaskListScroller.ActualHeight / 3);
        long now = Environment.TickCount64;
        if (y < 0 || y > TaskListScroller.ActualHeight || now - lastDragScroll < 70)
        {
            return;
        }

        double offset = y < edge ? -18 : y > TaskListScroller.ActualHeight - edge ? 18 : 0;
        if (offset != 0)
        {
            TaskListScroller.ScrollToVerticalOffset(TaskListScroller.VerticalOffset + offset);
            lastDragScroll = now;
        }
    }

    /// <summary>行が受け取らなかったタスクのドラッグは、余白や案件見出しへの移動として明示的に拒否する。</summary>
    private void OnListDragRejected(object sender, DragEventArgs e)
    {
        if (!IsOwnTaskDrag(e))
        {
            return;
        }

        ClearDropIndicator();
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void OnListDragLeave(object sender, DragEventArgs e)
    {
        ClearDropIndicator();
    }

    private void ShowDropIndicator(Border row, bool before)
    {
        if (dropAdorner is not null && ReferenceEquals(dropAdorner.AdornedElement, row) && dropAdorner.Before == before)
        {
            return;
        }

        ClearDropIndicator();
        dropAdornerLayer = AdornerLayer.GetAdornerLayer(row);
        if (dropAdornerLayer is not null)
        {
            dropAdorner = new RowDropAdorner(row, before, (Brush)FindResource("SoftFore"));
            dropAdornerLayer.Add(dropAdorner);
        }
    }

    private void ClearDropIndicator()
    {
        if (dropAdorner is not null)
        {
            dropAdornerLayer?.Remove(dropAdorner);
        }

        dropAdorner = null;
        dropAdornerLayer = null;
    }

    private sealed record PendingTaskDrag(Border Handle, Guid Id, Point Start);
    private sealed record TaskDragData(Guid Id, ListViewMode View);
    private sealed record RowDropTarget(Border Row, TaskDragData Drag, Guid TargetId, bool Before);
}
