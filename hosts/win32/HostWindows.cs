using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

/// <summary>
/// WinUI 3 has no <c>Owner</c>, <c>Topmost</c>, <c>ShowInTaskbar</c>, <c>ResizeMode</c> or
/// <c>WindowStartupLocation</c>; each maps onto <c>AppWindow</c> or one Win32 call. These
/// helpers keep that mapping in a single file instead of spreading P/Invoke through the
/// windows.
/// </summary>
internal static class HostWindows
{
    public static void Init(Window window)
    {
        WindowRegistry.Add(window);
        // Mica follows the desktop wallpaper on Windows 11; Windows 10 has no material to
        // apply, and SystemBackdrop throws there instead of doing nothing.
        try
        {
            var supported = Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported();
            if (supported)
            {
                window.SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
            }
        }
        catch (Exception ex)
        {
            HostLog.WriteException(ex);
        }
        window.Closed += (_, _) => WindowRegistry.Remove(window);
        // Setting RequestedTheme before the window's content is in the live tree does not
        // take: the default theme wins when the window is activated. Apply it once the root
        // has loaded instead, which is also how a runtime theme switch reaches open windows.
        if (window.Content is FrameworkElement root)
        {
            if (root.IsLoaded)
            {
                ThemeService.ApplyTo(window);
            }
            else
            {
                void OnLoaded(object sender, RoutedEventArgs args)
                {
                    root.Loaded -= OnLoaded;
                    ThemeService.ApplyTo(window);
                }
                root.Loaded += OnLoaded;
            }
        }
        else
        {
            // Content is assigned after Init in a few code-built dialogs.
            window.Activated += OnFirstActivated;
        }
    }

    private static void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (sender is not Window window)
            return;
        window.Activated -= OnFirstActivated;
        ThemeService.ApplyTo(window);
    }

    public static nint Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    public static void SetOwner(Window window, Window? owner)
    {
        if (owner is null)
            return;
        NativeMethods.SetWindowLongPtr(Handle(window), NativeMethods.GwlpHwndParent, Handle(owner));
    }

    public static void SetTopmost(Window window, bool topmost) => Presenter(window).IsAlwaysOnTop = topmost;

    public static void SetShowInTaskbar(Window window, bool show) => window.AppWindow.IsShownInSwitchers = show;

    /// <summary>
    /// The three WPF <c>ResizeMode</c> values, as <c>OverlappedPresenter</c> flags:
    /// NoResize keeps the window fixed, CanMinimize also removes maximize.
    /// </summary>
    public static void SetResizeMode(Window window, bool resizable, bool minimizable = true, bool maximizable = true)
    {
        var presenter = Presenter(window);
        presenter.IsResizable = resizable;
        presenter.IsMinimizable = minimizable;
        presenter.IsMaximizable = resizable && maximizable;
    }

    public static OverlappedPresenter Presenter(Window window) =>
        (OverlappedPresenter)window.AppWindow.Presenter;

    /// <summary>A dialog with no title bar and no border, for toasts.</summary>
    public static void MakeBorderless(Window window)
    {
        var presenter = Presenter(window);
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
    }

    /// <summary>
    /// WPF's <c>Width</c>/<c>Height</c> are device-independent pixels; <c>AppWindow</c>
    /// sizes the client area in physical pixels. The ported windows kept their WPF
    /// numbers, so the conversion has to happen here or every dialog shrinks on a scaled
    /// display.
    /// </summary>
    public static void SetClientSize(Window window, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;
        var dpi = NativeMethods.GetDpiForWindow(Handle(window));
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        window.AppWindow.ResizeClient(new SizeInt32(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale))));
    }

    /// <summary>
    /// The smallest client size a window may be dragged to. WinUI has no
    /// <c>OverlappedPresenter.MinWidth</c>; the limit is enforced from
    /// <c>WM_GETMINMAXINFO</c>, which needs a window subclass and is not wired yet, so
    /// callers that only want a floor should keep their default size instead.
    /// </summary>
    public static void SetMinSize(Window window, int width, int height) { _ = (window, width, height); }

    public static void CenterOnOwner(Window window, Window? owner)
    {
        var size = window.AppWindow.Size;
        var target = new RectInt32(0, 0, size.Width, size.Height);
        if (owner is not null)
        {
            if (NativeMethods.GetWindowRect(Handle(owner), out var ownerRect))
            {
                target.X = ownerRect.Left + ((ownerRect.Right - ownerRect.Left) - size.Width) / 2;
                target.Y = ownerRect.Top + ((ownerRect.Bottom - ownerRect.Top) - size.Height) / 2;
            }
        }
        else
        {
            var area = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary);
            var work = area.WorkArea;
            target.X = work.X + (work.Width - size.Width) / 2;
            target.Y = work.Y + (work.Height - size.Height) / 2;
        }
        window.AppWindow.Move(new PointInt32(Math.Max(0, target.X), Math.Max(0, target.Y)));
    }

    /// <summary>
    /// WPF's <c>SizeToContent</c> has no WinUI equivalent. Measure the root against the
    /// available work area, then size the client to what it actually needs.
    /// </summary>
    public static void SizeToContent(Window window, double maxWidth = 760, double maxHeight = 900)
    {
        if (window.Content is not FrameworkElement root)
            return;
        root.Measure(new Windows.Foundation.Size(maxWidth, maxHeight));
        var desired = root.DesiredSize;
        if (desired.Width <= 0 || desired.Height <= 0)
            return;
        var scale = root.XamlRoot?.RasterizationScale ?? 1.0;
        window.AppWindow.ResizeClient(new SizeInt32(
            (int)Math.Ceiling(Math.Min(desired.Width, maxWidth) * scale),
            (int)Math.Ceiling(Math.Min(desired.Height, maxHeight) * scale)));
    }

    public static void Show(Window window) => window.Activate();

    public static void Close(Window window) => window.Close();
}