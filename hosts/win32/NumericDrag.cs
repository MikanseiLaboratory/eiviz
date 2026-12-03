using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Eiviz.Host;

internal static class NumericDrag
{
    public static void Attach(FrameworkElement handle, TextBox box, float pixelsPerUnit, Action apply, Action? commit = null, string format = "0.#", Action? toggle = null)
    {
        Point? start = null;
        var origin = 0f;
        var dragged = false;
        // WINUI: UIElement.ProtectedCursor is protected, so the handle keeps its default cursor.
        handle.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (!float.TryParse(box.Text, out origin))
                return;
            start = e.GetCurrentPoint(handle).Position;
            dragged = false;
            handle.CapturePointer(e.Pointer);
            e.Handled = true;
        }), true);
        handle.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (start is not { } originPoint)
                return;
            var point = e.GetCurrentPoint(handle);
            if (!point.Properties.IsLeftButtonPressed)
                return;
            var dy = (float)(originPoint.Y - point.Position.Y);
            if (Math.Abs(dy) >= 3)
                dragged = true;
            if (!dragged)
                return;
            box.Text = (origin + dy / pixelsPerUnit).ToString(format);
            apply();
        }), true);
        handle.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) =>
        {
            if (start is null)
                return;
            start = null;
            handle.ReleasePointerCapture(e.Pointer);
            if (!dragged && toggle is not null)
                toggle();
            else
                (commit ?? apply)();
        }), true);
    }

    /// <summary>
    /// Drags a timecode cell up or down to add or remove frames. The value is read and
    /// written through the caller, so a cell can show a timecode and still be scrubbed.
    /// A click that does not move leaves the caret alone for typing.
    /// </summary>
    public static void AttachTimecode(
        TextBox box,
        float pixelsPerFrame,
        Func<string, double?> read,
        Action<double> apply,
        Action commit)
    {
        Point? start = null;
        var origin = 0.0;
        var dragging = false;
        // WINUI: the TextBox handles the press itself, so the tunnel-in equivalent is a
        // handledEventsToo handler on the same element.
        box.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (read(box.Text) is not { } value)
                return;
            origin = value;
            start = e.GetCurrentPoint(box).Position;
            dragging = false;
        }), true);
        box.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (start is not { } originPoint)
                return;
            var point = e.GetCurrentPoint(box);
            if (!point.Properties.IsLeftButtonPressed)
                return;
            var delta = point.Position.Y - originPoint.Y;
            if (!dragging && Math.Abs(delta) < 3)
                return;
            if (!dragging)
            {
                dragging = true;
                box.CapturePointer(e.Pointer);
            }
            apply(origin + -delta / pixelsPerFrame);
            e.Handled = true;
        }), true);
        box.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) =>
        {
            if (!dragging)
            {
                start = null;
                return;
            }
            dragging = false;
            start = null;
            box.ReleasePointerCapture(e.Pointer);
            commit();
        }), true);
    }
    public static void AttachBox(TextBox box, float pixelsPerUnit, Action apply, Action? commit = null, string format = "0.#")
    {
        Point? start = null;
        var origin = 0f;
        var dragging = false;
        box.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (!float.TryParse(box.Text, out origin))
                return;
            start = e.GetCurrentPoint(box).Position;
            dragging = false;
        }), true);
        box.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (start is not { } originPoint)
                return;
            var point = e.GetCurrentPoint(box);
            if (!point.Properties.IsLeftButtonPressed)
                return;
            var delta = point.Position.Y - originPoint.Y;
            if (!dragging && Math.Abs(delta) < 3)
                return;
            if (!dragging)
            {
                dragging = true;
                box.CapturePointer(e.Pointer);
            }
            box.Text = (origin + (float)(-delta) / pixelsPerUnit).ToString(format);
            apply();
            e.Handled = true;
        }), true);
        box.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) =>
        {
            if (!dragging)
            {
                start = null;
                return;
            }
            dragging = false;
            start = null;
            box.ReleasePointerCapture(e.Pointer);
            (commit ?? apply)();
        }), true);
    }
}
