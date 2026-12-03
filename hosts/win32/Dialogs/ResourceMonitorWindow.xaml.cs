using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using System.Collections.ObjectModel;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Dialogs;

public partial class ResourceMonitorWindow : Window
{
    private readonly DispatcherQueueTimer _timer;
    // Kept for the life of the window: replacing ItemsSource every tick rebuilt the table.
    private readonly ObservableCollection<Row> _rows = [];
    private string _stage = "start";

    public ResourceMonitorWindow(Window? owner = null)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 820, 480);
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(400);
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => Refresh();
        // WINUI: Window has no Loaded event; the root element's Loaded is the same moment.
        Root.Loaded += (_, _) =>
        {
            Refresh();
            UsageList.ItemsSource = _rows;
        _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private void Refresh()
    {
        // This window is a diagnostic: whatever it trips over is logged with the section it
        // was reading, and the previous table stays on screen. Before this, an exception here
        // escaped to the dispatcher's crash handler and the window never opened at all.
        try
        {
            RefreshCore();
        }
        catch (Exception ex)
        {
            HostLog.Write("WARN", $"resource monitor failed during '{_stage}': {ex}");
            SummaryText.Text = $"{Loc.T("resources.unmeasured")}: {ex.Message}";
        }
    }

    private void RefreshCore()
    {
        var app = (App)Application.Current;
        var session = app.Session ?? throw new InvalidOperationException("no session is open");
        var usages = new Dictionary<ulong, SourceUsage>();
        var buffer = new SourceUsage[128];
        unsafe
        {
            fixed (SourceUsage* ptr = buffer)
            {
                var n = MixerNative.CopySourceUsage(ptr, (uint)buffer.Length);
                for (var i = 0; i < n && i < buffer.Length; i++)
                    usages[buffer[i].SourceId] = buffer[i];
            }
        }

        MixerStats stats = default;
        MixerRuntimeStats runtime = default;
        var inputs = new Dictionary<ulong, InputRuntimeStats>();
        var outputs = new List<OutputRuntimeStats>();
        unsafe
        {
            MixerNative.CopyStats(&stats);
            MixerNative.CopyRuntimeStats(&runtime);
            var inputBuf = new InputRuntimeStats[128];
            fixed (InputRuntimeStats* ptr = inputBuf)
            {
                var n = MixerNative.CopyInputStats(ptr, (uint)inputBuf.Length);
                for (var i = 0; i < n && i < inputBuf.Length; i++)
                    inputs[inputBuf[i].SourceId] = inputBuf[i];
            }
            var outputBuf = new OutputRuntimeStats[64];
            fixed (OutputRuntimeStats* ptr = outputBuf)
            {
                var n = MixerNative.CopyOutputStats(ptr, (uint)outputBuf.Length);
                for (var i = 0; i < n && i < outputBuf.Length; i++)
                    outputs.Add(outputBuf[i]);
            }
        }
        ulong trackedVram = stats.VramBytes;
        if (trackedVram == 0)
        {
            foreach (var usage in usages.Values)
                trackedVram += usage.VramBytes;
        }
        var process = System.Diagnostics.Process.GetCurrentProcess();
        process.Refresh();
        var processRam = (ulong)Math.Max(0, process.WorkingSet64);
        var gpuLoad = GpuUtilization.Last() ?? GpuUtilization.Percent();
        var gpuText = gpuLoad is { } gpu ? $"{gpu:0}%" : Loc.T("resources.unmeasured");
        var ramText = FormatBytes(processRam);
        var vramText = trackedVram == 0 ? Loc.T("resources.unmeasured") : FormatBytes(trackedVram);

        _stage = "inputs";
        var rows = new List<Row>();
        foreach (var input in session.Inputs)
        {
            usages.TryGetValue(input.Id, out var usage);
            inputs.TryGetValue(input.Id, out var live);
            var ram = usage.RamBytes;
            var vram = usage.VramBytes;
            var cpu = input.Kind is InputKind.OMT or InputKind.NDI or InputKind.UVC or InputKind.Desktop or InputKind.Video ? "live" : "—";
            rows.Add(new Row(
                input.ListLabel,
                input.Kind.ToString(),
                usage.Width == 0 ? "—" : $"{usage.Width}x{usage.Height}",
                FormatUptime(live.UptimeMs),
                live.QueueDropped == 0 ? "—" : live.QueueDropped.ToString(),
                cpu,
                "—",
                FormatBytes(ram),
                FormatBytes(vram)));
        }
        _stage = "scenes";
        foreach (var scene in session.Scenes)
        {
            usages.TryGetValue(scene.GpuId, out var usage);
            rows.Add(new Row(
                scene.Name,
                "Scene",
                usage.Width == 0 ? "—" : $"{usage.Width}x{usage.Height}",
                "—",
                "—",
                "—",
                usage.GpuPct > 0 ? $"{usage.GpuPct:0}%" : "—",
                "—",
                FormatBytes(usage.VramBytes)));
        }
        _stage = "outputs";
        foreach (var output in session.Outputs)
        {
            var live = outputs.FirstOrDefault(item => item.OutputId == output.Id);
            var kind = output.Transport.ToString();
            rows.Add(new Row(
                output.Name,
                kind,
                output.Width == 0 ? "—" : $"{output.Width}x{output.Height}",
                live.OutputId == 0 ? "—" : FormatUptime(live.UptimeMs),
                live.Connections == 0 ? "—" : live.Connections.ToString(),
                output.Enabled ? "on" : "off",
                "—",
                "—",
                "—"));
        }
        _stage = "summary";
        SyncRows(rows);
        var extra = stats.ComposeVramBytes > 0 || stats.DelayVramBytes > 0
            ? $"    Compose {FormatBytes(stats.ComposeVramBytes)}    Delay {FormatBytes(stats.DelayVramBytes)}"
            : "";
        var stream = runtime.StreamTargetFpsMilli > 0 || runtime.StreamFpsMilli > 0 || runtime.StreamDropped > 0
            ? $"    Stream {runtime.StreamFpsMilli / 1000.0:0.0}/{runtime.StreamTargetFpsMilli / 1000.0:0.0} fps    lag {runtime.StreamLagMs} ms    drop {runtime.StreamDropped}"
            : "";
        SummaryText.Text =
            $"Uptime {FormatUptime(runtime.UptimeMs)}    Skipped {runtime.RenderSkipped}    Lost {runtime.InputQueueDropped}    " +
            $"OMT {runtime.OutputOmt} (sub {runtime.OutputOmtSubscribed})    NDI {runtime.OutputNdi} (conn {runtime.OutputNdiConnections})    " +
            $"Inputs {session.Inputs.Count}    GPU {gpuText}    RAM {ramText}    VRAM {vramText}{extra}    " +
            $"Render {stats.RenderMs:0.0} / {stats.FrameBudgetMs:0.0} ms{stream}";
    }

    /// <summary>Only touches the rows whose values changed, so the table stops redrawing every tick.</summary>
    private void SyncRows(List<Row> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (i >= _rows.Count)
                _rows.Add(rows[i]);
            else if (!Equals(_rows[i], rows[i]))
                _rows[i] = rows[i];
        }
        while (_rows.Count > rows.Count)
            _rows.RemoveAt(_rows.Count - 1);
    }

    private static string FormatUptime(ulong ms)
    {
        if (ms == 0)
            return "—";
        var span = TimeSpan.FromMilliseconds(ms);
        if (span.TotalHours >= 1)
            return $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
        return $"{span.Minutes:00}:{span.Seconds:00}";
    }

    private static string FormatBytes(ulong bytes)
    {
        if (bytes == 0)
            return "—";
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:0.0} KB";
        if (bytes < 1024UL * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024.0):0.0} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.00} GB";
    }

    // WINUI: the template binds to these public properties by name, so the record is not private.
    internal sealed record Row(string Name, string Kind, string Size, string Uptime, string Lost, string Cpu, string Gpu, string Ram, string Vram);
}
