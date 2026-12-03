using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Preview;

/// <summary>
/// A presentation surface owned by the host. The two implementations differ only in the
/// handle they expose, how they apply a size, and where pointer input comes from; every
/// other rule is <see cref="VideoSurface"/>'s.
/// </summary>
internal interface IVideoTarget : IDisposable
{
    /// <summary>The HWND, or the SwapChainPanel's <c>IInspectable*</c>.</summary>
    nint Handle { get; }

    /// <summary>1 for a Win32 window, 3 for a DX12 composition panel.</summary>
    uint NativeKind { get; }

    /// <summary>Normalised (0..1) pointer-up position inside the surface.</summary>
    event Action<double, double>? PointerUp;

    event Action? DoubleClick;

    /// <summary>Applies the physical pixel extent the mixer should present at.</summary>
    void Arrange(uint width, uint height);

    /// <summary>Hides the surface without detaching it (collapsed, minimised).</summary>
    void SetVisible(bool visible);
}
