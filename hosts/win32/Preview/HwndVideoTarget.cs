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

    private readonly FrameworkElement _element;
    private readonly Window _window;
    private nint _hwnd;
    private bool _visible = true;
    private bool _lastVisible;
    private int _lastX = -1;
    private int _lastY = -1;
    private int _lastWidth;
    private int _lastHeight;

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
        var visible = _visible && _element.Visibility == Visibility.Visible
            && _element.ActualWidth >= 2 && _element.ActualHeight >= 2;
        if (!visible)
        {
            if (!_lastVisible)
                return;
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SwHide);
            _lastVisible = false;
            return;
        }

        var scale = _element.XamlRoot?.RasterizationScale ?? 1.0;
        var origin = _element.TransformToVisual(root).TransformPoint(new Point(0, 0));
        var x = (int)Math.Round(origin.X * scale);
        var y = (int)Math.Round(origin.Y * scale);
        var width = Math.Max(2, (int)Math.Round(_element.ActualWidth * scale));
        var height = Math.Max(2, (int)Math.Round(_element.ActualHeight * scale));
        // LayoutUpdated runs on every layout pass. Re-issuing SetWindowPos for an
        // unchanged rect makes the child repaint and, with a live swapchain, shows up as
        // flicker; only move it when something actually moved.
        if (_lastVisible && x == _lastX && y == _lastY && width == _lastWidth && height == _lastHeight)
            return;
        NativeMethods.SetWindowPos(
            _hwnd,
            HwndTop,
            x,
            y,
            width,
            height,
            NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);
        _lastVisible = true;
        _lastX = x;
        _lastY = y;
        _lastWidth = width;
        _lastHeight = height;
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
        if (message == NativeMethods.WmSetCursor)
        {
            // The class cursor is an arrow; set it explicitly so the child never inherits
            // the parent's cursor (or the app-starting cursor) while the pointer is over a
            // live swapchain.
            NativeMethods.SetCursor(NativeMethods.LoadCursor(0, NativeMethods.IdcArrow));
            return 1;
        }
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
                    hCursor = NativeMethods.LoadCursor(0, NativeMethods.IdcArrow),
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