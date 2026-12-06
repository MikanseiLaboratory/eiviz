using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Eiviz.Host;

/// <summary>
/// Resolves a themed brush from code. XAML uses <c>{ThemeResource}</c> directly; this is
/// only for the few places that build their visual tree in C# (meter strips, toasts,
/// dialog backgrounds) and therefore have no markup to put the expression in.
/// </summary>
internal static class ThemeLookup
{
    public static Brush? Brush(string key) => Resource(key) as Brush;

    public static object? Resource(string key)
    {
        var resources = Application.Current.Resources;
        var themeKey = ThemeService.ThemeKey;
        if (resources.ThemeDictionaries.TryGetValue(themeKey, out var dictionary)
            && dictionary is ResourceDictionary theme
            && theme.TryGetValue(key, out var themed))
        {
            return themed;
        }
        // The same fallback WinUI applies to {ThemeResource}: a theme without an entry of
        // its own takes the Default one.
        if (resources.ThemeDictionaries.TryGetValue("Default", out var fallback)
            && fallback is ResourceDictionary defaults
            && defaults.TryGetValue(key, out var defaulted))
        {
            return defaulted;
        }
        return resources.TryGetValue(key, out var value) ? value : null;
    }
}
