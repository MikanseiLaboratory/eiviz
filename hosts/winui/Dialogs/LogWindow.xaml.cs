using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Eiviz.Host.I18n;

namespace Eiviz.Host.Dialogs;

public sealed partial class LogWindow : Window
{
    private const int MaxLines = 4000;
    private readonly DispatcherQueueTimer _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly LogTail _hostTail = new(HostLog.HostFilePath);
    private readonly LogTail _mixerTail = new(HostLog.MixerFilePath);
    private readonly List<(string Source, string Line)> _lines = [];
    private bool _hostLive;

    public LogWindow(Window? owner)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 920, 560);
        // WINUI: Window.Title is not a bindable XAML target, so the localized title is set once.
        Title = Loc.T("logs.title");
        PathText.Text = HostLog.DirectoryPath;
        _timer.Interval = TimeSpan.FromMilliseconds(200);
        _timer.IsRepeating = true;
        // WINUI: Window has no Loaded event; the root panel's Loaded is the equivalent point.
        Root.Loaded += (_, _) =>
        {
            Pump();
            HostLog.LineWritten += OnHostLine;
            _hostLive = true;
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            HostLog.LineWritten -= OnHostLine;
        };
        _timer.Tick += (_, _) =>
        {
            if (PauseBox.IsChecked == true)
                return;
            Pump();
        };
    }

    private void OnHostLine(string line)
    {
        if (!_hostLive)
            return;
        // WINUI: Dispatcher.BeginInvoke becomes DispatcherQueue.TryEnqueue.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (PauseBox.IsChecked == true)
            {
                if (!string.IsNullOrEmpty(line))
                    _lines.Add(("host", line));
                Trim();
                return;
            }
            Append("host", [line]);
        });
    }

    private void Pump()
    {
        if (!_hostLive)
            Append("host", _hostTail.ReadNew());
        Append("mixer", _mixerTail.ReadNew());
    }

    private void Append(string source, IReadOnlyList<string> incoming)
    {
        if (incoming.Count == 0)
            return;
        var show = source == "host" ? HostBox.IsChecked == true : MixerBox.IsChecked == true;
        var builder = show ? new StringBuilder() : null;
        foreach (var line in incoming)
        {
            if (string.IsNullOrEmpty(line))
                continue;
            _lines.Add((source, line));
            if (builder is not null)
                builder.Append(source).Append(' ').Append(line).Append('\n');
        }
        var overflow = _lines.Count > MaxLines;
        Trim();
        if (overflow)
        {
            Rebuild();
            return;
        }
        if (builder is null || builder.Length == 0)
            return;
        // WINUI: TextBox has no AppendText; appending to Text is the equivalent.
        LogText.Text += builder.ToString();
        ScrollIfNeeded();
    }

    private void Rebuild()
    {
        var host = HostBox.IsChecked == true;
        var mixer = MixerBox.IsChecked == true;
        var builder = new StringBuilder();
        foreach (var (source, line) in _lines)
        {
            if (source == "host" && !host)
                continue;
            if (source == "mixer" && !mixer)
                continue;
            builder.Append(source).Append(' ').Append(line).Append('\n');
        }
        LogText.Text = builder.ToString();
        ScrollIfNeeded();
    }

    private void ScrollIfNeeded()
    {
        if (AutoScrollBox.IsChecked != true)
            return;
        // WINUI: TextBox has no ScrollToEnd; scroll the ScrollViewer inside its template instead.
        if (FindScrollViewer(LogText) is { } viewer)
            viewer.ChangeView(null, viewer.ScrollableHeight, null, true);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
                return viewer;
            if (FindScrollViewer(child) is { } nested)
                return nested;
        }
        return null;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (Root.IsLoaded)
            Rebuild();
    }

    private void Trim()
    {
        if (_lines.Count > MaxLines)
            _lines.RemoveRange(0, _lines.Count - MaxLines);
    }

    private void Pause_Unchecked(object sender, RoutedEventArgs e)
    {
        if (!Root.IsLoaded)
            return;
        Pump();
        Rebuild();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _lines.Clear();
        // WINUI: TextBox has no Clear method.
        LogText.Text = "";
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(HostLog.DirectoryPath);
        Process.Start(new ProcessStartInfo
        {
            FileName = HostLog.DirectoryPath,
            UseShellExecute = true
        });
    }
}
