using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

internal static class PlanGate
{
    public static bool EncodeSettingsOpen => RemoteOr(caps => caps.RtmpLinked != 0 && caps.RtmpMaxWidth != 0);

    public static bool DeckLinkOutput => RemoteOr(caps => caps.DecklinkLinked != 0 && caps.DecklinkOutputLimit != 0);

    public static bool ReplayRecord => RemoteOr(caps => caps.ReplayLinked != 0 && caps.ReplayAngleLimit != 0);

    /// <summary>
    /// Replay plan limits. Remote mode cannot read them yet, so it reports
    /// "unknown" instead of inventing a number.
    /// </summary>
    public static bool TryReplayLimits(out uint angles, out uint channels)
    {
        angles = 0;
        channels = 0;
        if (HostRole.IsRemote || !MixerNative.TryQueryCapabilities(out var caps))
            return false;
        angles = caps.ReplayAngleLimit;
        channels = caps.ReplayChannelLimit;
        return true;
    }

    /// <summary>
    /// Stream encoders the mixer can start: bit 1 OpenH264, 2 VideoToolbox,
    /// 4 MediaFoundation. Remote mode cannot read them yet, so it answers
    /// false and the caller keeps the single encoder it has always offered
    /// (plus the session's saved value, whatever that names).
    /// </summary>
    public static bool TryStreamEncoderMask(out uint mask)
    {
        mask = 0;
        if (HostRole.IsRemote || !MixerNative.TryQueryCapabilities(out var caps))
            return false;
        mask = caps.StreamEncoderMask;
        return true;
    }

    public static bool CanAddMixingUnit(int existing) =>
        RemoteOr(caps => caps.MixingUnitLimit == uint.MaxValue || (uint)existing < caps.MixingUnitLimit);

    public static bool AllowsEncodeSize(uint width, uint height)
    {
        if (width == 0 || height == 0)
            return true;
        return RemoteOr(caps =>
            caps.RtmpMaxWidth != 0
            && caps.RtmpMaxHeight != 0
            && width <= caps.RtmpMaxWidth
            && height <= caps.RtmpMaxHeight);
    }

    public static bool AllowsEncodeFps(uint fpsNum, uint fpsDen)
    {
        if (fpsNum == 0 || fpsDen == 0)
            return true;
        return RemoteOr(caps =>
            caps.RtmpMaxFpsNum != 0
            && caps.RtmpMaxFpsDen != 0
            && (ulong)fpsNum * caps.RtmpMaxFpsDen <= (ulong)caps.RtmpMaxFpsNum * fpsDen);
    }

    public static void Tip(Window? owner, string key) =>
        StatusToast.ShowTip(owner, Loc.T(key));

    public static Border HoverDisabled(FrameworkElement choice, string key, bool fade = false)
    {
        if (choice is Control control)
            control.IsEnabled = false;
        if (fade)
            choice.Opacity = 0.45;
        var border = new Border
        {
            Background = new SolidColorBrush(Colors.Transparent),
            Child = choice,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ToolTipService.SetToolTip(border, Loc.T(key));
        return border;
    }

    public static void BlockComboItem(ComboBoxItem item, string key)
    {
        ToolTipService.SetToolTip(item, Loc.T(key));
        item.IsEnabled = false;
    }

    private static bool RemoteOr(Func<MixerCapabilities, bool> allow)
    {
        if (HostRole.IsRemote)
            return true;
        return MixerNative.TryQueryCapabilities(out var caps) && allow(caps);
    }
}
