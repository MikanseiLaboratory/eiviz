using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Preview;

/// <summary>
/// The Vulkan path: a child HWND over the XAML layout, exactly like the WPF host used.
/// The window is a sibling of WinUI's XAML content host placed on top, so an element that
/// sits over the video would be covered — the layout keeps the video rectangle free of
/// XAML, which is also what the WPF host required.
/// </summary>
internal sealed class HwndVideoTarget : IVideoTarget
{
    private const string PreviewClassName = "EivizPreview";
    private const int HwndTop = 0;

    private static readonly object ClassLock = new();
    private static readonly Dictionary<nint, HwndVideoTarget> Targets = [];
    private static readonly WndProcDelegate Proc = WindowProc;
    private static nint _instance;
    private static nint _lastX = -1;
    private static nint _lastY = -1;

    private readonly FrameworkElement _element;
    private readonly Window _window;
    private nint _hwnd;
    private bool _visible = true;

    public HwndVideoTarget(FrameworkElement element, Window window)
    {
        _element = element;
        _window = window;
        EnsureClass();
        _hwnd = NativeMethods.CreateWindowEx(
            NativeMethods.WsExNoRedirectionBitmap,
            PreviewClassName,
            null,
            NativeMethods.WsChild | NativeMethods.WsVisible | NativeMethods.WsClipSiblings | NativeMethods.WsClipChildren,
            0, 0, 2, 2,
            HostWindows.Handle(window),
            0,
            _instance,
            0);
        if (_hwnd == 0)
            throw new InvalidOperationException($"Could not create preview HWND: {Marshal.GetLastWin32Error()}");
        lock (Targets)
            Targets[_hwnd] = this;
        _element.SizeChanged += (_, _) => UpdateBounds();
        _element.LayoutUpdated += (_, _) => UpdateBounds();
    }

    public nint Handle => _hwnd;

    public uint NativeKind => MixerNative.NativeWin32Hwnd;

    public event Action<double, double>? PointerUp;
    public event Action? DoubleClick;

    public void Arrange(uint width, uint height) => UpdateBounds();

    public void SetVisible(bool visible)
    {
        _visible = visible;
        UpdateBounds();
    }

    private void UpdateBounds()
    {
        if (_hwnd == 0)
            return;
        var root = _element.XamlRoot?.Content;
        if (root is null)
            return;
        if (!_visible || _element.Visibility != Visibility.Visible
            || _element.ActualWidth < 2 || _element.ActualHeight < 2)
        {
            NativeMethods.SetWindowPos(_hwnd, 0, 0, 0, 0, 0,
                NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate | NativeMethods.SwpNoOwnerZOrder | NativeMethods.SwpHideWindow);
            return;
        }

        var scale = _element.XamlRoot?.RasterizationScale ?? 1.0;
        var origin = _element.TransformToVisual(root).TransformPoint(new Point(0, 0));
        var x = (int)Math.Round(origin.X * scale);
        var y = (int)Math.Round(origin.Y * scale);
        var width = Math.Max(2, (int)Math.Round(_element.ActualWidth * scale));
        var height = Math.Max(2, (int)Math.Round(_element.ActualHeight * scale));
        NativeMethods.SetWindowPos(
            _hwnd,
            HwndTop,
            x,
            y,
            width,
            height,
            NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);
    }

    private void OnSizeMessage()
    {
        // The mixer reads GetClientRect for the HWND path; nothing to push here beyond
        // letting VideoSurface notice the new extent, which it does from layout.
    }

    public void Dispose()
    {
        if (_hwnd == 0)
            return;
        lock (Targets)
            Targets.Remove(_hwnd);
        NativeMethods.DestroyWindow(_hwnd);
        _hwnd = 0;
    }

    private delegate nint WndProcDelegate(nint hwnd, int message, nint wParam, nint lParam);

    private static nint WindowProc(nint hwnd, int message, nint wParam, nint lParam)
    {
        if (message == NativeMethods.WmEraseBkgnd)
            return 1;
        HwndVideoTarget? target = null;
        lock (Targets)
            Targets.TryGetValue(hwnd, out target);
        if (target is not null)
        {
            if (message == NativeMethods.WmLButtonUp)
            {
                var x = (short)(lParam.ToInt64() & 0xFFFF);
                var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                var width = Math.Max(1.0, target._element.ActualWidth);
                var height = Math.Max(1.0, target._element.ActualHeight);
                target.PointerUp?.Invoke(x / width, y / height);
            }
            else if (message == NativeMethods.WmLButtonDblClk)
            {
                target.DoubleClick?.Invoke();
            }
            else if (message == NativeMethods.WmSize)
            {
                target.OnSizeMessage();
            }
        }
        return NativeMethods.DefWindowProc(hwnd, message, wParam, lParam);
    }

    private static void EnsureClass()
    {
        lock (ClassLock)
        {
            if (_instance != 0)
                return;
            var instance = NativeMethods.GetModuleHandle(null);
            var className = Marshal.StringToHGlobalUni(PreviewClassName);
            try
            {
                var wndClass = new NativeMethods.WndClassEx
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.WndClassEx>(),
                    style = NativeMethods.CsOwndc | NativeMethods.CsDblClks,
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                    hInstance = instance,
                    hbrBackground = NativeMethods.GetStockObject(NativeMethods.BlackBrush),
                    lpszClassName = className
                };
                if (NativeMethods.RegisterClassEx(in wndClass) == 0)
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != NativeMethods.ErrorClassAlreadyExists)
                        throw new InvalidOperationException($"Could not register preview HWND class: {error}");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(className);
            }
            _instance = instance;
        }
    }
}
