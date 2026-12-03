using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace Eiviz.Host;

internal static class ListReorder
{
    public static void Attach(ListBox list, Func<int, int, bool> move)
    {
        list.AllowDrop = true;
        list.CanDrag = true;
        var start = new Point();
        var from = -1;
        var dragging = false;
        // WINUI: the ListBoxItem marks the press as handled, so the press is observed with
        // handledEventsToo to stand in for WPF's PreviewMouseLeftButtonDown.
        list.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null)
            {
                from = -1;
                return;
            }
            start = e.GetCurrentPoint(list).Position;
            from = IndexAt(list, start);
            dragging = false;
        }), true);
        list.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (from < 0 || dragging)
                return;
            var point = e.GetCurrentPoint(list);
            if (!point.Properties.IsLeftButtonPressed)
                return;
            if (Math.Abs(point.Position.Y - start.Y) < 6)
                return;
            dragging = true;
            _ = list.StartDragAsync(point);
        }), true);
        // WINUI: DataPackage has no typeof(int) format; the source index travels as text.
        list.DragStarting += (_, e) =>
        {
            if (from < 0)
            {
                e.Cancel = true;
                dragging = false;
                return;
            }
            dragging = true;
            e.Data.SetText(from.ToString());
            e.Data.RequestedOperation = DataPackageOperation.Move;
        };
        list.DragOver += (_, e) =>
        {
            e.AcceptedOperation = DataPackageOperation.Move;
            e.Handled = true;
        };
        list.Drop += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                var dest = IndexAt(list, e.GetPosition(list));
                if (!int.TryParse(await e.DataView.GetTextAsync(), out var source) || source < 0)
                    return;
                if (dest < 0)
                    dest = list.Items.Count;
                move(source, dest);
            }
            finally
            {
                deferral.Complete();
            }
        };
        list.DropCompleted += (_, _) =>
        {
            dragging = false;
            from = -1;
        };
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match)
                return match;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }

    private static int IndexAt(ListBox list, Point pos)
    {
        // WINUI: InputHitTest has no WinUI equivalent; the container bounds below the point
        // give the same row index the WPF hit test resolved to a ListBoxItem.
        for (var i = 0; i < list.Items.Count; i++)
        {
            if (list.ContainerFromIndex(i) is not ListBoxItem container)
                continue;
            var origin = container.TransformToVisual(list).TransformPoint(new Point(0, 0));
            if (pos.Y >= origin.Y && pos.Y < origin.Y + container.ActualHeight)
                return i;
        }
        return -1;
    }
}
