using Microsoft.UI.Xaml;

namespace Eiviz.Host;

/// <summary>
/// Every window this process opens, so a theme change can reach windows that are already
/// on screen. WinUI 3 has no <c>Application.Current.Windows</c>, so the host keeps the
/// list itself.
/// </summary>
internal static class WindowRegistry
{
    private static readonly List<WeakReference<Window>> Windows = [];

    public static void Add(Window window)
    {
        lock (Windows)
        {
            Windows.RemoveAll(entry => !entry.TryGetTarget(out _));
            Windows.Add(new WeakReference<Window>(window));
        }
    }

    public static void Remove(Window window)
    {
        lock (Windows)
        {
            Windows.RemoveAll(entry =>
                !entry.TryGetTarget(out var live) || ReferenceEquals(live, window));
        }
    }

    public static IReadOnlyList<Window> Snapshot()
    {
        lock (Windows)
        {
            var live = new List<Window>(Windows.Count);
            foreach (var entry in Windows)
            {
                if (entry.TryGetTarget(out var window))
                    live.Add(window);
            }
            Windows.RemoveAll(entry => !entry.TryGetTarget(out _));
            return live;
        }
    }
}
