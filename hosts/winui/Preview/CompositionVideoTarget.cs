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
    /// The panel takes the panel object itself, not a window. The pointer is taken once
    /// and released by <see cref="Dispose"/>; wgpu keeps its own reference meanwhile.
    /// </summary>
    public void PrepareHandle()
    {
        if (_handle != 0)
            return;
        _handle = WinRT.MarshalInspectable<SwapChainPanel>.FromManaged(_panel);
    }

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
