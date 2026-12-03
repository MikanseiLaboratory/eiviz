using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using System.IO;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Eiviz.Host.I18n;

namespace Eiviz.Host.Dialogs;

/// <summary>
/// The export settings, in their own window. The deck keeps one button for it: the
/// mode, the codec and the path are set here, and the progress of a running export is
/// shown here too.
///
/// The window owns no recording state. It is handed the segments to write, or a
/// callback that builds them when the operator presses Export, so the deck stays the
/// only place that decides what "the selected clip" or "this angle" means.
/// </summary>
public partial class ReplayExportWindow : Window, IModalDialog
{
    private readonly IReadOnlyList<ExportModeChoice> _modes;
    private readonly Func<string, ReplayExportRequest> _buildRequest;
    private readonly Func<(uint Width, uint Height, uint FpsNum, uint FpsDen, uint Bitrate)> _format;
    private readonly Func<IReadOnlyList<(uint Id, string Label)>> _angles;
    private readonly Func<bool> _isRecording;
    private readonly Action<string, string> _start;

    /// <summary>WPF's <c>DialogResult</c>; the deck shows this window modeless, so it stays null.</summary>
    public bool? Result { get; set; }

    /// <summary>
    /// Builds the window.
    /// </summary>
    /// <param name="modes">What the operator may export, already localised.</param>
    /// <param name="buildRequest">What a mode key exports, in order.</param>
    /// <param name="format">Picture format and bitrate for the file.</param>
    /// <param name="angles">Angles an all-angles export writes, one file each.</param>
    /// <param name="isRecording">Whether a recording runs: the export asks first.</param>
    /// <param name="start">Hands one export body to the mixer, with a label for the UI.</param>
    /// <param name="owner">The window this dialog belongs to.</param>
    public ReplayExportWindow(
        IReadOnlyList<ExportModeChoice> modes,
        Func<string, ReplayExportRequest> buildRequest,
        Func<(uint Width, uint Height, uint FpsNum, uint FpsDen, uint Bitrate)> format,
        Func<IReadOnlyList<(uint Id, string Label)>> angles,
        Func<bool> isRecording,
        Action<string, string> start,
        Window? owner = null)
    {
        _modes = modes;
        _buildRequest = buildRequest;
        _format = format;
        _angles = angles;
        _isRecording = isRecording;
        _start = start;
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        // WINUI: ShowInTaskbar="False" from the WPF window.
        HostWindows.SetShowInTaskbar(this, false);
        // WINUI: Width/Height/MinWidth/MinHeight from the WPF window; WinUI has no minimum size.
        HostWindows.SetClientSize(this, 720, 360);
        // WINUI: the title was a binding in the WPF window, and Window.Title cannot be bound.
        Title = Loc.T("replay.export");
        HostWindows.CenterOnOwner(this, owner);
        ExportModeBox.ItemsSource = _modes;
        ExportModeBox.DisplayMemberPath = nameof(ExportModeChoice.Label);
        ExportModeBox.SelectedIndex = 0;
        // The window follows its own export. The deck reports progress for the files it
        // queued, but this window can start one nothing else is tracking — an export begun
        // here while the deck's queue was empty was never reported, so the button stayed
        // disabled and the operator saw no sentence at all.
        _tick = DispatcherQueue.CreateTimer();
        _tick.Interval = TimeSpan.FromMilliseconds(200);
        _tick.IsRepeating = true;
        _tick.Tick += (_, _) => Poll();
        Closed += OnClosed;
    }

    private readonly DispatcherQueueTimer _tick;

    /// <summary>
    /// The files still to write, one per angle for an all-angles export. The module runs one
    /// export at a time and cancels whatever was running when a second is started, so the
    /// next one may only be handed over once the current one has finished.
    /// </summary>
    private readonly Queue<(string Body, string Label)> _pending = new();

    private void Poll()
    {
        if (!IsBusy)
            return;
        var progress = Backend?.ReplayExportProgress() ?? "";
        if (progress.Length == 0)
            return;
        var step = ReplayExportProgress.Parse(progress);
        ShowProgress(step.State switch
        {
            1 => Loc.Format("replay.exportRunning", step.Done, step.Total, step.Skipped),
            2 => Loc.Format("replay.exportDone", step.Done, step.Skipped),
            3 => Loc.Format("replay.exportError", step.Message),
            4 => Loc.T("replay.exportCancelled"),
            _ => "",
        });
        // The state is what says the file is finished, not the sentence: the sentence is
        // localised and formatted, so matching its text would only work in one language.
        if (step.State is 2 or 3 or 4)
            Release();
    }

    private static IEivizBackend? Backend => (Application.Current as App)?.Backend;

    /// <summary>Shows what a running export is doing. Called by the deck's poll.</summary>
    public void ShowProgress(string text)
    {
        if (ExportStatusText is not null)
            ExportStatusText.Text = text;
    }

    /// <summary>Whether the window is waiting on an export to finish.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Lets the operator start another file.</summary>
    private void Release()
    {
        if (!IsBusy)
            return;
        // Another angle is waiting: hand it over and stay busy, so the files are written one
        // after another instead of the later ones cancelling the earlier.
        if (_pending.Count > 0)
        {
            var (body, label) = _pending.Dequeue();
            _start(body, label);
            return;
        }
        IsBusy = false;
        _tick.Stop();
        ExportStartButton.IsEnabled = true;
    }

    // WINUI: Microsoft.Win32.SaveFileDialog is WPF-only; the host's picker is async, and it
    // already asks before overwriting a file.
    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var path = await FilePicker.PickSaveAsync(
            this,
            $"replay-{DateTime.Now:yyyyMMdd-HHmmss}.mp4",
            [".mp4"]);
        if (path is not null)
            ExportPathBox.Text = path;
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (ExportModeBox.SelectedItem is not ExportModeChoice mode)
        {
            // Saying nothing here left the button looking dead.
            ExportStatusText.Text = Loc.T("replay.exportNeedMode");
            return;
        }
        var path = ExportPathBox.Text.Trim();
        if (path.Length == 0)
        {
            ExportStatusText.Text = Loc.T("replay.exportNeedPath");
            return;
        }
        // A folder is a reasonable thing to type, and the MP4 writer answers it with an
        // opaque E_INVALIDARG. Put a name inside it instead of failing.
        if (Directory.Exists(path))
        {
            path = Path.Combine(path, $"replay-{DateTime.Now:yyyyMMdd-HHmmss}.mp4");
            ExportPathBox.Text = path;
        }
        else if (!Path.HasExtension(path))
        {
            // The MP4 writer picks its container from the extension; a path without one
            // fails with a bare E_INVALIDARG that says nothing about the cause.
            path += ".mp4";
            ExportPathBox.Text = path;
        }
        var request = _buildRequest(mode.Key);
        if (request.IsEmpty)
        {
            // "Nothing recorded" is only true when there is no recording. Choosing one clip
            // with no clip selected is a different problem and needs a different sentence.
            ExportStatusText.Text = Loc.T(mode.Key switch
            {
                "Clip" => "replay.exportNeedClip",
                "Playlist" or "PlaylistWithTransitions" => "replay.exportNeedPlaylist",
                _ => "replay.exportNothing",
            });
            return;
        }
        if (_isRecording())
        {
            // WINUI: WinUI has no MessageBox; HostMessage keeps the same native dialog.
            var answer = HostMessage.Show(
                this,
                Loc.T("replay.exportWhileRecording"),
                Loc.T("replay.export"),
                HostMessageButtons.OkCancel,
                HostMessageIcon.Warning);
            if (answer != HostMessageResult.Ok)
                return;
        }
        var codec = ExportCodecBox.SelectedIndex == 1 ? "Hevc" : "H264";
        var (width, height, fpsNum, fpsDen, bitrate) = _format();
        var (segments, clips) = request.Members();
        string Body(string target) =>
            $"{{\"path\":{JsonSerializer.Serialize(target)},\"width\":{width},\"height\":{height}," +
            $"\"fpsNum\":{fpsNum},\"fpsDen\":{fpsDen},\"bitrate\":{bitrate},\"sampleRate\":48000," +
            $"\"channels\":2,\"withAudio\":true,\"codec\":\"{codec}\"," +
            $"\"segments\":{segments},\"clips\":{clips}}}";
        IsBusy = true;
        ExportStartButton.IsEnabled = false;
        _tick.Start();
        _pending.Clear();
        if (mode.Key == "AllAngles")
        {
            // One file per angle, so a multi-camera export stays usable. They queue: the
            // module writes one file at a time and a second request cancels the first.
            foreach (var angle in _angles())
            {
                var target = Path.Combine(
                    Path.GetDirectoryName(path) ?? "",
                    $"{Path.GetFileNameWithoutExtension(path)}-angle{angle.Id}{Path.GetExtension(path)}");
                _pending.Enqueue((Body(target), $"{angle.Label} → {Path.GetFileName(target)}"));
            }
            if (_pending.Count > 0)
            {
                var (body, label) = _pending.Dequeue();
                _start(body, label);
            }
        }
        else
        {
            _start(Body(path), Path.GetFileName(path));
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// The timer outlives the window's controls, and a tick after they are gone would write
    /// to them.
    /// </summary>
    /// <remarks>WINUI: WinUI windows have no <c>OnClosed</c> override; the <c>Closed</c> event is the hook.</remarks>
    private void OnClosed(object sender, WindowEventArgs args) => _tick.Stop();
}

/// <summary>One entry of the "what to export" list.</summary>
public sealed record ExportModeChoice(string Key, string Label);
