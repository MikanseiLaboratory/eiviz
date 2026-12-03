using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Graphics;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

/// <summary>
/// The transient toast the WPF host showed with a borderless window. WinUI has no
/// <c>SizeToContent</c>, so the content is measured after activation and the client area
/// is sized to it.
/// </summary>
internal static class StatusToast
{
    private const double MaxTextWidth = 420;

    public static void Show(Window? owner, string message) =>
        ShowToast(owner, message, 1600, centered: true);

    public static void ShowTip(Window? owner, string message) =>
        ShowToast(owner, message, 2200, centered: false);

    private static void ShowToast(Window? owner, string message, int milliseconds, bool centered)
    {
        var toast = new Window();
        HostWindows.Init(toast);
        HostWindows.MakeBorderless(toast);
        HostWindows.SetShowInTaskbar(toast, false);
        HostWindows.SetTopmost(toast, true);

        var padding = centered ? new Thickness(20, 12, 20, 12) : new Thickness(14, 8, 14, 8);
        var text = new TextBlock
        {
            Text = message,
            Margin = padding,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = MaxTextWidth,
            Foreground = ThemeLookup.Brush("TextForeground")
        };
        var root = new Grid { Background = ThemeLookup.Brush("DialogBackground") };
        root.Children.Add(text);
        toast.Content = root;
        root.PointerPressed += (_, _) => toast.Close();

        toast.Activate();
        Place(toast, root, owner, centered);

        var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            toast.Close();
        };
        toast.Closed += (_, _) => timer.Stop();
        timer.Start();
    }

    private static void Place(Window toast, FrameworkElement root, Window? owner, bool centered)
    {
        root.Measure(new Size(MaxTextWidth, double.PositiveInfinity));
        var desired = root.DesiredSize;
        var scale = root.XamlRoot?.RasterizationScale ?? 1.0;
        var width = (int)Math.Ceiling(Math.Min(desired.Width, MaxTextWidth) * scale) + 2;
        var height = (int)Math.Ceiling(desired.Height * scale) + 2;
        toast.AppWindow.ResizeClient(new SizeInt32(Math.Max(width, 40), Math.Max(height, 24)));

        var size = toast.AppWindow.Size;
        var ownerVisible = owner is not null && owner.AppWindow.IsVisible;
        if (ownerVisible && NativeMethods.GetWindowRect(HostWindows.Handle(owner!), out var ownerRect))
        {
            var ownerWidth = ownerRect.Right - ownerRect.Left;
            var ownerHeight = ownerRect.Bottom - ownerRect.Top;
            var x = ownerRect.Left + Math.Max(8, (ownerWidth - size.Width) / 2);
            var y = centered
                ? ownerRect.Top + Math.Max(8, (ownerHeight - size.Height) / 2)
                : ownerRect.Top + ownerHeight - size.Height - 28;
            toast.AppWindow.Move(new PointInt32(x, y));
            return;
        }

        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
            toast.AppWindow.Id,
            Microsoft.UI.Windowing.DisplayAreaFallback.Primary);
        var work = area.WorkArea;
        var left = work.X + Math.Max(8, (work.Width - size.Width) / 2);
        var top = centered
            ? work.Y + Math.Max(8, (work.Height - size.Height) / 2)
            : work.Y + work.Height - size.Height - 48;
        toast.AppWindow.Move(new PointInt32(left, top));
    }
}
