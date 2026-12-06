using Microsoft.UI.Xaml;
using Microsoft.Win32;
using System.Runtime.InteropServices;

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

    /// <summary>
    /// Whether Windows is running a contrast theme. WinUI ignores <c>RequestedTheme</c>
    /// while one is active, so this is a third theme rather than a variant of light or
    /// dark: without a HighContrast dictionary the window cannot load at all.
    /// </summary>
    public static bool IsHighContrast
    {
        get
        {
            var info = new HighContrastInfo { cbSize = Marshal.SizeOf<HighContrastInfo>() };
            return SystemParametersInfo(SpiGetHighContrast, (uint)info.cbSize, ref info, 0)
                && (info.dwFlags & HcfHighContrastOn) != 0;
        }
    }

    /// <summary>The ThemeDictionaries key WinUI resolves for the current theme.</summary>
    public static string ThemeKey => IsHighContrast ? "HighContrast" : IsDark ? "Dark" : "Light";

    /// <summary>
    /// What a XAML load failure needs to be diagnosable: the theme the resources were
    /// resolved against, the theme dictionaries this build carries, and whether the key
    /// a window needs first actually resolves. The dictionaries live inside the merged
    /// Theme.xaml, not on <c>Application.Resources</c>, so they are read from there.
    /// </summary>
    public static string Describe()
    {
        var keys = Application.Current.Resources.MergedDictionaries
            .SelectMany(dictionary => dictionary.ThemeDictionaries.Keys)
            .Select(key => Convert.ToString(key) ?? "?")
            .Distinct()
            .ToArray();
        // WindowBackground is the first brush a window asks for, and every theme dictionary
        // defines it, so it doubles as the canary for "this window can resolve its theme".
        var canary = MergedThemeDictionary("WindowBackground") is null ? "missing" : "ok";
        return $"theme={(IsDark ? "dark" : "light")}"
            + $" highcontrast={(IsHighContrast ? "on" : "off")}"
            + $" dictionaries={(keys.Length == 0 ? "none" : string.Join(",", keys))}"
            + $" WindowBackground={canary}";
    }

    /// <summary>The merged dictionary WinUI resolves the current theme against.</summary>
    internal static ResourceDictionary? MergedThemeDictionary(string key)
    {
        foreach (var dictionary in Application.Current.Resources.MergedDictionaries)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(ThemeKey, out var themed)
                && themed is ResourceDictionary theme
                && theme.TryGetValue(key, out _))
            {
                return theme;
            }
        }
        return null;
    }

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

    /// <summary>HIGHCONTRAST from WinUser.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrastInfo
    {
        public int cbSize;
        public uint dwFlags;
        public nint lpszDefaultScheme;
    }

    private const uint SpiGetHighContrast = 0x0042;
    private const uint HcfHighContrastOn = 0x0001;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(
        uint action,
        uint param,
        ref HighContrastInfo data,
        uint winIni);
}
