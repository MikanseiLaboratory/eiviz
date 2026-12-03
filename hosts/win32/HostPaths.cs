using System.IO;

namespace Eiviz.Host;

/// <summary>
/// Where the host keeps its per-user state. The default mirrors the WPF host exactly
/// (<c>%LOCALAPPDATA%\eiviz</c> for logs, prefs and the media folder,
/// <c>%APPDATA%\eiviz</c> for the learned flip ceiling), so an upgrade keeps the operator's
/// settings. <c>EIVIZ_DATA_DIR</c> redirects everything to one directory, which lets a
/// second copy (a dev build, or a smoke test on a machine already running eiviz) start
/// without touching the installed copy's state.
/// </summary>
internal static class HostPaths
{
    private const string OverrideVariable = "EIVIZ_DATA_DIR";

    public static string LocalData => Override() ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "eiviz");

    public static string RoamingData => Override() ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "eiviz");

    private static string? Override()
    {
        var value = Environment.GetEnvironmentVariable(OverrideVariable);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
