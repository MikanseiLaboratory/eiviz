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
        var themeKey = ThemeService.IsDark ? "Dark" : "Light";
        if (resources.ThemeDictionaries.TryGetValue(themeKey, out var dictionary)
            && dictionary is ResourceDictionary theme
            && theme.TryGetValue(key, out var themed))
        {
            return themed;
        }
        return resources.TryGetValue(key, out var value) ? value : null;
    }
}
