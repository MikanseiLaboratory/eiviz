using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using Windows.UI;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;
using Eiviz.Host.Preview;

namespace Eiviz.Host.Dialogs;

/// <summary>
/// Live replay operator surface. Mark In/Out and the transport sit together at
/// the bottom, the angle multiview and the event/playlist lists fill the middle,
/// and the recording timecode is always visible.
/// </summary>
public partial class ReplayWindow : Window
{
    private const uint MarkUnknown = uint.MaxValue;

    // The live document: App.ReplaceDocument swaps the Session object whenever the mixer reports a change, so a window that keeps the instance it was opened with writes its edits back into an outdated copy.
    private Session _session => ((App)Application.Current).Session;
    /// <summary>The window that opened the deck, for the messages it sends back.</summary>
    private readonly MainWindow? _main;
    private readonly DispatcherQueueTimer _timer;
    private readonly List<VideoSurface> _angleHosts = [];

    /// <summary>
    /// Frames between presentations of an angle tile.
    ///
    /// A tile costs one swapchain present, and there is one per angle. Presenting them every frame
    /// spends the whole frame on thumbnails at sixteen angles; a third of the rate still shows a
    /// moving picture, which is what an operator needs to judge a cut.
    /// </summary>
    private const uint AngleTilePresentInterval = 3;
    /// <summary>
    /// Monitor ids of the two deck monitors: what the channel is sending out and
    /// the angle being recorded. They are retargeted only when the source changes,
    /// because a retarget every poll would tear the picture.
    /// </summary>
    private ulong _outputMonitorId;
    private ulong _liveMonitorId;
    private ulong _outputSource;
    private ulong _liveSource;
    private JsonObject? _replay;
    private string _lastJson = "";
    private ulong _playlistId;
    /// <summary>The project's playlists, as the picker shows them.</summary>
    private IReadOnlyList<ReplayPlaylistInfo> _playlistChoices = [];
    private uint _channel;
    private ulong? _inFrame;
    /// <summary>
    /// Where the channel is: at the live edge, playing recorded material, or paused. One
    /// value rather than a live flag and a playing flag, because the two could disagree and
    /// did — a seek cleared one and not the other, and the deck then showed a live button
    /// over a paused channel.
    /// </summary>
    private ReplayTransportState _transport = ReplayTransportState.AtEdge;
    /// <summary>True while the playlist goes round again at its end.</summary>
    private bool _looping;
    /// <summary>Keeps the last clip running past its out point instead of stopping there.</summary>
    private bool _holdLast;
    /// <summary>
    /// Paints the remaining time between the 200 ms status ticks. A countdown that
    /// steps five times a second reads as a stopped clock; the position is known, so
    /// it is advanced by the elapsed time instead of waiting for the next tick.
    /// </summary>
    private readonly DispatcherQueueTimer _headerTimer;
    private ulong _headerOut;
    private ulong _headerPosition;
    private long _headerAt;
    private bool _headerPlaying;
    /// <summary>The operator picked a camera in this window since it last loaded.</summary>
    private bool _angleEdited;
    /// <summary>Events this window deleted, so a merge does not put them back.</summary>
    private readonly HashSet<ulong> _deletedEvents = [];
    /// <summary>Clips this window deleted, by uid.</summary>
    private readonly HashSet<string> _deletedClips = [];
    /// <summary>True while the input picture is a grid of every angle.</summary>
    private bool _multiview;
    /// <summary>
    /// One angle tile. Wider than 16:9 and shorter than a full picture, so a deck with
    /// several angles keeps the event and playlist lists in view: those lists are where
    /// the operator works, and a full-height picture per angle pushes them off the
    /// window. The picture is scaled to fit inside, so nothing is cropped.
    /// </summary>
    private const double AngleTileWidth = 220;
    private const double AngleTileHeight = 100;
    /// <summary>True while the seek slider is being moved to match the channel.</summary>
    private bool _sliderGuard;

    /// <summary>
    /// Where the operator last put the playhead by dragging or clicking the bar, or null when
    /// they have not seeked. A paused channel does not move its own position, so without this
    /// the poll put the bar back where it was and a click looked ignored.
    /// </summary>
    private ulong? _seekedFrame;

    /// <summary>
    /// The event Mark In opened and Mark Out will close. Null when no mark is open, and when
    /// the range came from somewhere the deck did not open itself (Mark Last, a remote mark).
    /// </summary>
    private ulong? _openEventId;
    private ulong _outFrame;
    /// <summary>
    /// True between Mark In and Mark Out. The mark itself stays on screen after it
    /// is taken, so this, not <c>_inFrame</c>, decides whether Mark Out may run.
    /// </summary>
    private bool _markOpen;
    /// <summary>
    /// True while the mixer is recording. A Remote cannot read it, so it stays null
    /// there and the deck keeps both buttons available.
    /// </summary>
    private bool? _recording;
    private int _speedMilli = 1000;
    private bool _loadingTransition;
    private TagCheckPanel? _clipTags;

    /// <summary>
    /// A message the operator has to see, held over the state line for a few ticks.
    /// The state line is rewritten every poll, so a notice that is not repeated
    /// would vanish before it could be read.
    /// </summary>
    private string _notice = "";
    private int _noticeTicks;
    /// <summary>
    /// The files an export writes, in order, and the progress of the one running. Several
    /// files (one per angle) go out one after another, because the store runs one export at
    /// a time.
    /// </summary>
    private readonly ReplayExportController _export = new();

    private static IEivizBackend? Backend => (Application.Current as App)?.Backend;

    /// <summary>When the operator last dragged the waveform, so a drag does not flood
    /// the mixer with one seek per pixel.</summary>
    private long _lastSeekAt;

    public ReplayWindow(Session session, MainWindow? main = null)
    {
        InitializeComponent();
        HostWindows.Init(this);
        // WINUI: Width/Height/ShowInTaskbar/WindowStartupLocation came from the WPF window.
        HostWindows.SetClientSize(this, 1600, 900);
        HostWindows.SetShowInTaskbar(this, true);
        // WINUI: the title was a binding in the WPF window, and Window.Title cannot be bound.
        Title = Loc.T("replay.windowTitle");
        // A deck is centred on the screen, not on the switcher: the main window is deliberately
        // not its owner, so an operator can move the switcher over it.
        HostWindows.CenterOnOwner(this, null);
        // WINUI: the surfaces parent their child HWND to the window, so they have to know it
        // before they first load.
        LiveMonitor.OwnerWindow = this;
        OutputMonitor.OwnerWindow = this;
        // The waveform doubles as the seek bar.
        Waveform.SeekRequested += OnWaveformSeek;
        Waveform.InRequested += OnWaveformMarkIn;
        Waveform.OutRequested += OnWaveformMarkOut;
        _headerTimer = DispatcherQueue.CreateTimer();
        _headerTimer.Interval = TimeSpan.FromMilliseconds(33);
        _headerTimer.IsRepeating = true;
        _headerTimer.Tick += (_, _) => UpdateHeader();
        Closed += (_, _) => _headerTimer.Stop();

        _main = main;
        // WINUI: a WinUI window has no Loaded event; the root element carries one.
        if (Content is FrameworkElement root)
            root.Loaded += OnLoaded;
        Closed += OnClosed;
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(200);
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => Tick();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _replay = ReplayModel.Parse(_session);
        RefreshExportModes();
        if (_replay is null)
        {
            // WINUI: WinUI has no MessageBox; HostMessage keeps the same native dialog.
            HostMessage.Show(this, Loc.T("replay.missing"), Title);
            Close();
            return;
        }
        _lastJson = _session.ReplayJson;
        RefreshPlaylistChoices();
        // The deck monitors: the channel's own picture (what goes out) and the angle
        // being recorded (what comes in).
        _outputMonitorId = _session.NextMonitorId++;
        _liveMonitorId = _session.NextMonitorId++;
        OutputMonitor.Loaded += (_, _) => RetargetMonitors();
        LiveMonitor.Loaded += (_, _) => RetargetMonitors();
        // The same rule the main window applies to its preview surfaces: a monitor is
        // presented every N master frames, N coming from the session. Presenting every
        // frame costs GPU time for a picture an eye cannot tell apart, and the deck is
        // one of several consumers of the same texture.
        ApplyDeckPresentInterval();
        BuildChannels();
        BuildAngles();
        // The speed the deck starts on is lit, the way a controller's transport shows it.
        RefreshSpeedButtons();
        RefreshEvents();
        RefreshPlaylist();
        Tick();
        _timer.Start();
        _headerTimer.Start();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _timer.Stop();
        _headerTimer.Stop();
        foreach (var host in _angleHosts)
            host.ReleaseNative();
        _angleHosts.Clear();
        OutputMonitor.ReleaseNative();
        LiveMonitor.ReleaseNative();
    }

    /// <summary>
    /// Marks the clip the channel is playing and keeps the transport label honest.
    /// Playback is the mixer's state, not the window's: a playlist that is not
    /// looping stops on its own, and the deck must say so the moment it happens.
    /// </summary>
    private void RefreshOnAir()
    {
        if (_replay is null)
            return;
        var state = Backend?.ReplayChannelState(_channel);
        if (state is { } mixer)
        {
            var wasPlaying = _transport.Playing;
            // The mixer knows whether the channel is advancing; the deck only knows what it
            // last asked for, and the two drift when a clip ends or a recording stops. Where
            // the picture came from is the operator's choice, so only the playing half is
            // taken from the mixer.
            _transport = ReplayTransportRules.Adopt(_transport, mixer.Playing != 0);
            // A channel that is advancing is the authority on where the playhead is; the
            // operator's paused seek no longer applies.
            if (mixer.Playing != 0)
                _seekedFrame = null;
            _headerOut = mixer.OutFrame;
            _headerPosition = mixer.PositionFrame;
            _headerPlaying = mixer.Playing > 0;
            _headerAt = System.Diagnostics.Stopwatch.GetTimestamp();
            if (wasPlaying != _transport.Playing)
            {
                UpdatePlayButton();
                UpdatePauseButton();
            }
        }
        // While a clip plays, the header shows how much of it is left instead of the
        // recording timecode: that is the number the operator acts on during a replay.
        if (state is { Playing: > 0, OutFrame: > 0 } air && air.OutFrame > air.PositionFrame)
        {
            var fps = _replay is null ? 0.0 : ReplayModel.Rate(ReplayModel.Fps(_replay, _session));
            if (fps > 0)
            {
                RecordTcLabel.Text = Loc.T("replay.clipRemaining");
                RecordTcText.Text = "-" + ReplayModel.Timecode(air.OutFrame - air.PositionFrame, ReplayModel.Fps(_replay!, _session));
            }
        }
        else
        {
            RecordTcLabel.Text = Loc.T("replay.recordTc");
        }
        // The waveform follows the picture, not the recorder: while a clip plays the
        // middle of the strip is the frame on air, so the operator sees what is behind
        // and ahead of the playhead.
        if (state is { Playing: > 0 } live)
        {
            Waveform.PositionFrame = live.PositionFrame;
        }
        var rows = PlaylistList.ItemsSource as List<ClipRow> ?? [];
        var playing = state is { Playing: > 0 };
        foreach (var row in rows)
        {
            // The channel reports the identity of the clip it is playing. Comparing ranges
            // instead missed the marker whenever the row on screen was not the one the
            // transport had reached, and could not tell two clips of the same range apart.
            var onAir = playing && state is { } now && now.ClipUidHash == ReplayClipRows.UidHash(row.Uid);
            var marker = onAir ? "▶" : "";
            if (row.Marker != marker)
            {
                row.IsLoading = true;
                row.Marker = marker;
                row.IsLoading = false;
            }
        }
    }

    /// <summary>
    /// Points the deck monitors at the channel's output and the selected angle's
    /// live picture. Called on load and whenever either source changes.
    /// </summary>
    private void RetargetMonitors()
    {
        if (_replay is null)
            return;
        var channel = ReplayModel.Channels(_replay).FirstOrDefault(item => item.Index == _channel);
        var source = channel?.SourceId ?? 0;
        if (source != _outputSource)
        {
            _outputSource = source;
            if (source != 0)
                OutputMonitor.RetargetMonitor(_outputMonitorId, source);
        }
        OutputLabel.Text = channel is null
            ? Loc.T("replay.noChannels")
            : Loc.Format("replay.outputLabel", channel.Label, _transport.Playing ? Loc.T("replay.playing") : Loc.T("replay.stopped"));
        // Whether the channel reaches the program is the operator's business: the deck
        // reports what the channel is sending, not where it is used.

        var angle = ActiveAngle();
        var live = angle?.LiveSourceId ?? 0;
        if (live != _liveSource)
        {
            _liveSource = live;
            if (live != 0)
                LiveMonitor.RetargetMonitor(_liveMonitorId, live);
        }
        LiveLabel.Text = angle is null
            ? Loc.T("replay.noActiveAngle")
            : Loc.Format("replay.inputLabel", angle.Label);
    }

    /// <summary>Angle the operator is watching, or null when Replay has none.</summary>
    private ReplayAngleInfo? ActiveAngle()
    {
        if (_replay is null)
            return null;
        var active = ReplayModel.ActiveAngle(_replay);
        foreach (var angle in ReplayModel.Angles(_replay))
        {
            if (angle.Id == active)
                return angle;
        }
        return ReplayModel.Angles(_replay).FirstOrDefault();
    }

    /// <summary>
    /// Fills the playlist picker from the document and shows the one this channel plays.
    /// A project can hold several playlists, so the picker is what says which one the
    /// deck below is showing.
    /// </summary>
    private void RefreshPlaylistChoices()
    {
        if (_replay is null)
            return;
        // Everything below sets the picker's selection itself, which raises SelectionChanged.
        // That is the deck showing what the channel plays, not the operator picking a list, so
        // it must not be written back as an edit.
        _rebuildingPlaylists = true;
        try
        {
            var lists = ReplayModel.Playlists(_replay);
            if (lists.Count == 0)
            {
                ReplayModel.EnsurePlaylist(_replay, _channel);
                lists = ReplayModel.Playlists(_replay);
            }
            // A channel that names no playlist gets its own, not the project's first one. Handing
            // it the first list made a second channel show — and add to — the first channel's
            // playlist, so two operators on two channels fought over one list.
            //
            // The assignment is written straight back: `Tick` re-parses the document whenever it
            // changes, so a channel pointed at a list only in this copy was overwritten by the
            // next poll before anything saved it, and the channel stayed playlist-less for ever.
            var assigned = false;
            var current = ReplayModel.ChannelPlaylist(_replay, _channel)
                ?? ReplayModel.EnsurePlaylist(_replay, _channel);
            if (ReplayModel.ChannelPlaylist(_replay, _channel) != current)
            {
                ReplayModel.SetChannelPlaylist(_replay, _channel, current);
                assigned = true;
            }
            if (assigned)
            {
                // Written back at once, through the same difference the deck always sends:
                // `Tick` re-parses the document whenever it changes, so a channel pointed at a
                // list only in this copy lost the assignment to the next poll before anything
                // saved it, and the channel stayed playlist-less for ever.
                _playlistId = current;
                SaveDocument();
            }
            lists = ReplayModel.Playlists(_replay);
            _playlistId = current;
            _playlistChoices = lists;
            PlaylistBox.ItemsSource = lists;
            PlaylistBox.DisplayMemberPath = nameof(ReplayPlaylistInfo.Label);
            PlaylistBox.SelectedItem = lists.FirstOrDefault(list => list.Id == current) ?? lists[0];
            PlaylistNameBox.Text = lists.FirstOrDefault(list => list.Id == current)?.Name ?? "";
            PlaylistRemoveButton.IsEnabled = lists.Count > 1;
        }
        finally
        {
            _rebuildingPlaylists = false;
        }
    }

    private void Playlist_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_replay is null || PlaylistBox.SelectedItem is not ReplayPlaylistInfo choice)
            return;
        if (choice.Id == _playlistId)
            return;
        // Rebuilding the picker to follow a channel change selects a list itself. That is the
        // deck showing what the channel already plays, not the operator choosing a new one, so
        // it must not move the channel — doing so put the previous channel's list back on the
        // channel the operator had just switched to.
        if (_rebuildingPlaylists)
            return;
        // Switching the picker moves the *channel*: that is what plays a playlist.
        _playlistId = choice.Id;
        ReplayModel.SetChannelPlaylist(_replay, _channel, choice.Id);
        PlaylistNameBox.Text = choice.Name;
        SaveDocument();
        RefreshPlaylist();
    }

    /// <summary>True while the picker is rebuilt, so its own selection is not an edit.</summary>
    private bool _rebuildingPlaylists;

    private void PlaylistName_Changed(object sender, RoutedEventArgs e)
    {
        if (_replay is null)
            return;
        var name = PlaylistNameBox.Text.Trim();
        if (name.Length == 0)
        {
            Warn(Loc.T("replay.playlistNameEmpty"));
            RefreshPlaylistChoices();
            return;
        }
        if (!ReplayModel.RenamePlaylist(_replay, _playlistId, name))
            return;
        SaveDocument();
        RefreshPlaylistChoices();
    }

    /// <summary>
    /// Keeps a clip selected, so the tag panel under the list edits the row the operator
    /// is looking at rather than the row they last touched.
    /// </summary>
    private void PlaylistList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        RefreshClipTags(PlaylistList.SelectedItem is ClipRow row ? row.Uid : "");

    /// <summary>
    /// Renames a marked event. The event list is where a highlight is found again during a
    /// show, and "リプレイ 7" is not something anyone can pick out at speed.
    /// </summary>
    private void EventNameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_replay is null || sender is not TextBox { Tag: EventRow row })
            return;
        var name = ((TextBox)sender).Text.Trim();
        if (name.Length == 0 || name == row.Name)
            return;
        foreach (var entry in _replay["events"] as JsonArray ?? [])
        {
            if (entry is JsonObject item && (item["id"]?.GetValue<ulong>() ?? 0) == row.Id)
                item["name"] = name;
        }
        row.Name = name;
        SaveDocument();
    }

    private void PlaylistAdd_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null)
            return;
        var id = ReplayModel.AddPlaylist(_replay, Loc.Format("replay.playlistDefaultName", ReplayModel.Playlists(_replay).Count + 1));
        // A new playlist is for this channel: creating one and then having to point the
        // channel at it would be two steps for one intention.
        ReplayModel.SetChannelPlaylist(_replay, _channel, id);
        _playlistId = id;
        SaveDocument();
        RefreshPlaylistChoices();
        RefreshPlaylist();
        Warn(Loc.Format("replay.playlistAdded", PlaylistNameBox.Text));
    }

    private void PlaylistRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null || _playlistChoices.Count <= 1)
        {
            Warn(Loc.T("replay.playlistLast"));
            return;
        }
        var users = ReplayModel.ChannelsUsingPlaylist(_replay, _playlistId);
        if (users > 1)
        {
            Warn(Loc.Format("replay.playlistInUse", users));
            return;
        }
        var clips = ReplayModel.Clips(_replay, _playlistId).Count;
        if (clips > 0)
        {
            // WINUI: WinUI has no MessageBox; HostMessage keeps the same native dialog.
            var answer = HostMessage.Show(
                this,
                Loc.Format("replay.playlistDeleteClips", clips),
                Title,
                HostMessageButtons.YesNo,
                HostMessageIcon.Warning);
            if (answer != HostMessageResult.Yes)
                return;
        }
        ReplayModel.RemovePlaylist(_replay, _playlistId);
        var remaining = ReplayModel.Playlists(_replay);
        var next = remaining.FirstOrDefault();
        if (next is not null)
            ReplayModel.SetChannelPlaylist(_replay, _channel, next.Id);
        SaveDocument();
        RefreshPlaylistChoices();
        RefreshPlaylist();
    }

    /// <summary>
    /// The keys an operator works by, the way a replay controller has them: mark, play,
    /// step, cue. A field being typed into keeps its own keys, so a name can contain an
    /// i or an o.
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (IsTyping())
            return;
        switch (e.Key)
        {
            case VirtualKey.Space:
                Play_Click(this, new RoutedEventArgs());
                break;
            case VirtualKey.I:
                MarkIn_Click(this, new RoutedEventArgs());
                break;
            case VirtualKey.O:
                MarkOut_Click(this, new RoutedEventArgs());
                break;
            case VirtualKey.L:
                Live_Click(this, new RoutedEventArgs());
                break;
            case VirtualKey.Left:
                StepBack_Click(this, new RoutedEventArgs());
                break;
            case VirtualKey.Right:
                StepForward_Click(this, new RoutedEventArgs());
                break;
            case VirtualKey.Enter:
                CueSelectedClip();
                break;
            case VirtualKey.Delete:
                ClipRemove_Click(this, new RoutedEventArgs());
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// True while the keyboard belongs to a field that wants the character itself,
    /// which also keeps a combo box's prefix search working.
    /// </summary>
    private bool IsTyping() =>
        Content is FrameworkElement replayRoot && FocusManager.GetFocusedElement(replayRoot.XamlRoot) is TextBox or ComboBox;

    private void Tick()
    {
        // The document can change under us: the remote core accepts edits from
        // another host, and the vMix API can create events.
        if (_session.ReplayJson != _lastJson)
        {
            var parsed = ReplayModel.Parse(_session);
            if (parsed is not null)
            {
                _replay = parsed;
                // The document now on air is the truth, including the camera another
                // writer selected while this window was open.
                _angleEdited = false;
                _deletedEvents.Clear();
                _deletedClips.Clear();
                RefreshPlaylistChoices();
                _lastJson = _session.ReplayJson;
                // A second Replay input adds a channel to the document, so the picker has to
                // follow. It used to be built only when the window opened, which left a deck
                // that was already on screen offering channel A alone: the operator added
                // Replay B and could not select it without closing and reopening the deck.
                BuildChannels();
                BuildAngles();
                RefreshEvents();
                RefreshPlaylist();
                RefreshDefaultTransition();
            }
        }
        RefreshStatus();
        RefreshOnAir();
        RetargetMonitors();
        RefreshExport();
    }

    /// <summary>Follows the running export and puts its sentence on the deck's line.</summary>
    private void RefreshExport() => _export.Poll(Backend);

    /// <summary>One export sentence for the window and the deck's own status line.</summary>
    private void Report(string text)
    {
        _exportWindow?.ShowProgress(text);
        ExportStatusText.Text = text;
    }

    /// <summary>The export settings window, while it is open.</summary>
    private ReplayExportWindow? _exportWindow;

    /// <summary>
    /// Opens the export settings. The deck keeps one button: the mode, the codec and
    /// the path live in the window, and so does the progress of a running export.
    /// </summary>
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null)
            return;
        if (_exportWindow is { } open)
        {
            open.Activate();
            return;
        }
        if (Backend?.IsRemote == true)
        {
            Warn(Loc.T("replay.exportLocalOnly"));
            return;
        }
        var modes = new List<ExportModeChoice>
        {
            new("Clip", Loc.T("replay.exportClip")),
            // Two playlist modes: the clips as they play, and the same clips joined by
            // cuts. The first is what the operator watched; the second is what they get
            // when a file has to be plain cuts.
            new("PlaylistWithTransitions", Loc.T("replay.exportPlaylistTransitions")),
            new("Playlist", Loc.T("replay.exportPlaylistCut")),
            new("Angle", Loc.T("replay.exportAngle")),
            new("AllAngles", Loc.T("replay.exportAllAngles")),
        };
        // WINUI: WinUI windows have no Owner, so the deck hands itself over and the window
        // is shown with Activate.
        var window = new ReplayExportWindow(
            modes,
            BuildRequest,
            ExportFormat,
            () => [.. ExportAngles().Select(angle => (angle.Id, angle.Label))],
            () => _recording == true,
            (body, label) => StartExport(body, label),
            this);
        window.Closed += (_, _) => _exportWindow = null;
        _exportWindow = window;
        window.Activate();
    }

    /// <summary>Hands one export body to the controller, which writes it in turn.</summary>
    private void StartExport(string body, string label) => _export.Start(body, label, Backend);
    /// <summary>
    /// What the chosen mode exports, in order.
    ///
    /// The playlist modes hand the clips over with their transitions, speeds, gains and
    /// audio choices, because that is what "export the playlist" means: the programme the
    /// operator watched, not the same frames joined by cuts. The angle modes are plain
    /// runs of a whole recording, where there is no playlist to reproduce.
    /// </summary>
    private ReplayExportRequest BuildRequest(string mode)
    {
        var request = new ReplayExportRequest();
        if (_replay is null)
            return request;
        switch (mode)
        {
            case "Clip":
                // The selected clip, or the first one when nothing is selected: an operator
                // who opens the export dialog without picking a row wants a clip, not a
                // sentence telling them what they forgot to do.
                if ((PlaylistList.SelectedItem as ClipRow)?.Uid is { } uid
                    && Clips().FirstOrDefault(item => item.Uid == uid) is { } selected)
                {
                    // A single clip has nothing to join to, so its transition is not
                    // exported: there is no next clip for it to dissolve into.
                    request.AddClip(selected, null);
                }
                else if (Clips().FirstOrDefault() is { } first)
                {
                    request.AddClip(first, null);
                }
                break;
            case "PlaylistWithTransitions":
                foreach (var clip in Clips())
                    request.AddClip(clip, ReplayTransitionExport.From(clip.Transition));
                break;
            case "Playlist":
                // Cuts only is exported as plain runs of frames, not as clips with no
                // transition: that way the request never asks the module to compose
                // anything, and the file comes out the same either way.
                foreach (var clip in Clips())
                    request.AddSegment(clip.AngleId, clip.InFrame, clip.OutFrame);
                break;
            case "Angle":
            case "AllAngles":
                foreach (var angle in ExportAngles())
                {
                    var range = Backend?.ReplayAngleRange(angle.Id);
                    if (range is { } bounds)
                        request.AddSegment(angle.Id, bounds.First, bounds.Last);
                    if (mode == "Angle")
                        break;
                }
                break;
        }
        return request;
    }

    /// <summary>Angles in the order an export should walk them: the one on air first.</summary>
    private List<ReplayAngleInfo> ExportAngles()
    {
        if (_replay is null)
            return [];
        var active = ReplayModel.ActiveAngle(_replay);
        var angles = ReplayModel.Angles(_replay).ToList();
        if (active == 0)
            return angles;
        return [.. angles.OrderBy(angle => angle.Id == active ? 0 : 1)];
    }

    private (uint Width, uint Height, uint FpsNum, uint FpsDen, uint Bitrate) ExportFormat()
    {
        if (_replay is null)
            return (1920, 1080, 60, 1, 20_000_000);
        var format = _replay["format"] as JsonObject;
        var width = format?["width"]?.GetValue<uint>() ?? 1920;
        var height = format?["height"]?.GetValue<uint>() ?? 1080;
        var (fpsNum, fpsDen) = ReplayModel.Fps(_replay, _session);
        var profile = format?["profile"]?.GetValue<string>() ?? "Sq";
        // Matches the recording profiles: HQ carries the most detail.
        var bitrate = profile switch
        {
            "Hq" => 40_000_000u,
            "Lq" => 8_000_000u,
            _ => 20_000_000u
        };
        return (width, height, fpsNum, fpsDen, bitrate);
    }

    private void RefreshExportModes()
    {
    }

    private unsafe void RefreshStatus()
    {
        if (_replay is null)
            return;
        var fps = ReplayModel.Fps(_replay, _session);
        MixerReplayStats stats = default;
        // One entry per angle the plan allows: Enterprise is unlimited, so this is the
        // mixer-side cap (32) rather than a number that happened to fit Professional.
        var angleBuffer = stackalloc MixerReplayAngleStats[32];
        MixerReplayAngleStats selected = default;
        var selectedAngle = ActiveAngleId();
        var hasSelected = false;
        // A Remote drives Replay on the machine that owns the recording, so there is
        // no recording here to measure. Reporting "idle" would be a lie.
        var remote = Backend?.IsRemote == true;
        if (remote)
        {
            StateText.Text = Loc.T("replay.stateRemote");
            HealthText.Text = Loc.T("replay.remoteMonitor");
            // The recording timecode lives with the recording, not here.
            RecordTcText.Text = "--:--:--:--";
        }
        else if (MixerNative.ReplayCopyStats(&stats, (nint)angleBuffer, 32) == 0 && stats.State != 0)
        {
            _recording = stats.State == 1;
            StateText.Text = stats.State switch
            {
                1 => ReplayHealthText.Recording(stats),
                2 => Loc.T("replay.stateStopped"),
                _ => Loc.T("replay.stateIdle")
            };
            RecordTcText.Text = Stamp(stats.RecordingFrame, string.IsNullOrEmpty(MixerNative.ReplayRecordingUuid()) ? null : MixerNative.ReplayRecordingUuid());
            if (stats.FramesDroppedRecent > 0)
                StateText.Text += "  " + Loc.Format("replay.dropped", stats.FramesDroppedRecent);
            // The buffer holds 32; capping the scan at 8 meant a deck with more angles
            // than that never found its selected one and showed zeros.
            var count = Math.Min(stats.AngleCount, 32u);
            for (var index = 0; index < count; index++)
            {
                if (angleBuffer[index].AngleId == selectedAngle)
                {
                    selected = angleBuffer[index];
                    hasSelected = true;
                }
            }
            RefreshHealth(stats, selected, hasSelected);
        }
        else
        {
            _recording = false;
            StateText.Text = Loc.T("replay.stateIdle");
            HealthText.Text = "";
        }
        // Recording says what is being captured; it said nothing about what is being played, so
        // a replay that was running showed "stopped" the whole time it ran. An operator needs both:
        // recording and playing is a live show building its playlist, stopped and playing is a
        // review of what was already captured.
        if (!remote)
        {
            var playback = _transport.Live
                ? Loc.T("replay.playbackLive")
                : Loc.T(_transport.Playing ? "replay.playbackPlaying" : "replay.playbackStopped");
            StateText.Text = string.IsNullOrEmpty(StateText.Text)
                ? playback
                : $"{StateText.Text}  {playback}";
        }
        // The master frame rate, from the mixer's own frame counter. When a preview looks
        // slow this is the first thing to read: it says whether the mixer is behind or
        // only the window is.
        var runtime = default(MixerRuntimeStats);
        unsafe
        {
            if (MixerNative.CopyRuntimeStats(&runtime) == 0)
                UpdateFps(runtime.FramesRendered);
        }
        MarkOutButton.IsEnabled = _markOpen;
        // The deck shows which of the two it is doing. A Remote cannot read the
        // state, so both stay available there.
        if (!remote)
        {
            RecordButton.IsEnabled = true;
        }
        // A state an operator cannot see is a state they will doubt. The record button
        // burns while it records, and the mark buttons light while a mark is open.
        SetLit(RecordButton, _recording == true, Color.FromArgb(255, 0xE0, 0x52, 0x52));
        SetLit(MarkInButton, _markOpen, Color.FromArgb(255, 0x7F, 0xD1, 0x4B));
        SetLit(CancelMarkButton, _markOpen, Color.FromArgb(255, 0xE0, 0x52, 0x52));
        SetLit(LiveButton, _transport.Live, Color.FromArgb(255, 0x7F, 0xD1, 0x4B));

        // Waveform of the angle the operator is watching, with the marks on it. The
        // peaks come from the recording machine, so a Remote has none to draw.
        var angles = ReplayModel.Angles(_replay);
        if (angles.Count > 0 && !remote)
        {
            var active = ReplayModel.ActiveAngle(_replay);
            var angleId = active != 0 ? active : angles[0].Id;
            Waveform.Refresh(angleId, ReplayModel.Rate(fps));
        }
        // A mark whose frame is unknown cannot be placed on the waveform.
        var placed = HasLocalInFrame;
        Waveform.HasIn = placed;
        Waveform.InFrame = placed ? _inFrame!.Value : 0;
        Waveform.HasOut = placed && _outFrame != 0;
        Waveform.OutFrame = _outFrame;
        Waveform.PositionFrame = remote ? 0 : stats.RecordingFrame;
        SyncRecordingSlider();

        // A refused command must not look like it worked.
        if (_noticeTicks > 0)
        {
            _noticeTicks--;
            StateText.Text = _notice;
        }
        // Timecodes live in the session. The files live on the drive, and a drive
        // that no longer has them has to say so instead of playing black in silence.
        if (!remote && _replay is not null)
        {
            var missing = ReplayModel.MissingRecordingCount(_replay, MixerNative.ReplayRecordingUuid());
            if (missing > 0)
            {
                var warning = Loc.Format("replay.mediaMissing", missing);
                StateText.Text = string.IsNullOrEmpty(StateText.Text)
                    ? warning
                    : StateText.Text + "  " + warning;
            }
        }
    }

    /// <summary>Counts the remaining clip time down between status ticks.</summary>
    private void UpdateHeader()
    {
        // The playhead clock and the whole-recording slider follow the transport even
        // while it is parked, so a jog or a seek reads where it landed.
        UpdatePlayhead();
        SyncRecordingSlider();
        if (_replay is null || _headerOut == 0 || !_headerPlaying)
            return;
        var fps = ReplayModel.Fps(_replay, _session);
        var rate = ReplayModel.Rate(fps);
        if (rate <= 0)
            return;
        var position = _headerPosition;
        if (_headerAt != 0)
        {
            var elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - _headerAt)
                / (double)System.Diagnostics.Stopwatch.Frequency;
            position += ReplayTransportMath.FramesAdvanced(elapsed, rate, _speedMilli);
        }
        if (_headerOut <= position || _headerOut <= _headerPosition)
            return;
        // The guard above leaves something to count down, so this is always positive; the
        // helper still answers 0 rather than wrapping if that ever stops holding.
        var remaining = ReplayTransportMath.RemainingFrames(_headerOut, position);
        RecordTcLabel.Text = Loc.T("replay.clipRemaining");
        RecordTcText.Text = "-" + ReplayModel.Timecode(remaining, fps);
    }

    /// <summary>
    /// Writes the clock at the playhead. The transport's own state is the truth: it
    /// is what the decoder is showing, and it follows every cue, seek and jog.
    /// </summary>
    private void UpdatePlayhead()
    {
        if (_replay is null)
        {
            PlayheadTcText.Text = "--:--:--:--";
            return;
        }
        var state = Backend?.ReplayChannelState(_channel);
        if (state is not { OutFrame: > 0, OutFrame: var outFrame } air || outFrame == 0)
        {
            PlayheadTcText.Text = "--:--:--:--";
            RemainingTcText.Text = "--:--:--:--";
            RemainingPlaylistTcText.Text = "--:--:--:--";
            return;
        }
        PlayheadTcText.Text = Stamp(air.PositionFrame, TransportRecording());
        // What is left of the clip on air, as a duration rather than a time of day: a
        // producer works against the clock, and four seconds left is what decides whether
        // another replay fits before the next item. Played at half speed the same clip has
        // twice as long to run, and that is the number being watched.
        var left = air.OutFrame > air.PositionFrame ? air.OutFrame - air.PositionFrame : 0;
        var rate = air.SpeedMilli > 0 ? air.SpeedMilli : 1000;
        var wall = left * 1000UL / (ulong)rate;
        var fps = ReplayModel.Fps(_replay, _session);
        RemainingTcText.Text = "-" + ReplayModel.Timecode(wall, fps);
        // What is left of the whole playlist after this clip: the segment's real budget,
        // because one more replay only fits if the list still has room.
        var after = PlaylistFramesAfter(air);
        RemainingPlaylistTcText.Text = "-" + ReplayModel.Timecode(wall + after, fps);
    }

    /// <summary>
    /// Frames the playlist still has to run after the clip on air, at the speed each clip
    /// is authored at. The list is the deck's own document, so this needs nothing new from
    /// the mixer; a clip whose speed makes it longer counts for that longer run.
    /// </summary>
    private ulong PlaylistFramesAfter(MixerReplayChannelState air)
    {
        if (_replay is null)
            return 0;
        var clips = ReplayModel.Clips(_replay, _playlistId);
        var passed = false;
        ulong total = 0;
        foreach (var clip in clips)
        {
            if (!passed)
            {
                passed = clip.InFrame <= air.PositionFrame && air.PositionFrame <= clip.OutFrame;
                continue;
            }
            if (clip.OutFrame <= clip.InFrame)
                continue;
            var span = clip.OutFrame - clip.InFrame;
            var speed = clip.Speed > 0 ? clip.Speed : 1.0;
            total += (ulong)Math.Round(span / speed);
        }
        return total;
    }
    /// <summary>Holds the picture; presses again to continue from the same frame.</summary>
    private void PlaylistPause_Click(object sender, RoutedEventArgs e)
    {
        var action = ReplayTransportRules.Toggle(_transport);
        if (Backend?.ReplayTransport(_channel, action.Playing, _speedMilli, action.SeekFrame) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        _transport = action.Next;
        UpdatePlayButton();
        UpdatePauseButton();
        RefreshOnAir();
    }

    private void UpdatePauseButton()
    {
        PlaylistPauseButton.Content = Loc.T(_transport.Playing ? "replay.pause" : "replay.resume");
        // WINUI: WinUI has no ToolTip property; the attached ToolTipService carries it.
        ToolTipService.SetToolTip(PlaylistPauseButton, Loc.T(_transport.Playing ? "replay.pauseHint" : "replay.resumeHint"));
    }

    /// <summary>
    /// Commits an in or out point typed into a clip or event row. The cell shows a
    /// timecode and accepts one back, or a plain frame number.
    /// </summary>
    /// <summary>
    /// A range cell can be scrubbed with the mouse as well as typed into: dragging up
    /// adds frames, dragging down removes them, and the value is committed on release.
    /// </summary>
    private void RangeCell_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box)
            return;
        // Rows are recycled, so the handlers are attached once per cell.
        box.Loaded -= RangeCell_Loaded;
        // The cell shows and accepts the recording's wall-clock timecode, so what the
        // operator sees matches the clock the pictures were recorded on.
        var uuid = RowRecording(box);
        NumericDrag.AttachTimecode(
            box,
            2f,
            text => _replay is not null && ReplayModel.TryParseTimestamp(
                text, ReplayModel.RecordingStart(_replay, uuid), ReplayModel.Fps(_replay, _session), out var frames)
                ? frames
                : null,
            frames => box.Text = Stamp((ulong)Math.Max(0, Math.Round(frames)), uuid),
            () => CommitRange(box));
    }
    /// <summary>The recording the row a range cell belongs to was cut from.</summary>
    private static string? RowRecording(TextBox? box) => box?.Tag switch
    {
        EventRow row => row.RecordingUuid,
        ClipRow clip => clip.RecordingUuid,
        _ => null
    };

    private void RangeCell_LostFocus(object sender, RoutedEventArgs e) => CommitRange(sender as TextBox);

    private void RangeCell_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        CommitRange(sender as TextBox);
        e.Handled = true;
    }

    private void CommitRange(TextBox? box)
    {
        if (box?.Tag is null || _replay is null)
            return;
        var fps = ReplayModel.Fps(_replay, _session);
        if (!ReplayModel.TryParseTimestamp(box.Text, ReplayModel.RecordingStart(_replay, RowRecording(box)), fps, out var frames))
        {
            Warn(Loc.T("replay.badTimecode"));
            RefreshEvents();
            RefreshPlaylist();
            return;
        }
        if (box.Tag is EventRow eventRow)
        {
            if (_replay["events"] is not JsonArray events)
                return;
            var entry = events.OfType<JsonObject>()
                .FirstOrDefault(item => (item["id"]?.GetValue<ulong>() ?? 0) == eventRow.Id);
            if (entry is null)
                return;
            var inFrame = box.Name == "EventInBox" ? frames : entry["inFrame"]?.GetValue<ulong>() ?? 0;
            var outFrame = box.Name == "EventOutBox" ? frames : entry["outFrame"]?.GetValue<ulong>() ?? 0;
            if (outFrame <= inFrame)
            {
                Warn(Loc.T("replay.badRange"));
                RefreshEvents();
                return;
            }
            entry["inFrame"] = inFrame;
            entry["outFrame"] = outFrame;
            SaveDocument();
            RefreshEvents();
            return;
        }
        if (box.Tag is ClipRow clipRow)
        {
            var playlist = ReplayModel.Playlist(_replay, _playlistId);
            if (playlist?["clips"] is not JsonArray clips)
                return;
            var clip = clips.OfType<JsonObject>()
                .FirstOrDefault(item => (item["uid"]?.GetValue<string>() ?? "") == clipRow.Uid);
            if (clip is null)
                return;
            var inFrame = box.Name == "ClipInBox" ? frames : clip["inFrame"]?.GetValue<ulong>() ?? 0;
            var outFrame = box.Name == "ClipOutBox" ? frames : clip["outFrame"]?.GetValue<ulong>() ?? 0;
            if (outFrame <= inFrame)
            {
                Warn(Loc.T("replay.badRange"));
                RefreshPlaylist();
                return;
            }
            clip["inFrame"] = inFrame;
            clip["outFrame"] = outFrame;
            playlist["revision"] = (playlist["revision"]?.GetValue<ulong>() ?? 0) + 1;
            SaveDocument();
            RefreshPlaylist();
        }
    }

    private uint ActiveAngleId()
    {
        if (_replay is null)
            return 0;
        var active = ReplayModel.ActiveAngle(_replay);
        if (active != 0)
            return active;
        var angles = ReplayModel.Angles(_replay);
        return angles.Count > 0 ? angles[0].Id : 0;
    }

    /// <summary>
    /// Where the frames went: what the readback delivered, what the encoder
    /// accepted, and what the disk is doing. Without this an operator only sees
    /// that a recording is short, not which stage lost the picture.
    /// </summary>
    private void RefreshHealth(
        MixerReplayStats stats,
        MixerReplayAngleStats angle,
        bool hasAngle)
    {
        // The sentence itself lives in ReplayHealthText, where both hosts build the same one.
        HealthText.Text = ReplayHealthText.Line(stats, angle, hasAngle);
        // Severity was carried by the mixer and ignored here. A recording that is losing most of
        // its frames keeps the programme picture correct — only the file is short — so without
        // colour the deck looks healthy while nothing usable is being written.
        // WINUI: SetResourceReference/FindResource have no WinUI equivalent; ThemeLookup reads
        // the same theme dictionaries from code.
        HealthText.Foreground = stats.Severity switch
        {
            MixerNative.SeverityCritical => ThemeLookup.Brush("WarnForeground")!,
            MixerNative.SeverityWarning => ThemeLookup.Brush("HudForeground")!,
            _ => ThemeLookup.Brush("DimForeground")!,
        };
        // The timecode is what the operator watches while marking, so a critical problem is
        // repeated there and prefixed, rather than only tinting a line beneath it.
        var critical = stats.Severity == MixerNative.SeverityCritical;
        var alarm = ThemeLookup.Brush("WarnForeground")!;
        RecordTcText.Foreground = critical ? alarm : ThemeLookup.Brush("TextForeground")!;
        RecordTcLabel.Foreground = RecordTcText.Foreground;
        var prefix = Loc.T("replay.alarmPrefix");
        var body = RecordTcText.Text;
        if (body.StartsWith(prefix, StringComparison.Ordinal))
            body = body[prefix.Length..];
        RecordTcText.Text = critical ? prefix + body : body;
    }

    private void BuildChannels()
    {
        if (_replay is null)
            return;
        var channels = ReplayModel.Channels(_replay);
        // The picker is rebuilt whenever the document changes — another input, a remote edit
        // — so it has to keep the channel the operator is on. Snapping back to A on every
        // rebuild would move the deck off channel B while they were working on it.
        var previous = _channel;
        var choices = channels.Select(channel => new ChannelChoice(channel.Index, channel.Label)).ToList();
        var keep = choices.FindIndex(choice => choice.Index == previous);
        ChannelBox.ItemsSource = choices;
        ChannelBox.DisplayMemberPath = nameof(ChannelChoice.Label);
        var index = keep >= 0 ? keep : 0;
        ChannelBox.SelectedIndex = index;
        _channel = choices.Count > 0 ? choices[index].Index : 0;
    }

    private void ChannelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChannelBox.SelectedItem is not ChannelChoice choice)
            return;
        if (_channel == choice.Index)
            return;
        _channel = choice.Index;
        // Each channel plays its own playlist, so the list on screen has to follow the
        // channel. Without this the deck kept showing — and adding to — the playlist of the
        // channel the operator had just left, which put channel B's clips on channel A's list
        // and left B with nothing to play.
        if (_replay is null)
            return;
        RefreshPlaylistChoices();
        RefreshPlaylist();
        RefreshStatus();
        RetargetMonitors();
    }

    /// <summary>
    /// One numbered button per camera, the way a replay controller labels its cameras:
    /// the picture of the selected one is the monitor above, so the strip stays a row of
    /// numbers instead of a row of expensive surfaces.
    /// </summary>
    private void BuildAngles()
    {
        if (_replay is null)
            return;
        AnglePanel.Children.Clear();
        foreach (var host in _angleHosts)
            host.ReleaseNative();
        _angleHosts.Clear();

        var angles = ReplayModel.Angles(_replay);
        if (angles.Count == 0)
        {
            AnglePanel.Children.Add(new TextBlock
            {
                Text = Loc.T("replay.noAngles"),
                Margin = new Thickness(8),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        var active = ReplayModel.ActiveAngle(_replay);
        var index = 0;
        foreach (var angle in angles)
        {
            index++;
            var selected = angle.Id == active;
            var button = new Button
            {
                Style = FindResource("AngleButton") as Style,
                Tag = angle.Id,
                // The number is what an operator calls the camera, so it stays the large
                // line; the name goes underneath it because hovering for a tooltip is not
                // something anyone does while a replay is running.
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock
                        {
                            Text = $"{index}",
                            HorizontalAlignment = HorizontalAlignment.Center,
                            FontWeight = selected ? FontWeights.Bold : FontWeights.Normal,
                        },
                        new TextBlock
                        {
                            Text = angle.Label,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            FontSize = 10,
                            Opacity = 0.75,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                        },
                    },
                },
                BorderThickness = new Thickness(selected ? 3 : 1),
                // WINUI: Brushes.LimeGreen is WPF-only; the colour is the same.
                BorderBrush = selected ? new SolidColorBrush(Colors.LimeGreen) : ThemeLookup.Brush("ButtonBorder")!,
            };
            // WINUI: WinUI has no ToolTip property; the attached ToolTipService carries it.
            ToolTipService.SetToolTip(button, $"{index}: {angle.Label}");
            button.Click += (sender, _) =>
            {
                if (sender is Button { Tag: uint id })
                    SelectAngle(id);
            };
            // Automation and tests address a camera by its angle, and a bare number is
            // ambiguous.
            AutomationProperties.SetAutomationId(button, $"AngleTile{angle.Id}");
            AutomationProperties.SetName(button, $"{index}: {angle.Label}");
            // The active angle was shown only as bold text and a green border, which says nothing
            // to a screen reader and nothing to a test. Selecting an angle is the deck's most-used
            // control, so it reports the state the way a set of exclusive choices should.
            AutomationProperties.SetItemStatus(button, selected ? "selected" : "");
            AutomationProperties.SetHelpText(
                button,
                selected ? Loc.T("replay.angleSelected") : Loc.T("replay.angleSelectHint"));
            AnglePanel.Children.Add(button);
        }
    }

    /// <summary>
    /// Records which angle the operator is watching. Event auto-add uses it, and
    /// the control layer refuses to guess.
    /// </summary>
    private void SelectAngle(uint angleId)
    {
        if (_replay is null || ReplayModel.ActiveAngle(_replay) == angleId)
            return;
        _replay["activeAngleId"] = angleId;
        _angleEdited = true;
        SaveDocument();
        BuildAngles();
    }

    private void RefreshEvents()
    {
        if (_replay is null)
            return;
        var fps = ReplayModel.Fps(_replay, _session);
        // The rows are rebuilt only when the document changed under us, and an edit made
        // here writes straight back, so the list is not replaced while it is being typed
        // into.
        var existing = EventList.ItemsSource as List<EventRow> ?? [];
        var rows = new List<EventRow>();
        foreach (var entry in ReplayModel.Events(_replay))
        {
            var previous = existing.FirstOrDefault(row => row.Id == entry.Id);
            var row = previous ?? new EventRow { Id = entry.Id };
            row.IsLoading = true;
            row.InFrame = entry.InFrame;
            row.OutFrame = entry.OutFrame;
            row.RecordingUuid = entry.RecordingUuid;
            row.InText = Stamp(entry.InFrame, entry.RecordingUuid);
            // A range whose end is still to come says so, rather than showing the start twice.
            row.OutText = entry.OutFrame > entry.InFrame
                ? Stamp(entry.OutFrame, entry.RecordingUuid)
                : Loc.T("replay.markOutOpen");
            row.DurationText = ReplayModel.Duration(entry.InFrame, entry.OutFrame, fps);
            row.Name = entry.Name;
            row.Protected = entry.Protected;
            row.TagsText = string.Join(", ", entry.Tags);
            row.IsLoading = false;
            if (previous is null)
                row.PropertyChanged += EventRow_Changed;
            rows.Add(row);
        }
        EventList.ItemsSource = rows;
        EventEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Writes an event's name or protection back to the document.</summary>
    private void EventRow_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not EventRow row || row.IsLoading || _replay is null)
            return;
        if (_replay["events"] is not JsonArray events)
            return;
        foreach (var item in events)
        {
            if (item is not JsonObject entry || entry["id"]?.GetValue<ulong>() != row.Id)
                continue;
            if (e.PropertyName == nameof(EventRow.Name))
                entry["name"] = row.Name.Trim();
            if (e.PropertyName == nameof(EventRow.Protected))
                entry["protected"] = row.Protected;
            if (e.PropertyName == nameof(EventRow.TagsText))
            {
                // Written as the document holds tags: a list of trimmed names, with the
                // blanks dropped so a stray comma does not create an empty tag.
                var tags = new JsonArray();
                foreach (var tag in row.TagsText.Split(','))
                {
                    var name = tag.Trim();
                    if (name.Length > 0 && !tags.Any(item => item?.GetValue<string>() == name))
                        tags.Add(name);
                }
                entry["tags"] = tags;
            }
            SaveDocument();
            return;
        }
    }

    /// <summary>Deletes the event the row belongs to.</summary>
    private void EventDeleteRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EventRow row })
            return;
        if (!DeleteEvent(row))
            return;
        SaveDocument();
        RefreshEvents();
        RefreshPlaylist();
    }

    /// <summary>
    /// Deletes an event, refusing a protected one.
    ///
    /// One path, because there were two: the row's button refused a protected event,
    /// and the Delete key removed it anyway — and did not record the deletion, so the
    /// merge put the event straight back with the next publish. A protected event is
    /// the operator saying "the recording must not overwrite this"; deleting it from a
    /// keypress is not that operator's decision to make.
    /// </summary>
    private bool DeleteEvent(EventRow row)
    {
        if (_replay is null)
            return false;
        if (row.Protected)
        {
            Warn(Loc.T("replay.eventProtected"));
            return false;
        }
        if (_replay["events"] is not JsonArray events)
            return false;
        for (var index = 0; index < events.Count; index++)
        {
            if (events[index] is JsonObject entry && entry["id"]?.GetValue<ulong>() == row.Id)
            {
                events.RemoveAt(index);
                // Told to the merge, or the next publish reads the document still holding
                // the event and treats it as one the window never meant to delete.
                _deletedEvents.Add(row.Id);
                return true;
            }
        }
        return false;
    }

    /// <summary>Cues the clip this event stands for: the newest clip of that recording.</summary>
    private void EventCue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EventRow row } || _replay is null)
            return;
        // The event is a range of the recording, not a playlist entry, so cue it where
        // it starts on the channel that is showing it.
        var target = (long)Math.Min(row.InFrame, long.MaxValue);
        if (Backend?.ReplayTransport(_channel, false, _speedMilli, target) != true)
        {
            Warn(Refusal(Loc.T("replay.cueRefused")));
            return;
        }
        // Cueing an event parks the picture on its first frame; it does not start playing,
        // and it is no longer the live edge. Only the edge half moves, so the play state the
        // transport was handed survives.
        _transport = ReplayTransportRules.LeaveEdge(_transport).Next;
        RefreshStatus();
    }

    private void RefreshPlaylist()
    {
        if (_replay is null)
            return;
        var fps = ReplayModel.Fps(_replay, _session);
        var angles = ReplayModel.Angles(_replay);
        // The rows are rebuilt only when the document changed under us; an edit made here
        // writes straight back, so the list is not replaced while it is being typed into.
        var existing = PlaylistList.ItemsSource as List<ClipRow> ?? [];
        var rows = new List<ClipRow>();
        foreach (var clip in ReplayModel.Clips(_replay, _playlistId))
        {
            var row = existing.FirstOrDefault(candidate => candidate.Uid == clip.Uid)
                ?? new ClipRow { Uid = clip.Uid, InFrame = clip.InFrame, OutFrame = clip.OutFrame, AngleId = clip.AngleId };
            ReplayClipRows.Fill(row, clip, angles, fps, Stamp, ClipIsExpired);
            if (existing.All(candidate => candidate.Uid != clip.Uid))
                row.PropertyChanged += ClipRow_Changed;
            rows.Add(row);
        }
        PlaylistList.ItemsSource = rows;
        PlaylistEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // The picker shows how many clips each playlist holds, so it is rebuilt with the
        // list: a count left over from before a delete is a lie about the project.
        RefreshPlaylistChoices();
    }

    /// <summary>Writes a clip edit back to the document, one field at a time.</summary>
    private void ClipRow_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not ClipRow row || row.IsLoading)
            return;
        if (FindClipJson(row.Uid) is not { } clip)
            return;
        // The cell names and the units it writes are a contract with the core, so the mapping
        // lives in ReplayClipEdit where it can be read on its own.
        if (ReplayClipEdit.Apply(clip, e.PropertyName, row))
            SaveDocument();
    }

    /// <summary>The clip object in the document, so a cell can write to it.</summary>
    private JsonObject? FindClipJson(string uid)
    {
        var playlist = _replay is null ? null : ReplayModel.Playlist(_replay, _playlistId);
        if (playlist?["clips"] is not JsonArray clips)
            return null;
        foreach (var item in clips)
        {
            if (item is JsonObject clip && clip["uid"]?.GetValue<string>() == uid)
                return clip;
        }
        return null;
    }


    private void ClipCueRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ClipRow row })
            return;
        if (Backend?.ReplayCue(_channel, row.Uid) != true)
        {
            Warn(Refusal(Loc.T("replay.cueRefused")));
            return;
        }
        RefreshStatus();
    }

    private void ClipDeleteRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ClipRow row })
            return;
        RemoveClip(row.Uid);
        RefreshPlaylist();
    }

    private void ClipTagRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ClipRow row })
            return;
        AddTagToClip(row.Uid);
    }

    /// <summary>
    /// Opens the tag editor for one clip. The row's button is what names the clip, so the
    /// operator does not have to select it first.
    /// </summary>
    private void AddTagToClip(string uid)
    {
        if (_replay is null)
            return;
        var clip = ReplayModel.Clips(_replay, _playlistId).FirstOrDefault(candidate => candidate.Uid == uid);
        if (clip is null)
            return;
        var tags = new List<string>(clip.Tags);
        _clipTags = new TagCheckPanel(ClipTagPanel, _session.ReplayTags, tags, this, () =>
        {
            WriteClipTags(uid, _clipTags?.Selected ?? []);
        });
        _clipTags.PromptAdd();
    }

    private string AngleLabel(uint angleId)
    {
        if (_replay is null)
            return angleId.ToString();
        foreach (var angle in ReplayModel.Angles(_replay))
        {
            if (angle.Id == angleId)
                return angle.Label;
        }
        return angleId == 0 ? "-" : angleId.ToString();
    }

    /// <summary>
    /// Reloads the document and the deck's repaint interval after Replay Setup applies.
    /// The deck otherwise keeps the snapshot it opened with, and the next edit here
    /// publishes that snapshot back over the settings.
    /// </summary>
    internal void ApplySessionSettings()
    {
        // WINUI: a WinUI window has no IsLoaded; the root element reports it.
        if (Content is not FrameworkElement root || !root.IsLoaded)
            return;
        var parsed = ReplayModel.Parse(_session);
        if (parsed is null)
            return;
        _replay = parsed;
        _angleEdited = false;
        _deletedEvents.Clear();
        _deletedClips.Clear();
        _lastJson = _session.ReplayJson;
        RefreshPlaylistChoices();
        BuildAngles();
        RefreshAngleGrid();
        RefreshEvents();
        RefreshPlaylist();
        RefreshDefaultTransition();
        RetargetMonitors();
        ApplyDeckPresentInterval();
    }

    private void ApplyDeckPresentInterval()
    {
        var interval = _session.Settings.ResolvedReplayPresentInterval();
        OutputMonitor.PresentInterval = interval;
        LiveMonitor.PresentInterval = interval;
        OutputMonitor.ApplyPresentInterval();
        LiveMonitor.ApplyPresentInterval();
        // The angle tiles present at the same rate, so a change here has to reach them too.
        foreach (var host in _angleHosts)
        {
            host.PresentInterval = interval;
            host.ApplyPresentInterval();
        }
    }

    private void SaveDocument()
    {
        if (_replay is null)
            return;
        // The channel has to name the playlist it plays. The mixer builds the transport's
        // running order from that name; a nameless channel has no next clip, so a cue
        // plays one clip and stops. Writing it down is what makes "play the playlist"
        // mean the whole list.
        ReplayModel.SetChannelPlaylist(_replay, _channel, _playlistId);
        try
        {
            if (App.IsRemote)
            {
                if (_main is { } main)
                {
                    main.RemoteMutate(
                        ReplayModel.DeckMutation(_replay, _angleEdited, _deletedEvents, _deletedClips),
                        Title);
                }
                return;
            }
            // The core applies the difference: what this window changed is written, an
            // event another writer added in the meantime is kept, and the two deletions
            // this window actually made are the only ones made. The host used to merge
            // those rules itself, and its copy drifted from the core's.
            var mutation = ReplayModel.DeckMutation(_replay, _angleEdited, _deletedEvents, _deletedClips);
            MutateLocal(mutation);
            _angleEdited = false;
            _deletedEvents.Clear();
            _deletedClips.Clear();
        }
        catch (Exception error)
        {
            // The core refused the edit, so it is not on air. Say which edit and why,
            // instead of leaving the window showing something the mixer never took.
            HostLog.WriteException(error);
            ApplySessionSettings();
        }
    }

    /// <summary>
    /// Applies one session mutation to the live document, then reads back what the core
    /// kept so the window shows the document rather than what it asked for.
    /// </summary>
    private void MutateLocal(string mutation)
    {
        SessionStore.MutateLocal(mutation);
        ApplySessionSettings();
    }

    private void MarkIn_Click(object sender, RoutedEventArgs e) => MarkIn();

    private void MarkOut_Click(object sender, RoutedEventArgs e) => MarkOut();

    /// <summary>
    /// Opens the recording settings. The deck is where an operator notices that
    /// storage or angles are missing, so the way in belongs here as well.
    /// </summary>
    private void ReplaySetup_Click(object sender, RoutedEventArgs e)
    {
        if (_main is { } main)
            main.OpenReplaySettings();
        else
            Warn(Loc.T("replay.openSetupUnavailable"));
    }

    private void CancelMark_Click(object sender, RoutedEventArgs e)
    {
        _inFrame = null;
        _outFrame = 0;
        _markOpen = false;
        InTcText.Text = "--:--:--:--";
        OutTcText.Text = "--:--:--:--";
        DurationTcText.Text = "--:--:--:--";
        MarkOutButton.IsEnabled = false;
    }

    private void MarkIn()
    {
        if (_replay is null)
            return;
        var remote = Backend?.IsRemote == true;
        var frame = Backend?.ReplayMarkIn();
        // Local mode returns the frame it marked. Nothing came back and the mark is
        // ours to keep, so there is no recorded timeline yet: say so instead of
        // opening a range that cannot be closed.
        if (frame is null && !remote)
        {
            Warn(Refusal(Loc.T("replay.markInFailed")));
            return;
        }
        // A mark that is still open is closed first: IN during a running replay is the
        // operator saying "that one, now the next", and dropping the previous range would
        // lose it. Closing it goes through MarkOut so the event is filled in and filed once.
        if (_markOpen && _inFrame is { } openIn && openIn != MarkUnknown)
            MarkOut();
        _inFrame = frame ?? MarkUnknown;
        _markOpen = true;
        SetLit(MarkInButton, true, Color.FromArgb(255, 0x7F, 0xD1, 0x4B));
        SetLit(CancelMarkButton, true, Color.FromArgb(255, 0xE0, 0x52, 0x52));
        // A new Mark In starts a new range: the old Mark Out no longer applies.
        _outFrame = 0;
        var fps = ReplayModel.Fps(_replay, _session);
        InTcText.Text = frame is { } value ? Stamp(value, TransportRecording()) : Loc.T("replay.markInRemote");
        OutTcText.Text = Loc.T("replay.markOutOpen");
        DurationTcText.Text = "--:--:--:--";
        MarkOutButton.IsEnabled = true;
        // The clip exists from this moment, with its end open, so it is already in the
        // playlist and can be cued while the action is still running.
        if (frame is { } startFrame)
            CreateOpenEvent(startFrame);
    }

    /// <summary>
    /// Files the clip a Mark In just opened, with the end still to come.
    ///
    /// The mixer's own event is created on Mark Out; this is the deck's row for it, so the
    /// playlist shows the highlight while it is being made. Mark Out fills the same event
    /// in rather than adding a second one — the two are matched by the in frame.
    /// </summary>
    private void CreateOpenEvent(ulong inFrame)
    {
        if (_replay is null || !ReplayModel.AutoAddToPlaylist(_replay))
            return;
        var angleId = ReplayModel.ActiveAngle(_replay);
        if (angleId == 0)
            return;
        var id = ReplayModel.ReserveEventId(_replay);
        var uuid = MixerNative.ReplayRecordingUuid() ?? "";
        var events = _replay["events"] as JsonArray ?? new JsonArray();
        events.Add(new JsonObject
        {
            ["id"] = id,
            ["recordingUuid"] = uuid,
            ["inFrame"] = inFrame,
            // 0 is "no end yet": the row shows an open range until Mark Out sets it.
            ["outFrame"] = 0UL,
            ["name"] = Loc.Format("replay.eventName", events.Count + 1),
            ["tags"] = new JsonArray(),
            ["protected"] = false,
        });
        _replay["events"] = events;
        _openEventId = id;
        // No playlist entry yet: a range without an end is in == out, and a zero-length clip
        // cannot be cued. Mark Out files it, which is the moment the operator has said what
        // the highlight is.
        SaveDocument();
        RefreshEvents();
    }

    /// <summary>
    /// Starts a clip a few seconds before the playhead, which is how most highlights are made
    /// during a break in play: the thing just happened, and the operator wants the run up to
    /// it rather than the frame they pressed on.
    ///
    /// The length comes from the box next to the button. The range is recorded through the same
    /// two marks as the IN and OUT buttons: seek back, mark in, come forward again, mark out.
    /// </summary>
    private void MarkLast_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null)
            return;
        var here = Backend?.ReplayChannelState(_channel)?.PositionFrame ?? 0UL;
        if (here == 0)
        {
            Warn(Refusal(Loc.T("replay.markInFailed")));
            return;
        }
        var fps = ReplayModel.Fps(_replay, _session);
        var back = (ulong)Math.Round(MarkLastSeconds() * ReplayModel.Rate(fps));
        var from = here > back ? here - back : 0;
        var playing = _transport.Playing;
        if (Backend?.ReplayTransport(_channel, false, _speedMilli, (long)Math.Min(from, long.MaxValue)) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        if (Backend?.ReplayMarkIn() is not { } start)
        {
            Warn(Refusal(Loc.T("replay.markInFailed")));
            return;
        }
        if (Backend?.ReplayTransport(_channel, false, _speedMilli, (long)Math.Min(here, long.MaxValue)) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        var name = Loc.Format("replay.eventName", ReplayModel.Events(_replay).Count + 1);
        if (Backend?.ReplayMarkOut(name, out var created) != true || created is not { } made)
        {
            Warn(Refusal(Loc.T("replay.markOutFailed")));
            return;
        }
        _inFrame = made.InFrame;
        _outFrame = made.OutFrame;
        _markOpen = false;
        MarkOutButton.IsEnabled = false;
        InTcText.Text = Stamp(made.InFrame, made.Uuid);
        OutTcText.Text = Stamp(made.OutFrame, made.Uuid);
        DurationTcText.Text = ReplayModel.Timecode(made.OutFrame - made.InFrame, fps);
        // The mixer made the event, so the deck files the clip for it here.
        FileMarkerClip(made.Uuid, made.InFrame, made.OutFrame);
        if (playing)
            Backend?.ReplayTransport(_channel, true, _speedMilli, -1);
        RefreshEvents();
        RefreshPlaylist();
        RefreshStatus();
    }

    /// <summary>The length <see cref="MarkLast_Click"/> takes, clamped to something usable.</summary>
    private double MarkLastSeconds()
    {
        if (!double.TryParse(MarkLastSecondsBox.Text, out var seconds) || !double.IsFinite(seconds))
            return 10;
        if (seconds < 0.5)
            return 0.5;
        return seconds > 600 ? 600 : seconds;
    }

    /// <summary>
    /// Files a finished range on the playlist, at the end or in timecode order as the operator
    /// chose. A show is usually built in the order it happened, but a highlight found late
    /// belongs where it occurred, not where it was noticed.
    /// </summary>
    private void FileMarkerClip(string uuid, ulong inFrame, ulong outFrame)
    {
        if (_replay is null || !ReplayModel.AutoAddToPlaylist(_replay))
            return;
        var angleId = ReplayModel.ActiveAngle(_replay);
        if (angleId == 0)
            return;
        var id = ReplayModel.ReserveEventId(_replay);
        var events = _replay["events"] as JsonArray ?? new JsonArray();
        events.Add(new JsonObject
        {
            ["id"] = id,
            ["recordingUuid"] = uuid,
            ["inFrame"] = inFrame,
            ["outFrame"] = outFrame,
            ["name"] = Loc.Format("replay.eventName", events.Count + 1),
            ["tags"] = new JsonArray(),
            ["protected"] = false,
        });
        _replay["events"] = events;
        ReplayModel.AppendClip(
            _replay,
            ReplayModel.EnsurePlaylist(_replay, _playlistId, _channel),
            id,
            uuid,
            inFrame,
            outFrame,
            angleId,
            ClipOrderByTimecode());
        SaveDocument();
    }

    /// <summary>Whether new clips slot into the playlist by timecode.</summary>
    private bool ClipOrderByTimecode() =>
        (ClipOrderBox.SelectedItem as ComboBoxItem)?.Tag as string == "Timecode";

    /// <summary>Whether a clip is filed at the end or in timecode order.</summary>
    private void ClipOrder_Changed(object sender, SelectionChangedEventArgs e)
    {
        // The choice is read when a clip is filed, so there is nothing to store.
    }

    /// <summary>
    /// Shows the range of the event the operator picked, so the readouts under the deck name
    /// the range the next command will act on.
    /// </summary>
    private void EventList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EventList.SelectedItem is not EventRow row || _replay is null)
            return;
        if (row.OutFrame <= row.InFrame)
            return;
        InTcText.Text = Stamp(row.InFrame, row.RecordingUuid);
        OutTcText.Text = Stamp(row.OutFrame, row.RecordingUuid);
        DurationTcText.Text = ReplayModel.Timecode(
            row.OutFrame - row.InFrame, ReplayModel.Fps(_replay, _session));
    }

    /// <summary>
    /// Plays the event that was double-clicked. An event is a range of the recording rather than
    /// a playlist entry, so it is cued where it starts and then started, which is what "play this
    /// one" means when the operator points at it.
    /// </summary>
    private void EventList_MouseDoubleClick(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (EventList.SelectedItem is not EventRow row || _replay is null)
            return;
        if (row.OutFrame <= row.InFrame)
        {
            Warn(Refusal(Loc.T("replay.markOutOpen")));
            return;
        }
        var target = (long)Math.Min(row.InFrame, long.MaxValue);
        if (Backend?.ReplayTransport(_channel, true, _speedMilli, target) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        // The transport now runs the recording from the event's first frame: the same two
        // things a cue does, in one press.
        _transport = ReplayTransportRules.PlayRecorded().Next;
        UpdatePlayButton();
        RefreshStatus();
        UpdatePlayhead();
        SyncRecordingSlider();
    }

    private void MarkOut()
    {
        if (_replay is null || !_markOpen)
            return;
        var name = Loc.Format("replay.eventName", ReplayModel.Events(_replay).Count + 1);
        if (Backend?.ReplayMarkOut(name, out var created) != true)
        {
            // The mark was refused, so the range is left open for another try. The
            // mixer's own reason is what the operator acts on ("the mark is empty:
            // nothing was recorded after Mark In" is a different problem from a
            // refused write).
            Warn(Refusal(Loc.T("replay.markOutFailed")));
            return;
        }
        if (created is not { } mark)
        {
            // Remote mode: the core created the event from its own mark, and this
            // host never sees the frames. The range is taken, so it closes here, and
            // the event arrives with the session document.
            _markOpen = false;
            MarkOutButton.IsEnabled = false;
            _inFrame = null;
            _outFrame = 0;
            InTcText.Text = "--:--:--:--";
            OutTcText.Text = "--:--:--:--";
            DurationTcText.Text = "--:--:--:--";
            return;
        }
        CreateEvent(mark.Uuid, mark.InFrame, mark.OutFrame, name);
        // Keep the range on screen after it is taken: the operator has to see what
        // was just cut, and the waveform and the step buttons use the same range.
        var fps = ReplayModel.Fps(_replay, _session);
        _inFrame = mark.InFrame;
        _outFrame = mark.OutFrame;
        InTcText.Text = Stamp(mark.InFrame, mark.Uuid);
        OutTcText.Text = Stamp(mark.OutFrame, mark.Uuid);
        DurationTcText.Text = ReplayModel.Duration(mark.InFrame, mark.OutFrame, fps);
        _markOpen = false;
        MarkOutButton.IsEnabled = false;
        RefreshEvents();
        RefreshPlaylist();
    }

    /// <summary>
    /// Shows a message over the state line for a few polls, so a command the core
    /// refused is not mistaken for one that worked.
    /// </summary>
    /// <summary>
    /// The wall-clock timecode of a frame in a recording, falling back to the time
    /// from the recording's start when the session does not know the clock. Events and
    /// clips carry their recording's id; the transport uses the on-air clip's.
    /// </summary>
    private string Stamp(ulong frame, string? uuid)
    {
        if (_replay is null)
            return ReplayModel.Timecode(frame, (60, 1));
        var fps = ReplayModel.Fps(_replay, _session);
        var start = ReplayModel.RecordingStart(_replay, uuid);
        return ReplayModel.Timestamp(start, frame, fps);
    }

    /// <summary>The recording the transport is on: the clip on air, else the recorder.</summary>
    private string? TransportRecording()
    {
        if (Backend?.ReplayChannelState(_channel) is { } state && state.OutFrame > 0 && _replay is not null)
        {
            var clip = ReplayModel.Clips(_replay, _playlistId)
                .FirstOrDefault(item => item.InFrame <= state.PositionFrame && item.OutFrame >= state.PositionFrame);
            if (clip is not null)
                return clip.RecordingUuid;
        }
        var uuid = MixerNative.ReplayRecordingUuid();
        return string.IsNullOrEmpty(uuid) ? null : uuid;
    }
    private void Warn(string message)
    {
        _notice = message;
        _noticeTicks = 10;
        StateText.Text = message;
    }

    /// <summary>
    /// Local mode keeps the event bookkeeping in the host. The shape written here
    /// matches <c>ReplayEventDto</c> and <c>ClipDto</c> exactly so the core reads
    /// it back unchanged.
    /// </summary>
    private void CreateEvent(string uuid, ulong inFrame, ulong outFrame, string name)
    {
        if (_replay is null)
            return;
        var events = _replay["events"] as JsonArray ?? new JsonArray();
        var id = ReplayModel.ReserveEventId(_replay);
        // Mark In already filed this range with no end; this is the same event, so its row is
        // filled in rather than a second one added beside it.
        var opened = _openEventId;
        _openEventId = null;
        var closed = false;
        if (opened is { } open)
        {
            foreach (var entry in events)
            {
                if (entry is not JsonObject item || (item["id"]?.GetValue<ulong>() ?? 0) != open)
                    continue;
                if ((item["inFrame"]?.GetValue<ulong>() ?? 0) != inFrame)
                    continue;
                item["outFrame"] = outFrame;
                item["recordingUuid"] = uuid;
                id = open;
                closed = true;
                break;
            }
        }
        if (!closed)
        {
            events.Add(new JsonObject
            {
                ["id"] = id,
                ["recordingUuid"] = uuid,
                ["inFrame"] = inFrame,
                ["outFrame"] = outFrame,
                ["name"] = name,
                ["tags"] = new JsonArray(),
                ["protected"] = false
            });
        }
        _replay["events"] = events;

        if (!ReplayModel.AutoAddToPlaylist(_replay))
        {
            SaveDocument();
            return;
        }
        var angleId = ReplayModel.ActiveAngle(_replay);
        if (angleId == 0)
        {
            // The document has no angles at all, so there is no camera to name. The
            // notice line says so; a modal box would block the deck.
            Warn(Loc.T("replay.needAngle"));
            SaveDocument();
            return;
        }
        ReplayModel.AppendClip(
            _replay,
            ReplayModel.EnsurePlaylist(_replay, _playlistId, _channel),
            id,
            uuid,
            inFrame,
            outFrame,
            angleId);
        SaveDocument();
    }

    /// <summary>
    /// Files an event that was marked with auto-add off onto the playlist that is
    /// open. The event list is the only place an event exists as a clip source, so
    /// without this an operator who turned auto-add off could never use an event.
    /// </summary>
    private void EventAddToPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EventRow row } || _replay is null)
            return;
        var eventInfo = ReplayModel.Events(_replay).FirstOrDefault(item => item.Id == row.Id);
        if (eventInfo is null)
            return;
        var angleId = ReplayModel.ActiveAngle(_replay);
        if (angleId == 0)
        {
            // Which camera the clip shows is the operator's call, exactly as it is
            // for auto-add: guessing would file the range against the wrong one.
            Warn(Loc.T("replay.needAngle"));
            return;
        }
        var uid = ReplayModel.AppendClip(
            _replay,
            _playlistId,
            eventInfo.Id,
            eventInfo.RecordingUuid,
            eventInfo.InFrame,
            eventInfo.OutFrame,
            angleId);
        if (uid is null)
        {
            Warn(Loc.T("replay.playlistMissing"));
            return;
        }
        SaveDocument();
        RefreshPlaylist();
        Warn(Loc.Format("replay.addedToPlaylist", string.IsNullOrWhiteSpace(eventInfo.Name) ? row.Name : eventInfo.Name));
    }

    private void EventDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null || EventList.SelectedItem is not EventRow row)
        {
            Warn(Loc.T("replay.needEvent"));
            return;
        }
        if (!DeleteEvent(row))
            return;
        SaveDocument();
        RefreshEvents();
        RefreshPlaylist();
    }

    private void EventList_DoubleClick(object sender, DoubleTappedRoutedEventArgs e) => AddSelectedEventToPlaylist();

    private void AddSelectedEventToPlaylist()
    {
        if (_replay is null || EventList.SelectedItem is not EventRow row)
            return;
        ReplayEventInfo? source = null;
        foreach (var entry in ReplayModel.Events(_replay))
        {
            if (entry.Id == row.Id)
                source = entry;
        }
        if (source is null)
            return;
        var playlistId = ReplayModel.EnsurePlaylist(_replay, _playlistId, _channel);
        var playlist = ReplayModel.Playlist(_replay, playlistId);
        if (playlist is null)
            return;
        var angleId = ReplayModel.ActiveAngle(_replay);
        if (angleId == 0)
        {
            // WINUI: WinUI has no MessageBox; HostMessage keeps the same native dialog.
            HostMessage.Show(this, Loc.T("replay.needAngle"), Title);
            return;
        }
        var clips = playlist["clips"] as JsonArray ?? new JsonArray();
        clips.Add(new JsonObject
        {
            // Adding the same event twice is allowed, so the second clip needs a uid
            // of its own: the uid is what a channel plays by.
            ["uid"] = ReplayModel.UniqueClipUid(_replay, source.Id),
            ["source"] = "Angle",
            ["angleId"] = angleId,
            ["recordingUuid"] = source.RecordingUuid,
            ["inFrame"] = source.InFrame,
            ["outFrame"] = source.OutFrame,
            ["speed"] = 1.0,
            ["gainDb"] = 0.0,
            ["transition"] = new JsonObject { ["kind"] = "Cut", ["timing"] = "Overwrap", ["durationFrames"] = 0U }
        });
        playlist["clips"] = clips;
        playlist["revision"] = (playlist["revision"]?.GetValue<ulong>() ?? 0) + 1;
        SaveDocument();
        RefreshPlaylist();
    }

    private void ClipCue_Click(object sender, RoutedEventArgs e) => CueSelectedClip();

    /// <summary>
    /// Default transition for clips added later. The value is stored on the
    /// playlist, and a new clip starts on it so the operator does not edit every
    /// clip by hand.
    /// </summary>
    private void DefaultTransition_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingTransition || _replay is null)
            return;
        var playlist = ReplayModel.Playlist(_replay, _playlistId);
        if (playlist is null)
            return;
        var kind = (DefaultKindBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Cut";
        // Choosing a dissolve has to open the frame box in the same gesture: leaving it
        // disabled until something else refreshes the deck hides the only control the
        // operator needs next.
        DefaultFramesBox.IsEnabled = kind != "Cut";
        if (!uint.TryParse(DefaultFramesBox.Text, out var frames))
            frames = 0;
        // A cut carries no duration, so the frame box is ignored for one.
        if (kind == "Cut")
            frames = 0;
        playlist["defaultTransition"] = new JsonObject
        {
            ["kind"] = kind,
            ["timing"] = (DefaultTimingBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Overwrap",
            ["durationFrames"] = frames
        };
        SaveDocument();
    }

    /// <summary>Shows the playlist's default transition in the editors.</summary>
    private void RefreshDefaultTransition()
    {
        var playlist = _replay is null ? null : ReplayModel.Playlist(_replay, _playlistId);
        var fallback = playlist?["defaultTransition"] as JsonObject;
        var kind = fallback?["kind"]?.GetValue<string>() ?? "Cut";
        var timing = fallback?["timing"]?.GetValue<string>() ?? "Overwrap";
        var frames = fallback?["durationFrames"]?.GetValue<uint>() ?? 0;
        // Selecting an item raises SelectionChanged, and that handler saves the
        // document. Filling the editors from the document is not an edit, so the
        // handler is held off while it happens.
        _loadingTransition = true;
        try
        {
            SelectTag(DefaultKindBox, kind);
            SelectTag(DefaultTimingBox, timing);
            DefaultFramesBox.Text = frames.ToString();
        }
        finally
        {
            _loadingTransition = false;
        }
        DefaultFramesBox.IsEnabled = kind != "Cut";
    }

    private IReadOnlyList<ReplayClipInfo> Clips() =>
        _replay is null ? [] : ReplayModel.Clips(_replay, _playlistId);

    /// <summary>
    /// Tag check boxes for the selected clip, with the session's replay catalog as
    /// the suggestion list.
    /// </summary>
    private void RefreshClipTags(string uid)
    {
        var tags = ClipTags(uid);
        _clipTags = new TagCheckPanel(ClipTagPanel, _session.ReplayTags, tags, this, () =>
        {
            if (PlaylistList.SelectedItem is ClipRow selected)
                WriteClipTags(selected.Uid, _clipTags?.Selected ?? []);
        });
    }

    private List<string> ClipTags(string uid)
    {
        if (_replay is null)
            return [];
        foreach (var clip in ReplayModel.Clips(_replay, _playlistId))
        {
            if (clip.Uid == uid)
                return [.. clip.Tags];
        }
        return [];
    }

    private void WriteClipTags(string uid, IReadOnlyList<string> tags)
    {
        if (_replay is null)
            return;
        var playlist = ReplayModel.Playlist(_replay, _playlistId);
        if (playlist?["clips"] is not JsonArray clips)
            return;
        foreach (var item in clips)
        {
            if (item is not JsonObject clip || (clip["uid"]?.GetValue<string>() ?? "") != uid)
                continue;
            // The same normalisation the row edit uses, so a tag added from the tag picker and
            // one typed into the row land identically in the document.
            clip["tags"] = ReplayClipEdit.Tags(string.Join(", ", tags));
        }
        SaveDocument();
        RefreshPlaylist();
    }

    private ReplayTransitionInfo? FindClip(string uid)
    {
        if (_replay is null)
            return null;
        foreach (var clip in ReplayModel.Clips(_replay, _playlistId))
        {
            if (clip.Uid == uid)
                return clip.Transition;
        }
        return null;
    }

    private static void SelectTag(ComboBox box, string tag)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (Equals(item.Tag, tag))
            {
                box.SelectedItem = item;
                return;
            }
        }
        if (box.Items.Count > 0)
            box.SelectedIndex = 0;
    }

    private static string ComboTag(ComboBox box, string fallback) =>
        (box.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

    private void CueSelectedClip()
    {
        if (PlaylistList.SelectedItem is not ClipRow row)
        {
            // A silent no-op reads as a broken button, so say what is missing.
            Warn(Loc.T("replay.needClip"));
            return;
        }
        if (Backend?.ReplayCue(_channel, row.Uid) != true)
            Warn(Refusal(Loc.T("replay.cueRefused")));
    }

    private void ClipRemove_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistList.SelectedItem is not ClipRow row)
        {
            Warn(Loc.T("replay.needClip"));
            return;
        }
        RemoveClip(row.Uid);
        RefreshPlaylist();
    }

    /// <summary>Removes one clip from the playlist the deck is showing.</summary>
    private void RemoveClip(string uid)
    {
        if (_replay is null)
            return;
        var playlist = ReplayModel.Playlist(_replay, _playlistId);
        if (playlist?["clips"] is not JsonArray clips)
            return;
        for (var index = clips.Count - 1; index >= 0; index--)
        {
            if (clips[index] is JsonObject clip && (clip["uid"]?.GetValue<string>() ?? "") == uid)
            {
                clips.RemoveAt(index);
                _deletedClips.Add(uid);
            }
        }
        playlist["revision"] = (playlist["revision"]?.GetValue<ulong>() ?? 0) + 1;
        // An animation step that cued this clip has nothing left to fire.
        ReplayCues.Clear(_session.Scenes, clipUid: uid);
        SaveDocument();
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null)
            return;
        // The deck may hold a document from before the last Apply, and the control
        // layer refuses a recording whose settings are missing. Read the current one
        // so the reason names what is actually missing.
        var current = ReplayModel.Parse(_session);
        if (current is null)
        {
            Warn(Loc.T("replay.missing"));
            return;
        }
        _replay = current;
        // A recorder without storage or angles writes nothing, so the reason is
        // named here instead of leaving the mixer's bare refusal on screen.
        if (!ReplayModel.Enabled(_replay)
            || ReplayModel.Storages(_replay).Count == 0
            || ReplayModel.Angles(_replay).Count == 0)
        {
            Warn(Loc.T("replay.needSetup"));
            return;
        }
        if (!App.IsRemote)
            MixerNative.ThrowIfFailed(MixerNative.ReplayConfigure(ReplayModel.Serialize(_replay)), "Replay configure");
        if (Backend?.ReplayRecord(true) != true)
        {
            Warn(Refusal(Loc.T("replay.recordRefused")));
            return;
        }
        // Link the recording the session is about to write: the id the clips will
        // carry is written down with the drive it went to, so playback and the deck
        // look it up instead of searching the drives for it.
        var uuid = MixerNative.ReplayRecordingUuid();
        var storage = ReplayModel.Storages(_replay).FirstOrDefault() ?? "";
        var format = _replay["format"] as JsonObject;
        if (ReplayModel.AddRecording(
                _replay,
                uuid,
                storage,
                ReplayModel.Angles(_replay).Select(angle => angle.Id).ToList(),
                format?["width"]?.GetValue<uint>() ?? 0,
                format?["height"]?.GetValue<uint>() ?? 0,
                format?["fpsNum"]?.GetValue<uint>() ?? 0,
                format?["fpsDen"]?.GetValue<uint>() ?? 0,
                0,
                MixerNative.ReplayStartedUnixMs()))
        {
            SaveDocument();
        }
    }

    private void RecordToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_recording == true)
        {
            StopRecording();
            return;
        }
        Record_Click(sender, e);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopRecording();

    /// <summary>
    /// Stops the recorder. Stopping one that is not running is not an error, so it stays
    /// quiet instead of reporting a refusal the operator cannot act on.
    /// </summary>
    private void StopRecording()
    {
        if (_recording != true)
            return;
        if (Backend?.ReplayRecord(false) != true)
            Warn(Refusal(Loc.T("replay.commandRefused")));
    }

    /// <summary>
    /// Plays the playlist from its head. The transport takes the next clip as each one
    /// ends, so one press plays the whole list with its transitions, and a clip added
    /// while it runs is picked up at the end.
    /// </summary>
    private void PlaylistPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null)
            return;
        var clips = ReplayModel.Clips(_replay, _playlistId);
        if (clips.Count == 0)
        {
            Warn(Loc.T("replay.playlistEmpty"));
            return;
        }
        // The running order comes from the document, so the channel has to be pointed at
        // the list on screen before the cue: a channel left on another playlist (or on
        // none) would play one clip and stop, which reads as "it did not play".
        if (ReplayModel.ChannelPlaylist(_replay, _channel) != _playlistId)
        {
            SaveDocument();
        }
        if (Backend?.ReplayCue(_channel, clips[0].Uid) != true)
        {
            Warn(Refusal(Loc.T("replay.cueRefused")));
            return;
        }
        if (_multiview)
            RefreshAngleGrid();
        if (Backend?.ReplayTransport(_channel, true, _speedMilli, -1) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        // Only once the mixer took it: a deck that says "playing" over a channel it failed
        // to start shows a Pause button that would do nothing.
        _transport = ReplayTransportRules.PlayRecorded().Next;
        UpdatePlayButton();
        RefreshStatus();
    }

    /// <summary>
    /// Switches the input picture between the selected angle and a multiview of every
    /// angle, the way the main window shows its sources at once.
    /// </summary>
    private void Multiview_Click(object sender, RoutedEventArgs e)
    {
        _multiview = !_multiview;
        // WINUI: WinUI's Visibility has no Hidden. The cell is star-sized and both children
        // fill it, so collapsing one keeps the row's height either way.
        AngleGridScroller.Visibility = _multiview ? Visibility.Visible : Visibility.Collapsed;
        LiveBox.Visibility = _multiview ? Visibility.Collapsed : Visibility.Visible;
        SetLit(MultiviewButton, _multiview, Color.FromArgb(255, 0x7F, 0xD1, 0x4B));
        if (_multiview)
        {
            RefreshAngleGrid();
            return;
        }
        // The live swapchain sat hidden behind the angle grid; rebuild the monitor so
        // the mixer presents into it again instead of leaving the last frame on screen.
        LiveMonitor.ReleaseNative();
        DispatcherQueue.TryEnqueue(() =>
        {
            RetargetMonitors();
            LiveMonitor.RefreshSize();
        });
    }

    /// <summary>
    /// One live tile per angle. Each tile is its own monitor on the angle's scene, which
    /// is the picture the recorder is taking; a click makes that angle the active one.
    ///
    /// The tiles are wider than 16:9 and shorter than a letterboxed picture, because a
    /// replay deck shows them above the event and playlist lists: a full-height picture
    /// per angle pushes those lists off the window, and the lists are what the operator
    /// works in. The picture is scaled to fit, so nothing is cropped.
    /// </summary>
    private void RefreshAngleGrid()
    {
        if (!_multiview || _replay is null)
            return;
        AngleGridPanel.Children.Clear();
        foreach (var host in _angleHosts)
            host.ReleaseNative();
        _angleHosts.Clear();
        if (Backend?.IsRemote == true)
        {
            AngleGridPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("replay.remoteAngles"),
                Margin = new Thickness(8),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        var angles = ReplayModel.Angles(_replay);
        // One scene holds every angle and one monitor watches it. A swapchain per tile cost a
        // present per tile per frame and exhausted Direct3D's surfaces at sixteen; the grid is
        // cheap to compose and the drawing for it already exists.
        ReplayMultiview.Apply(
            angles.Select(angle => angle.LiveSourceId).ToArray(),
            angles.Select(angle => angle.Label).ToArray());
        var grid = new VideoSurface
        {
            // A size up front, so the first layout has something to attach with: Loaded runs
            // before the canvas has measured its children, and an unattached surface is one the
            // deck never shows.
            Width = 640,
            Height = 360,
            Margin = new Thickness(0),
            PresentInterval = _session.Settings.ResolvedReplayPresentInterval(),
            // WINUI: the surface parents its child HWND to the window it lives in.
            OwnerWindow = this,
        };
        var monitorId = _session.NextMonitorId++;
        grid.Loaded += (_, _) => grid.RetargetMonitor(monitorId, ReplayMultiview.SceneId);
        _angleHosts.Add(grid);
        // Selecting an angle is a click on the grid: the tiles are drawn by the mixer and the
        // tally shows the active one, so the host only has to map a position back to an angle.
        var (columns, rows) = ReplayMultiview.GridFor(angles.Count);
        // WINUI: Brushes.Transparent is WPF-only; the colour is the same.
        var canvas = new Canvas { Background = new SolidColorBrush(Colors.Transparent) };
        canvas.Children.Add(grid);
        canvas.SizeChanged += (_, _) => LayoutGrid(canvas, grid);
        // The grid owns a child window, so the click arrives on the grid, not on the canvas
        // around it. It reports the position normalised to its own surface, which is the space
        // the layers were laid out in.
        grid.SurfaceClickedAt += (_, at) =>
        {
            var column = Math.Clamp((int)(at.X * columns), 0, columns - 1);
            var row = Math.Clamp((int)(at.Y * rows), 0, rows - 1);
            var index = (row * columns) + column;
            if (index >= 0 && index < angles.Count)
                SelectAngle(angles[index].Id);
        };
        AutomationProperties.SetAutomationId(grid, "AngleGridSurface");
        AngleGridPanel.Children.Add(canvas);
    }

    /// <summary>
    /// Sizes the grid surface to fit the panel without distorting it.
    /// </summary>
    /// <remarks>
    /// The scene is 16:9 and the panel is whatever the deck gives it, so the surface is fitted
    /// inside the panel rather than stretched to fill it. Stretching would distort every tile.
    /// </remarks>
    private static void LayoutGrid(Canvas canvas, VideoSurface grid)
    {
        if (canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0)
            return;
        var scale = Math.Min(canvas.ActualWidth / 1280.0, canvas.ActualHeight / 720.0);
        grid.Width = 1280.0 * scale;
        grid.Height = 720.0 * scale;
        Canvas.SetLeft(grid, (canvas.ActualWidth - grid.Width) / 2);
        Canvas.SetTop(grid, (canvas.ActualHeight - grid.Height) / 2);
    }

    /// <summary>
    /// Loops the playlist. The transport goes round again at the end instead of parking
    /// on the last frame; the button stays lit while it does.
    /// </summary>
    /// <summary>
    /// Keeps the last clip running into the recording past its out point, with the timecode
    /// climbing, instead of stopping on the cut.
    /// </summary>
    private void PlaylistHold_Click(object sender, RoutedEventArgs e)
    {
        var next = !_holdLast;
        if (Backend?.ReplayHoldLast(_channel, next) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        _holdLast = next;
        // Looping and holding answer the same question, and looping wins, so say which one
        // is actually going to happen rather than lighting a button that will not be obeyed.
        if (next && _looping)
            Warn(Loc.T("replay.holdIgnoredWhileLooping"));
        RefreshStatus();
    }

    private void PlaylistLoop_Click(object sender, RoutedEventArgs e)
    {
        _looping = !_looping;
        if (Backend?.ReplayLoop(_channel, _looping) != true)
        {
            _looping = false;
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        SetLit(PlaylistLoopButton, _looping, Color.FromArgb(255, 0x7F, 0xD1, 0x4B));
    }

    /// <summary>Stops the playlist where it is; the picture stays, so it can resume.</summary>
    private void PlaylistStop_Click(object sender, RoutedEventArgs e)
    {
        if (Backend?.ReplayTransport(_channel, false, _speedMilli, -1) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        // Stopped where it is. A stop parked on the live feed keeps the LIVE lamp lit: the
        // operator paused on the edge, they did not move anywhere.
        _transport = ReplayTransportRules.StopInPlace(_transport).Next;
        UpdatePlayButton();
        RefreshStatus();
    }

    private void Live_Click(object sender, RoutedEventArgs e) => Live();

    /// <summary>
    /// Jumps to the live edge of the recording and plays from there. The deck's LIVE
    /// button parks on the edge; this one goes there and starts, which is what an
    /// operator wants when they have been reviewing and the show has moved on.
    /// </summary>
    private void JumpLive_Click(object sender, RoutedEventArgs e)
    {
        if (Backend?.ReplayJumpToNow(_channel) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        // Play from the edge: the transport takes the recording on from now. The deck says
        // so too — a parked state here left the button reading "Play" over a running feed.
        if (Backend.ReplayTransport(_channel, true, _speedMilli, -1) != true)
        {
            Warn(Refusal(Loc.T("replay.commandRefused")));
            return;
        }
        _transport = ReplayTransportRules.JumpToLive().Next;
        UpdatePlayButton();
        UpdatePauseButton();
        if (_multiview)
            RefreshAngleGrid();
    }

    /// <summary>
    /// Moves the channel along the whole recording. The slider runs over the angle's
    /// range, so the left end is the first recorded frame and the right end the newest
    /// one; a drag seeks, and the transport keeps its play state.
    /// </summary>
    private void RecordingSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_sliderGuard || _replay is null)
            return;
        var range = Backend?.ReplayAngleRange(ActiveAngleId());
        if (range is not { } bounds || bounds.Last <= bounds.First)
            return;
        var span = (double)(bounds.Last - bounds.First);
        var frame = bounds.First + (ulong)Math.Round(span * e.NewValue / RecordingSlider.Maximum);
        var target = (long)Math.Min(frame, long.MaxValue);
        if (Backend?.ReplayTransport(_channel, _transport.Playing, _speedMilli, target) != true)
            return;
        // Off the edge, but the transport was handed the play state it already had and keeps it:
        // a drag while paused must not start the channel, and one while playing must not stop it.
        _transport = ReplayTransportRules.LeaveEdge(_transport).Next;
        _seekedFrame = frame;
        Waveform.PositionFrame = frame;
        UpdatePlayhead();
        if (_multiview)
            RefreshAngleGrid();
    }

    /// <summary>Puts the slider where the channel now is, without seeking.</summary>
    private void SyncRecordingSlider()
    {
        if (_replay is null)
            return;
        var range = Backend?.ReplayAngleRange(ActiveAngleId());
        if (range is not { } bounds || bounds.Last <= bounds.First)
        {
            _sliderGuard = true;
            RecordingSlider.Value = RecordingSlider.Maximum;
            _sliderGuard = false;
            return;
        }
        // The channel's own position while it plays; the operator's seek while it is paused.
        // Reading the channel's position unconditionally is what undid every paused seek.
        var live = Backend?.ReplayChannelState(_channel)?.PositionFrame ?? bounds.Last;
        var position = _transport.Playing || _seekedFrame is not { } seeked ? live : seeked;
        var span = (double)(bounds.Last - bounds.First);
        var value = position <= bounds.First
            ? 0.0
            : Math.Min(RecordingSlider.Maximum, RecordingSlider.Maximum * (position - bounds.First) / span);
        _sliderGuard = true;
        RecordingSlider.Value = value;
        _sliderGuard = false;
    }

    /// <summary>
    /// Parks the channel on the recording edge without starting it.
    ///
    /// This is the LIVE button: an operator reviewing what just happened presses it to get
    /// back to the newest frame, and expects to land there paused, ready to mark. Starting
    /// the feed is what JumpLive does, and the two are separate buttons for that reason.
    /// </summary>
    private void Live()
    {
        if (Backend?.ReplayJumpToNow(_channel) != true)
            Warn(Refusal(Loc.T("replay.commandRefused")));
        // Parked on the edge, not running: the live flag says where the picture came from,
        // the play state says whether it is advancing.
        _transport = ReplayTransportRules.ParkAtEdge().Next;
        UpdatePlayButton();
        if (_multiview)
            RefreshAngleGrid();
    }

    /// <summary>
    /// A clip whose frames are no longer in the open recording. A different
    /// recording, or a store that is not open, is a missing file rather than expiry.
    /// </summary>
    private bool ClipIsExpired(ReplayClipInfo clip)
    {
        var uuid = MixerNative.ReplayRecordingUuid();
        if (string.IsNullOrEmpty(uuid)
            || !string.Equals(clip.RecordingUuid, uuid, StringComparison.OrdinalIgnoreCase))
            return false;
        var range = Backend?.ReplayAngleRange(clip.AngleId);
        return range is { } bounds && clip.OutFrame < bounds.First;
    }

    /// <summary>
    /// The jog tile. The proxy is decoded into the tile; a missing proxy stays a
    /// label and the full-size picture is not decoded here.
    /// </summary>
    private FrameworkElement? TryProxyTile(uint angleId)
    {
        var frame = Backend?.ReplayChannelState(_channel)?.PositionFrame ?? 0UL;
        // Sized for the proxy the mixer produces; a store that pads its rows hands back a
        // stride of its own, which is reported below rather than assumed.
        var buffer = new byte[480 * 270 * 2];
        uint width;
        uint height;
        uint sourceStride;
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                if (MixerNative.ReplayCopyProxy(
                        angleId, frame, ptr, (nuint)buffer.Length, &width, &height, &sourceStride) == 0)
                    return null;
            }
        }
        if (width == 0 || height == 0 || sourceStride < (ulong)width * 2)
            return null;
        // The picture has to fit the buffer we handed the mixer, and its whole length has to
        // fit an int before a span can name it. Both are checked as 64-bit so the
        // multiplication cannot wrap on the way to the comparison.
        var sourceLength = (ulong)sourceStride * height;
        if (sourceLength > (ulong)buffer.Length || sourceLength > int.MaxValue)
            return null;
        var bitmap = new WriteableBitmap((int)width, (int)height);
        // WINUI: WinUI's WriteableBitmap has no BackBuffer/Lock; the converted pixels are
        // written into its PixelBuffer, and the stride is the one BGRA implies.
        using var pixels = bitmap.PixelBuffer.AsStream();
        var stride = (int)width * 4;
        var destination = new byte[stride * (int)height];
        // The source's own stride, so a padded store does not slide the tile.
        if (!ReplayUyvy.ToBgra(
                buffer.AsSpan(0, (int)sourceLength),
                (int)width, (int)height, destination, stride, (int)sourceStride))
            return null;
        pixels.Write(destination, 0, destination.Length);
        bitmap.Invalidate();
        return new Image
        {
            Source = bitmap,
            Width = AngleTileWidth,
            Height = AngleTileHeight,
            Margin = new Thickness(4),
            Stretch = Stretch.Uniform
        };
    }

    private void Play_Click(object sender, RoutedEventArgs e) => TogglePlay();

    /// <summary>Starts or pauses the channel, from the button or the space bar.</summary>
    private void TogglePlay()
    {
        var action = ReplayTransportRules.Toggle(_transport);
        if (Backend?.ReplayTransport(_channel, action.Playing, _speedMilli, action.SeekFrame) == true)
        {
            _transport = action.Next;
        }
        else
        {
            // The channel never started, so the button must not say "Pause".
            Warn(Refusal(Loc.T("replay.playRefused")));
        }
        UpdatePlayButton();
    }

    /// <summary>
    /// The mixer's own reason for a refusal when it has one, so the operator reads
    /// what happened instead of a generic sentence.
    /// </summary>
    private static string Refusal(string fallback)
    {
        var detail = App.IsRemote ? "" : MixerNative.LastErrorText();
        return string.IsNullOrWhiteSpace(detail) ? fallback : $"{fallback}  {detail}";
    }

    private void StepBack_Click(object sender, RoutedEventArgs e) => Step(-1);

    private void StepForward_Click(object sender, RoutedEventArgs e) => Step(1);

    /// <summary>
    /// Marks In on the frame the operator pointed at in the waveform.
    ///
    /// The deck's Mark In takes the live edge, which is right when the operator is
    /// watching for the moment to happen. This is the other way round: the recording is
    /// already there, the waveform shows where the quiet gap is, and the operator points
    /// at it. Both marks are kept as ordinary frames on the recording, so an event made
    /// this way is the same event as one taken live.
    /// </summary>
    private void OnWaveformMarkIn(ulong frame)
    {
        if (_replay is null || Backend?.IsRemote == true)
            return;
        _inFrame = frame;
        _outFrame = 0;
        _markOpen = true;
        SetLit(MarkInButton, true, Color.FromArgb(255, 0x7F, 0xD1, 0x4B));
        SetLit(CancelMarkButton, true, Color.FromArgb(255, 0xE0, 0x52, 0x52));
        var fps = ReplayModel.Fps(_replay, _session);
        InTcText.Text = Stamp(frame, TransportRecording());
        OutTcText.Text = "--:--:--:--";
        DurationTcText.Text = "--:--:--:--";
        MarkOutButton.IsEnabled = true;
        // The playhead follows the mark, so the picture shows the frame being cut on.
        Backend?.ReplayTransport(_channel, _transport.Playing, _speedMilli, (long)Math.Min(frame, long.MaxValue));
        Waveform.PositionFrame = frame;
        Waveform.InFrame = frame;
        if (_multiview)
            RefreshAngleGrid();
    }

    /// <summary>
    /// Marks Out on the frame the operator pointed at, and files the event. Unlike the
    /// Mark Out button this does not ask the mixer for its live edge: the range is the
    /// one the operator selected. The mixer refuses a range whose frames are not on the
    /// recording, so an empty or expired range is reported rather than filed.
    /// </summary>
    private void OnWaveformMarkOut(ulong frame)
    {
        if (_replay is null || Backend?.IsRemote == true || !_markOpen)
            return;
        if (frame <= _inFrame)
        {
            Warn(Loc.T("replay.markOutBeforeIn"));
            return;
        }
        if (Backend?.ReplayTransport(_channel, _transport.Playing, _speedMilli, (long)Math.Min(frame, long.MaxValue)) != true)
        {
            Warn(Refusal(Loc.T("replay.markOutFailed")));
            return;
        }
        var name = Loc.Format("replay.eventName", ReplayModel.Events(_replay).Count + 1);
        var markIn = _inFrame ?? MarkUnknown;
        CreateEvent(TransportRecording() ?? string.Empty, markIn, frame, name);
        _outFrame = frame;
        _markOpen = false;
        SetLit(MarkInButton, false, Colors.Transparent);
        SetLit(CancelMarkButton, false, Colors.Transparent);
        var fps = ReplayModel.Fps(_replay, _session);
        OutTcText.Text = Stamp(frame, TransportRecording());
        DurationTcText.Text = ReplayModel.Timecode(frame - markIn, fps);
        MarkOutButton.IsEnabled = false;
        Waveform.OutFrame = frame;
        Waveform.HasOut = true;
        RefreshEvents();
        RefreshPlaylist();
    }

    /// <summary>
    /// Seeks the channel to the frame under the pointer. A drag emits one call per mouse
    /// move, and the mixer only needs the latest, so it is throttled to about one per
    /// frame.
    /// </summary>
    private void OnWaveformSeek(ulong frame)
    {
        var now = Environment.TickCount64;
        if (now - _lastSeekAt < 16)
            return;
        _lastSeekAt = now;
        var target = (long)Math.Min(frame, long.MaxValue);
        if (Backend?.ReplayTransport(_channel, _transport.Playing, _speedMilli, target) != true)
            return;
        // Off the edge; the play state the transport was handed is the one it keeps.
        _transport = ReplayTransportRules.LeaveEdge(_transport).Next;
        Waveform.PositionFrame = frame;
        if (_multiview)
            RefreshAngleGrid();
    }

    /// <summary>
    /// Measures the machine and says how many angles it can record. The measurement encodes
    /// frames and writes a scratch file, so it runs off the UI thread; the deck keeps
    /// playing underneath.
    /// </summary>
    private async void Capacity_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null)
            return;
        CapacityButton.IsEnabled = false;
        CapacityText.Text = Loc.T("replay.capacityRunning");
        try
        {
            var storage = (_replay["storage"] as System.Text.Json.Nodes.JsonArray)?
                .FirstOrDefault()?["path"]?.GetValue<string>() ?? "";
            var width = _replay["format"]?["width"]?.GetValue<uint>() ?? 1920;
            var height = _replay["format"]?["height"]?.GetValue<uint>() ?? 1080;
            var backend = Backend;
            var measured = backend is null
                ? null
                : await Task.Run(() => backend.BenchmarkCapacity(storage, width, height));
            if (string.IsNullOrWhiteSpace(measured))
            {
                CapacityText.Text = Loc.T("replay.capacityFailed");
                return;
            }
            var root = System.Text.Json.Nodes.JsonNode.Parse(measured)?.AsObject();
            double Number(string name) => root?[name]?.GetValue<double>() ?? 0;
            var gpu = Number("encodeFps");
            var cpu = Number("encodeFpsCpu");
            var faster = gpu >= cpu ? "GPU" : "CPU";
            var ratio = cpu > 0 && gpu > 0
                ? Loc.Format("replay.capacityResultCpu", Math.Max(gpu, cpu) / Math.Min(gpu, cpu), faster)
                : "";
            var readback = Number("readbackMbS");
            var cpuAngles = (int)Number("anglesAt60Cpu");
            CapacityText.Text = string.Format(
                Loc.T("replay.capacityResult"),
                gpu,
                Number("diskWriteMbS"),
                Number("diskReadMbS"),
                (int)Number("anglesAt60"),
                Number("totalFps"),
                cpu)
                + string.Format(Loc.T("replay.capacityReadback"), readback, cpuAngles)
                + (ratio.Length > 0 ? "　" + ratio : "");
        }
        catch (Exception error)
        {
            HostLog.Write("ERROR", $"capacity bench: {error}");
            CapacityText.Text = Loc.T("replay.capacityFailed");
        }
        finally
        {
            CapacityButton.IsEnabled = true;
        }
    }
    private void Step(int delta)
    {
        // The mixer owns the position, so it does the step. Doing it here needed a local
        // mark and jumped to it, which is not what the buttons say they do.
        if (Backend?.ReplayStep(_channel, delta) == true)
        {
            _transport = ReplayTransportRules.Stop().Next;
            UpdatePlayButton();
            return;
        }
        if (!HasLocalInFrame)
        {
            Warn(Loc.T("replay.stepNeedsLocalMark"));
            return;
        }
        SeekMarked(delta);
    }

    /// <summary>
    /// Moves the channel by `delta` frames from Mark In, stopping at Mark Out when
    /// one was taken. The mixer clamps a seek to the clip on its own, so this only
    /// keeps the operator inside the mark they made.
    /// </summary>
    private void SeekMarked(long delta)
    {
        var low = (long)_inFrame!.Value;
        var high = _outFrame > (ulong)low ? (long)_outFrame : long.MaxValue;
        var target = Math.Clamp(low + delta, 0, high);
        if (Backend?.ReplayTransport(_channel, false, _speedMilli, target) != true)
            Warn(Loc.T("replay.commandRefused"));
        _transport = ReplayTransportRules.Stop().Next;

        UpdatePlayButton();
        if (_multiview)
            RefreshAngleGrid();
    }

    private void Speed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var milli))
            return;
        _speedMilli = milli;
        if (Backend?.ReplayTransport(_channel, _transport.Playing, _speedMilli, -1) != true)
            Warn(Loc.T("replay.commandRefused"));
        RefreshSpeedButtons();
    }

    /// <summary>
    /// Marks the speed the deck is playing at, the way a replay controller lights the
    /// button it is on. The state comes from the channel, so a speed set from another
    /// host shows up here too.
    /// </summary>
    private void RefreshSpeedButtons()
    {
        foreach (var (button, milli) in new[]
                 {
                     (Speed25Button, ReplayTransportMath.Speeds[0]),
                     (Speed50Button, ReplayTransportMath.Speeds[1]),
                     (Speed75Button, ReplayTransportMath.Speeds[2]),
                     (Speed100Button, ReplayTransportMath.Speeds[3]),
                 })
        {
            var active = milli == _speedMilli;
            button.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            button.BorderThickness = new Thickness(active ? 2 : 1);
            // WINUI: Brushes.LimeGreen and FindResource are WPF-only; the colour and the key
            // are the same.
            button.BorderBrush = active ? new SolidColorBrush(Colors.LimeGreen) : ThemeLookup.Brush("ButtonBorder")!;
        }
    }

    private void JogSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!HasLocalInFrame)
        {
            Warn(Loc.T("replay.stepNeedsLocalMark"));
            return;
        }
        var frames = (long)Math.Round(e.NewValue);
        if (frames == 0)
            return;
        SeekMarked(frames);
    }

    /// <summary>
    /// Steps and jogging need the actual mark frame, which only the local mixer
    /// hands back. The remote core keeps it and ignores a seek it cannot place.
    /// </summary>
    private bool HasLocalInFrame => _inFrame is { } value && value != MarkUnknown;

    private ulong _fpsFrames;
    private long _fpsTicks;

    /// <summary>
    /// Master frame rate from the mixer's composed-frame counter. The rate is measured
    /// over the tick, so it reads what the mixer is doing rather than what was asked for.
    /// </summary>
    private void UpdateFps(ulong frames)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_fpsTicks == 0 || _fpsFrames == 0)
        {
            _fpsFrames = frames;
            _fpsTicks = now;
            return;
        }
        var seconds = (now - _fpsTicks) / (double)System.Diagnostics.Stopwatch.Frequency;
        if (seconds < 1.0)
            return;
        var delta = frames >= _fpsFrames ? frames - _fpsFrames : 0;
        FpsText.Text = Loc.Format("replay.masterFps", delta / seconds);
        _fpsFrames = frames;
        _fpsTicks = now;
    }

    /// <summary>
    /// Lights a control that is in a state, the way a controller's buttons light: the
    /// record button while it records, the mark button while a mark is open. A deck that
    /// only changes a word elsewhere leaves the operator guessing.
    /// </summary>
    private static void SetLit(Control control, bool lit, Color on)
    {
        control.BorderThickness = new Thickness(lit ? 2 : 1);
        // WINUI: FindResource has no WinUI equivalent; ThemeLookup reads the same dictionary.
        control.BorderBrush = lit ? new SolidColorBrush(on) : ThemeLookup.Brush("ButtonBorder")!;
        control.FontWeight = lit ? FontWeights.Bold : FontWeights.Normal;
    }

    private void UpdatePlayButton()
    {
        PlayButton.Content = Loc.T(_transport.Playing ? "replay.pause" : "replay.play");
        // WINUI: WinUI has no ToolTip property; the attached ToolTipService carries it.
        ToolTipService.SetToolTip(PlayButton, Loc.T(_transport.Playing ? "replay.pauseHint" : "replay.playHint"));
        RefreshSpeedButtons();
    }

    /// <summary>
    /// A style from the deck's own dictionary.
    /// WINUI: a WinUI window has neither <c>Resources</c> nor <c>FindResource</c>, so the
    /// deck's styles live on the root panel and are looked up through the content.
    /// </summary>
    private object? FindResource(string key) =>
        Content is FrameworkElement root && root.Resources.TryGetValue(key, out var value)
            ? value
            : ThemeLookup.Resource(key);

}