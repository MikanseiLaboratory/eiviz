using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

internal static class BusTheme
{
    public static Color Preview(SessionSettings settings) => ToMedia(settings.PreviewColor ?? RgbColor.PreviewDefault);

    public static Color Program(SessionSettings settings) => ToMedia(settings.ProgramColor ?? RgbColor.ProgramDefault);

    public static Color Inactive(SessionSettings settings) => ToMedia(settings.InactiveColor ?? RgbColor.InactiveDefault);

    public static SolidColorBrush PreviewBrush(SessionSettings settings) => new(Preview(settings));

    public static SolidColorBrush ProgramBrush(SessionSettings settings) => new(Program(settings));

    public static SolidColorBrush InactiveBrush(SessionSettings settings) => new(Inactive(settings));

    public static SolidColorBrush ContrastText(Color background) =>
        0.2126 * background.R + 0.7152 * background.G + 0.0722 * background.B >= 140
            ? new SolidColorBrush(Color.FromArgb(255, 0x11, 0x11, 0x11))
            : new SolidColorBrush(Colors.White);

    public static void Apply(
        SessionSettings settings,
        Border frame,
        Border header,
        TextBlock title,
        bool preview)
    {
        var color = preview ? Preview(settings) : Program(settings);
        var brush = new SolidColorBrush(color);
        frame.BorderBrush = brush;
        header.Background = brush;
        title.Foreground = ContrastText(color);
    }

    public static Color ToMedia(RgbColor color) => Color.FromArgb(255, color.R, color.G, color.B);

    public static SolidColorBrush Brush(RgbColor color) => new(ToMedia(color));

    public static void PushMixer(SessionSettings settings)
    {
        var preview = settings.PreviewColor ?? RgbColor.PreviewDefault;
        var program = settings.ProgramColor ?? RgbColor.ProgramDefault;
        var inactive = settings.InactiveColor ?? RgbColor.InactiveDefault;
        MixerNative.ThrowIfFailed(
            MixerNative.SetBusColors(
                preview.R, preview.G, preview.B,
                program.R, program.G, program.B,
                inactive.R, inactive.G, inactive.B),
            "Set bus colors");
        MixerNative.ThrowIfFailed(
            MixerNative.SetMvLabel(
                0,
                settings.MultiviewLabelSize,
                settings.MultiviewLabelUnit == MvLabelUnit.Percent ? 1u : 0u,
                settings.MultiviewLabelAnchor == MvLabelAnchor.Top ? 1u : 0u),
            "Set Multiview label");
    }

    public static void PushMultiviewLabels(Session session)
    {
        PushMixer(session.Settings);
        foreach (var layout in session.Multiviews)
            layout.PushLabelStyle(session.Settings);
    }
}
