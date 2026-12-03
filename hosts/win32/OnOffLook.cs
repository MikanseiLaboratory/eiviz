using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;

namespace Eiviz.Host;

/// <summary>
/// The on/off lamp look shared by the overlay, stream and scene-strip toggles. The WPF
/// host used <c>SetResourceReference</c> to keep the brushes live; WinUI has no such call,
/// so the current theme's brushes are applied directly.
/// </summary>
internal static class OnOffLook
{
    public static void Apply(Control control, bool on)
    {
        var suffix = on ? "On" : "Off";
        control.Background = ThemeLookup.Brush($"Toggle{suffix}Background");
        control.BorderBrush = ThemeLookup.Brush($"Toggle{suffix}Border");
        control.Foreground = ThemeLookup.Brush($"Toggle{suffix}Foreground");
        control.FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
    }
}
