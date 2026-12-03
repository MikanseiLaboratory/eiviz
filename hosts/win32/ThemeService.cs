using Microsoft.UI.Xaml;
using Microsoft.Win32;

namespace Eiviz.Host;

/// <summary>
/// Applies the operator's light/dark choice. WinUI resolves <c>{ThemeResource}</c> from
/// the element's effective theme, so switching is one <c>RequestedTheme</c> assignment on
/// each window root — there is no dictionary swap to keep in sync (the WPF host replaced
/// merged dictionaries instead).
/// </summary>
internal static class ThemeService
{
    public static bool IsDark => Resolve(AppPrefs.Current.Theme) == AppThemeMode.Dark;

    public static void Apply(AppThemeMode mode)
    {
        var resolved = Resolve(mode);
        foreach (var window in WindowRegistry.Snapshot())
            ApplyTo(window, resolved);
    }

    public static void ApplyTo(Window window) => ApplyTo(window, Resolve(AppPrefs.Current.Theme));

    public static void ApplyTo(Window window, AppThemeMode resolved)
    {
        if (window.Content is not FrameworkElement root)
            return;
        // A closed window keeps its Content object but loses its XamlRoot; assigning
        // RequestedTheme then fails with a COM error, which used to abort the whole theme
        // change (and with it the renderer switch that follows it).
        if (root.XamlRoot is null)
            return;
        try
        {
            root.RequestedTheme = resolved == AppThemeMode.Light ? ElementTheme.Light : ElementTheme.Dark;
        }
        catch (Exception ex)
        {
            HostLog.WriteException(ex);
        }
    }

    public static AppThemeMode Resolve(AppThemeMode mode)
    {
        if (mode != AppThemeMode.System)
            return mode;
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                0);
            return value is int light && light != 0 ? AppThemeMode.Light : AppThemeMode.Dark;
        }
        catch
        {
            return AppThemeMode.Dark;
        }
    }
}
