using Microsoft.UI.Xaml;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Preview;

/// <summary>
/// The one place that decides how a preview is presented. Everything that is not
/// "which native handle does wgpu draw into" — attach/detach, retargeting, physical
/// sizing, DPI, the present budget, click normalisation, error reporting — lives in
/// <see cref="VideoSurface"/> and is shared by both backends.
/// </summary>
internal static class SurfacePolicy
{
    /// <summary>
    /// The surface kind for the backend the mixer actually negotiated. <c>Auto</c> can
    /// resolve to either backend, so this reads the mixer's answer instead of the
    /// preference: DX12 gives a composition panel, everything else keeps the child HWND
    /// path that already works for Vulkan.
    /// </summary>
    public static uint NativeKind() =>
        MixerNative.Backend() == 1
            ? MixerNative.NativeDx12SwapChainPanel
            : MixerNative.NativeWin32Hwnd;
}
