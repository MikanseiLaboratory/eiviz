using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Preview;

/// <summary>
/// The DX12 path: a WinUI <c>SwapChainPanel</c> whose composition swapchain wgpu creates.
/// The panel is a XAML element, so it needs no positioning work — the layout system
/// already placed it. DPI is handled by telling the panel the composition scale, so the
/// swapchain's physical pixels map one-to-one onto the screen.
/// </summary>
internal sealed class CompositionVideoTarget : IVideoTarget
{
    private readonly SwapChainPanel _panel;
    private nint _handle;

    public CompositionVideoTarget(SwapChainPanel panel)
    {
        _panel = panel;
        _panel.PointerReleased += OnPointerReleased;
        _panel.DoubleTapped += OnDoubleTapped;
    }

    public nint Handle => _handle;

    public uint NativeKind => MixerNative.NativeDx12SwapChainPanel;

    public event Action<double, double>? PointerUp;
    public event Action? DoubleClick;

    /// <summary>
    /// wgpu's DX12 backend borrows the pointer as <c>ISwapChainPanelNative</c> without a
    /// QI (<c>from_raw_borrowed</c>), so the panel's <c>IInspectable*</c> is the wrong
    /// interface to hand it: the call would land on the wrong vtable slot. Query
    /// <c>ISwapChainPanelNative</c> explicitly and pass that pointer.
    /// </summary>
    public void PrepareHandle()
    {
        if (_handle != 0)
            return;
        var inspectable = WinRT.MarshalInspectable<SwapChainPanel>.FromManaged(_panel);
        try
        {
            var iid = SwapChainPanelNativeIid;
            var hr = System.Runtime.InteropServices.Marshal.QueryInterface(inspectable, in iid, out var panelNative);
            if (hr < 0)
                throw new InvalidOperationException(
                    $"SwapChainPanel does not expose ISwapChainPanelNative (HRESULT 0x{hr:X8})");
            _handle = panelNative;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.Release(inspectable);
        }
    }

    /// <summary>
    /// <c>Microsoft.UI.Xaml.Media.DXInterop.ISwapChainPanelNative</c>. This is the WinUI 3
    /// interface, not the UWP one (<c>F92F19D2-…</c>); wgpu declares it with this IID.
    /// </summary>
    private static readonly Guid SwapChainPanelNativeIid = new("63aad0b8-7c24-40ff-85a8-640d944cc325");

    /// <summary>
    /// The swapchain is created at the panel's physical pixel size, so the XAML compositor
    /// maps it one-to-one and no <c>CompositionScale</c> adjustment is needed (that
    /// property is read-only in WinUI 3 anyway; it is for panels that render at a fixed
    /// resolution).
    /// </summary>
    public void Arrange(uint width, uint height)
    {
        // The swapchain size is pushed to the mixer by VideoSurface; nothing to move here.
    }

    public void SetVisible(bool visible) => _panel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void OnPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_panel).Position;
        var width = Math.Max(1.0, _panel.ActualWidth);
        var height = Math.Max(1.0, _panel.ActualHeight);
        PointerUp?.Invoke(point.X / width, point.Y / height);
    }

    private void OnDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e) =>
        DoubleClick?.Invoke();

    public void Dispose()
    {
        _panel.PointerReleased -= OnPointerReleased;
        _panel.DoubleTapped -= OnDoubleTapped;
        // wgpu added its own reference when it created the surface; this releases the one
        // taken in PrepareHandle.
        if (_handle != 0)
        {
            System.Runtime.InteropServices.Marshal.Release(_handle);
            _handle = 0;
        }
    }
}
