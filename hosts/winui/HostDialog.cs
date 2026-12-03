using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Eiviz.Host;

internal static class HostDialog
{
    /// <summary>
    /// Gives a dialog the operator-facing background and foreground. Dialogs built in
    /// XAML already set these with <c>{ThemeResource}</c>; this covers the windows whose
    /// content is assembled in C#.
    /// </summary>
    public static void Apply(Window window)
    {
        ThemeService.ApplyTo(window);
        if (window.Content is Panel panel && Brush("DialogBackground") is { } background)
            panel.Background = background;
        if (window.Content is Control control)
        {
            if (Brush("DialogBackground") is { } controlBackground)
                control.Background = controlBackground;
            if (Brush("TextForeground") is { } foreground)
                control.Foreground = foreground;
        }
    }

    public static Brush Brush(string key) =>
        ThemeLookup.Brush(key) ?? new SolidColorBrush(Colors.Gray);
}
