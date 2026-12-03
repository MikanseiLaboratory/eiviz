using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Dialogs;

/// <summary>
/// Replay Setup.
///
/// Every list is edited in place: an angle's name, source, record mode, audio and
/// drive are cells of its own row, and a drive's path is a text box in its row. There
/// is no "select something, then use the controls somewhere else", because an operator
/// setting up four cameras should not have to hold a selection in their head while
/// they change a dropdown.
/// </summary>
public partial class ReplaySettingsWindow : Window, IModalDialog
{
    // The live document: App.ReplaceDocument swaps the Session object whenever the mixer reports a change, so a window that keeps the instance it was opened with writes its edits back into an outdated copy.
    private Session _session => ((App)Application.Current).Session;
    private readonly ObservableCollection<AngleRow> _angles = [];
    private readonly ObservableCollection<StorageRow> _storages = [];
    /// <summary>WINUI: a WinUI window has no <c>Owner</c>, so the caller hands its owner over.</summary>
    private readonly Window? _owner;
    private JsonObject? _replay;
    private bool _hasLimits;
    private uint _angleLimit;
    private uint _channelLimit;
    /// <summary>Set once something is edited: closing without applying asks first.</summary>
    private bool _dirty;
    /// <summary>Clips this window deleted at an angle row, by uid.</summary>
    private readonly HashSet<string> _deletedClips = [];

    /// <summary>WPF's <c>DialogResult</c>; Replay Setup is opened modeless, so it stays null.</summary>
    public bool? Result { get; set; }

    public ReplaySettingsWindow(Session session, Window? owner = null)
    {
        InitializeComponent();
        HostWindows.Init(this);
        _owner = owner;
        HostWindows.SetOwner(this, owner);
        // WINUI: Width/Height/MinWidth/MinHeight came from the WPF window; WinUI has no minimum size.
        HostWindows.SetClientSize(this, 1140, 820);
        // WINUI: the title was a binding in the WPF window, and Window.Title cannot be bound.
        Title = Loc.T("replay.setupTitle");
        HostWindows.CenterOnOwner(this, owner);
        // WINUI: WinUI windows have no OnClosing override; AppWindow.Closing asks the same question.
        AppWindow.Closing += OnClosing;

        RetentionBox.Items.Add(new ComboBoxItem { Content = Loc.T("replay.retentionStop"), Tag = "StopWhenFull" });
        RetentionBox.Items.Add(new ComboBoxItem { Content = Loc.T("replay.retentionOverwrite"), Tag = "Overwrite" });
        RetentionBox.Items.Add(new ComboBoxItem { Content = Loc.T("replay.retentionProtect"), Tag = "OverwriteUnprotected" });
        RetentionBox.SelectedIndex = 0;
        // The deck's own refresh interval: zero follows the project's setting.
        DeckPresentBox.Items.Add(new ComboBoxItem { Content = Loc.T("replay.deckRefreshFollow"), Tag = "0" });
        foreach (var frames in new[] { 1u, 2u, 3u, 4u, 6u, 8u })
            DeckPresentBox.Items.Add(new ComboBoxItem { Content = Loc.Format("replay.deckRefreshEvery", frames), Tag = frames.ToString() });
        DeckPresentBox.SelectedIndex = 0;
        // Any edit marks the window dirty; the numbers are checked on Apply, where the
        // operator can see the whole row that is wrong.
        QueueBox.TextChanged += MarkDirty;
        BufferBox.TextChanged += MarkDirty;
        ReserveBox.TextChanged += MarkDirty;
        SegmentFramesBox.TextChanged += MarkDirty;
        ProfileBox.SelectionChanged += MarkDirty;
        OverflowBox.SelectionChanged += MarkDirty;
        RetentionBox.SelectionChanged += MarkDirty;
        DeckPresentBox.SelectionChanged += MarkDirty;
        AutoAddBox.Click += MarkDirty;
        DecodeAheadBox.Click += MarkDirty;
        ProfilingBox.Click += MarkDirty;
        WarnBox.TextChanged += MarkDirty;
        AlertBox.TextChanged += MarkDirty;
        CriticalBox.TextChanged += MarkDirty;
        Load();
    }

    private void MarkDirty(object sender, RoutedEventArgs e) => _dirty = true;

    private void MarkDirty(object sender, TextChangedEventArgs e) => _dirty = true;

    private void MarkDirty(object sender, SelectionChangedEventArgs e) => _dirty = true;

    private void Load()
    {
        _replay = ReplayModel.Parse(_session);
        if (_replay is null)
        {
            PlanText.Text = Loc.T("replay.missing");
            ApplyButton.IsEnabled = false;
            return;
        }
        _storages.Clear();
        if (_replay["storage"] is JsonArray storage)
        {
            foreach (var item in storage)
            {
                if (item is JsonObject entry)
                {
                    var row = new StorageRow { Path = entry["path"]?.GetValue<string>() ?? "" };
                    row.PropertyChanged += StorageRow_Changed;
                    _storages.Add(row);
                }
            }
        }
        SelectTag(ProfileBox, _replay["format"]?["profile"]?.GetValue<string>() ?? "Sq");
        var buffering = _replay["buffering"] as JsonObject;
        QueueBox.Text = (buffering?["encodeQueueFrames"]?.GetValue<uint>() ?? 6).ToString();
        BufferBox.Text = (buffering?["writeBufferMb"]?.GetValue<uint>() ?? 512).ToString();
        ReserveBox.Text = (buffering?["reserveMb"]?.GetValue<uint>() ?? 2048).ToString();
        SelectTag(OverflowBox, buffering?["overflowPolicy"]?.GetValue<string>() ?? "DropFrames");
        SelectTag(RetentionBox, _replay["retention"]?.GetValue<string>() ?? "StopWhenFull");
        SelectTag(DeckPresentBox, _session.Settings.ReplayPresentInterval.ToString());
        AutoAddBox.IsChecked = ReplayModel.AutoAddToPlaylist(_replay);
        DecodeAheadBox.IsChecked = ReplayModel.DecodeAhead(_replay);
        ProfilingBox.IsChecked = ReplayModel.Profiling(_replay);
        var warnings = _replay["warnings"] as JsonObject;
        WarnBox.Text = (warnings?["remainingWarnSecs"]?.GetValue<uint>() ?? 600).ToString();
        AlertBox.Text = (warnings?["remainingAlertSecs"]?.GetValue<uint>() ?? 300).ToString();
        CriticalBox.Text = (warnings?["remainingCriticalSecs"]?.GetValue<uint>() ?? 60).ToString();
        SegmentFramesBox.Text = (_replay["format"]?["segmentFrames"]?.GetValue<uint>() ?? 120).ToString();

        // Which drive each angle records to is read from the drives the document lists.
        var driveOf = new Dictionary<uint, int>();
        if (_replay["storage"] is JsonArray drives)
        {
            for (var index = 0; index < drives.Count; index++)
            {
                if (drives[index] is not JsonObject entry || entry["angleIds"] is not JsonArray ids)
                    continue;
                foreach (var id in ids)
                {
                    if (id is not null)
                        driveOf[id.GetValue<uint>()] = index;
                }
            }
        }
        _angles.Clear();
        _deletedClips.Clear();
        foreach (var angle in ReplayModel.Angles(_replay))
        {
            var row = new AngleRow
            {
                Id = angle.Id,
                Name = angle.Label,
                SourceKind = angle.Source,
                SourceId = angle.Source == "Input" ? angle.InputId : angle.SceneId,
                Encoder = angle.Encoder,
                AudioUnitId = angle.AudioUnitId,
                AudioMode = angle.Audio,
                DriveIndex = driveOf.TryGetValue(angle.Id, out var index) ? index : -1,
            };
            // The dropdowns are filled before the row reaches the list: a ComboBox reads
            // its selection when its container is created, and a list that is empty at
            // that moment leaves the cell looking unset.
            FillOptions(row);
            row.PropertyChanged += AngleRow_Changed;
            _angles.Add(row);
        }

        AngleList.ItemsSource = _angles;
        StorageList.ItemsSource = _storages;
        RefreshOptions();
        RefreshStorages();
        RefreshFormatText();
        RefreshPlan();
        _dirty = false;
    }

    /// <summary>Fills every dropdown one row shows.</summary>
    private void FillOptions(AngleRow row)
    {
        row.KindOptions =
        [
            new("Scene", Loc.T("replay.sourceScene")),
            new("Input", Loc.T("replay.sourceInput")),
        ];
        row.AudioOptions = AudioOptions();
        row.DriveOptions = DriveOptions();
        row.SourceOptions = SourceOptions(row.SourceKind);
        row.EncoderOptions =
        [
            new("Gpu", Loc.T("replay.encoderGpu")),
            new("Cpu", Loc.T("replay.encoderCpu")),
        ];
        row.EncoderOption = row.EncoderOptions.FirstOrDefault(option => option.Value == row.Encoder) ?? row.EncoderOptions[0];
    }

    /// <summary>
    /// Fills every dropdown a row shows. The source and mode lists depend on the kind
    /// and the source, so they are rebuilt whenever those change.
    /// </summary>
    private void RefreshOptions()
    {
        foreach (var row in _angles)
        {
            FillOptions(row);
            row.NotifyOptions();
        }
    }

    private IReadOnlyList<Option<ulong>> AudioOptions() =>
    [
        new(0UL, Loc.T("replay.audioSilent")),
        new(AngleRow.SourceAudioValue, Loc.T("replay.audioSource")),
        .. _session.Units.Select(unit => new Option<ulong>(unit.Id, unit.Name)),
    ];

    /// <summary>
    /// Drives an angle can record to. "No drive" is a real entry: it shows the state
    /// instead of pretending the first drive was chosen.
    /// </summary>
    private IReadOnlyList<Option<int>> DriveOptions() =>
    [
        new(-1, Loc.T("replay.driveUnassigned")),
        .. _storages.Select((storage, index) =>
            new Option<int>(index, $"{index + 1}: {(string.IsNullOrWhiteSpace(storage.Path) ? Loc.T("replay.driveUnset") : storage.Path)}")),
    ];

    /// <summary>Scenes, or the inputs that have a picture: a Replay channel is not a camera.</summary>
    private IReadOnlyList<Option<ulong>> SourceOptions(string kind) =>
        kind == "Input"
            ? [.. _session.Inputs
                .Where(input => input.Kind != InputKind.Replay && input.Kind != InputKind.Audio)
                .Select(input => new Option<ulong>(input.Id, input.Name))]
            : [.. _session.Scenes.Select(scene => new Option<ulong>(scene.Id, scene.Name))];

    private void AngleRow_Changed(object? sender, PropertyChangedEventArgs e)
    {
        _dirty = true;
        if (sender is not AngleRow row)
            return;
        if (e.PropertyName is nameof(AngleRow.SourceKind) or nameof(AngleRow.SourceId))
        {
            row.SourceOptions = SourceOptions(row.SourceKind);
                row.NotifyOptions();
        }
        if (e.PropertyName is nameof(AngleRow.DriveIndex) or nameof(AngleRow.Name))
            RefreshStorages();
    }

    private void StorageRow_Changed(object? sender, PropertyChangedEventArgs e)
    {
        _dirty = true;
        if (e.PropertyName == nameof(StorageRow.Path))
        {
            // The drive names travel in the angle cells, so a rename has to reach them.
            foreach (var row in _angles)
                row.DriveOptions = DriveOptions();
            foreach (var row in _angles)
                row.NotifyOptions();
        }
    }

    /// <summary>Recomputes what each drive holds and how much room it has.</summary>
    private void RefreshStorages()
    {
        for (var index = 0; index < _storages.Count; index++)
        {
            var names = _angles
                .Where(angle => angle.DriveIndex == index)
                .Select(angle => string.IsNullOrWhiteSpace(angle.Name) ? $"#{angle.Id}" : angle.Name);
            _storages[index].Angles = string.Join(", ", names);
        }
        RefreshFreeSpace();
    }

    /// <summary>
    /// Free space and how long the current settings would record there, per drive. The
    /// mixer answers for a path; a path it cannot reach says so rather than showing a
    /// zero the operator would read as "full".
    /// </summary>
    private void RefreshFreeSpace()
    {
        var unit = _session.Units.FirstOrDefault();
        var profile = ComboTag(ProfileBox, "Sq") switch
        {
            "Hq" => 0u,
            "Lq" => 2u,
            _ => 1u,
        };
        var reserveMb = uint.TryParse(ReserveBox.Text.Trim(), out var reserve) ? reserve : 0u;
        foreach (var row in _storages)
        {
            if (string.IsNullOrWhiteSpace(row.Path))
            {
                row.Free = string.Empty;
                continue;
            }
            if (unit is null)
            {
                row.Free = Loc.T("replay.freeUnknown");
                continue;
            }
            var path = Marshal.StringToCoTaskMemUTF8(row.Path);
            try
            {
                var input = new MixerReplayEstimateIn
                {
                    Width = unit.Width,
                    Height = unit.Height,
                    FpsNum = unit.FpsNum,
                    FpsDen = unit.FpsDen,
                    Profile = profile,
                    AngleCount = (uint)Math.Max(1, _angles.Count),
                    Path = path,
                    PathLen = (nuint)Encoding.UTF8.GetByteCount(row.Path),
                    ReserveBytes = (ulong)reserveMb * 1024 * 1024,
                };
                var output = default(MixerReplayEstimateOut);
                var code = MixerNative.ReplayEstimate(ref input, ref output);
                // A drive the mixer cannot write to says so rather than showing a number
                // that would send the operator chasing space that is already there.
                if (code == 0 && output.PathWritable != 0)
                {
                    row.Free = $"{FormatBytes(output.FreeBytes)}  ({FormatDuration(output.RemainingSecs)})";
                }
                else
                {
                    row.Free = Loc.T("replay.freeUnknown");
                }
            }
            catch (Exception)
            {
                row.Free = Loc.T("replay.freeUnknown");
            }
            finally
            {
                Marshal.FreeCoTaskMem(path);
            }
        }
    }

    private static string FormatBytes(ulong bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }

    private static string FormatDuration(uint seconds)
    {
        var span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes}:{span.Seconds:00}";
    }

    private void RefreshFormatText()
    {
        var unit = _session.Units.FirstOrDefault();
        FormatText.Text = unit is null
            ? Loc.T("replay.needMixingUnit")
            : $"{unit.Width} x {unit.Height}   {unit.FpsNum}/{unit.FpsDen}";
    }

    private void RefreshPlan()
    {
        _hasLimits = PlanGate.TryReplayLimits(out _angleLimit, out _channelLimit);
        // A plan without a limit reports the largest number the field can hold, which
        // used to be printed as "4294967295 angles" on Enterprise. Unlimited is a quota of
        // its own, not a very large one.
        const uint unlimited = uint.MaxValue;
        var limited = _angleLimit is not 0 and not unlimited
            && _channelLimit is not 0 and not unlimited;
        PlanText.Text = _hasLimits switch
        {
            _ when _hasLimits && (_angleLimit == 0 || _channelLimit == 0) => Loc.T("replay.planDenied"),
            _ when limited => Loc.Format("replay.planLimits", _angleLimit, _channelLimit),
            _ => Loc.T("replay.planUnlimited"),
        };
        var active = _replay is null ? 0 : ReplayModel.ActiveAngle(_replay);
        ActiveAngleText.Text = active == 0
            ? Loc.T("replay.noActiveAngle")
            : Loc.Format("replay.activeAngle", AngleName(active));
    }

    private string AngleName(uint id)
    {
        foreach (var angle in _angles)
        {
            if (angle.Id == id)
                return string.IsNullOrWhiteSpace(angle.Name) ? $"#{id}" : angle.Name;
        }
        return id.ToString();
    }

    // ---- storage rows -------------------------------------------------------------

    private async void AddStorageRow_Click(object sender, RoutedEventArgs e) => await BrowseInto(null);

    private async void BrowseStorageRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: StorageRow row })
            await BrowseInto(row);
    }

    /// <summary>
    /// Asks for a folder the way every other path in the app is chosen. Picking one is
    /// the whole action: it either fills the row the button belongs to, or adds a row.
    /// </summary>
    /// <remarks>WINUI: Microsoft.Win32.OpenFolderDialog is WPF-only; the host's picker is async.</remarks>
    private async Task BrowseInto(StorageRow? row)
    {
        var path = (await FilePicker.PickFolderAsync(this, Loc.T("replay.pickStorage")))?.Trim();
        if (string.IsNullOrWhiteSpace(path))
            return;
        if (_storages.Any(existing => !ReferenceEquals(existing, row)
            && existing.Path.Trim().Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            Refuse(Loc.T("replay.duplicateStorage"));
            return;
        }
        if (row is null)
        {
            var added = new StorageRow { Path = path };
            added.PropertyChanged += StorageRow_Changed;
            _storages.Add(added);
            // The first drive takes the angles that have none: a setup with one drive
            // should not need a second step per angle.
            if (_storages.Count == 1)
            {
                foreach (var angle in _angles)
                {
                    if (angle.DriveIndex < 0)
                        angle.DriveIndex = 0;
                }
            }
            StatusText.Text = Loc.Format("replay.storageAdded", path);
        }
        else
        {
            row.Path = path;
            StatusText.Text = Loc.Format("replay.storageAdded", path);
        }
        RefreshStorages();
        _dirty = true;
    }

    private void RemoveStorageRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: StorageRow row })
            return;
        if (_storages.Count <= 1)
        {
            Refuse(Loc.T("replay.needStorable"));
            return;
        }
        var index = _storages.IndexOf(row);
        row.PropertyChanged -= StorageRow_Changed;
        _storages.Remove(row);
        // Angles on the removed drive move to the first one, and the ones after it
        // shift down with the list.
        foreach (var angle in _angles)
        {
            if (angle.DriveIndex == index)
                angle.DriveIndex = 0;
            else if (angle.DriveIndex > index)
                angle.DriveIndex -= 1;
        }
        foreach (var angle in _angles)
            angle.DriveOptions = DriveOptions();
        foreach (var angle in _angles)
            angle.NotifyOptions();
        RefreshStorages();
        _dirty = true;
    }

    // ---- angle rows ---------------------------------------------------------------

    private void AddAngleRow_Click(object sender, RoutedEventArgs e)
    {
        if (_storages.Count == 0)
        {
            Refuse(Loc.T("replay.needDriveForAngle"));
            return;
        }
        if (_hasLimits && _angleLimit != uint.MaxValue && _angles.Count >= _angleLimit)
        {
            Refuse(Loc.Format("replay.planLimits", _angleLimit, _channelLimit));
            return;
        }
        // The next unused scene: the common case needs no edits at all, and the row is
        // there to be changed in place if it is not the one they wanted.
        var used = _angles
            .Where(angle => angle.SourceKind == "Scene")
            .Select(angle => angle.SourceId)
            .ToHashSet();
        var scene = _session.Scenes.FirstOrDefault(candidate => !used.Contains(candidate.Id));
        var row = new AngleRow
        {
            Id = _angles.Count == 0 ? 1u : _angles.Max(angle => angle.Id) + 1,
            Name = scene?.Name ?? string.Empty,
            SourceKind = "Scene",
            SourceId = scene?.Id ?? 0,
            // The angle records its source's own sound unless the operator says otherwise.
            // It used to start on "Silent", which is why a fresh configuration recorded a
            // picture with no audio and the deck's waveform had nothing to draw.
            AudioMode = "Source",
            DriveIndex = _storages.Count == 1 ? 0 : -1,
        };
        row.PropertyChanged += AngleRow_Changed;
        // Filled before it joins the list, for the same reason as on load.
        FillOptions(row);
        _angles.Add(row);
        RefreshStorages();
        RefreshPlan();
        AngleList.SelectedItem = row;
        AngleList.ScrollIntoView(row);
        StatusText.Text = Loc.Format("replay.angleAdded", row.Name);
        _dirty = true;
    }

    private void RemoveAngleRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AngleRow row })
            return;
        // A clip that plays this angle, or takes its sound from it, has nowhere to go
        // once the angle is gone. Deleting the angle therefore offers to delete those
        // clips: refusing outright left an angle that could never be removed.
        var users = ClipsUsingAngle(row.Id);
        if (users > 0)
        {
            // WINUI: WinUI has no MessageBox; HostMessage keeps the same native dialog.
            var answer = HostMessage.Show(
                this,
                Loc.Format("replay.angleInUseDeleteClips", users),
                Title,
                HostMessageButtons.OkCancel,
                HostMessageIcon.Warning);
            if (answer != HostMessageResult.Ok)
                return;
            RemoveClipsUsingAngle(row.Id);
        }
        row.PropertyChanged -= AngleRow_Changed;
        _angles.Remove(row);
        RefreshStorages();
        RefreshPlan();
        _dirty = true;
    }

    /// <summary>Deletes the clips that play this angle or take their sound from it.</summary>
    private void RemoveClipsUsingAngle(uint angleId)
    {
        if (_replay?["playlists"] is not JsonArray playlists)
            return;
        foreach (var list in playlists.OfType<JsonObject>())
        {
            if (list["clips"] is not JsonArray clips)
                continue;
            var before = clips.Count;
            for (var index = clips.Count - 1; index >= 0; index--)
            {
                if (clips[index] is not JsonObject clip)
                    continue;
                var picture = (clip["angleId"]?.GetValue<uint>() ?? 0) == angleId;
                var audio = string.Equals(
                        clip["audioKind"]?.GetValue<string>(),
                        "Angle",
                        StringComparison.OrdinalIgnoreCase)
                    && (clip["audioAngleId"]?.GetValue<uint>() ?? 0) == angleId;
                if (!picture && !audio)
                    continue;
                // Apply reads the deck from the core again, so the uids are what tells it
                // these clips were already agreed to; otherwise they come back and the
                // operator is asked a second time.
                if (clip["uid"]?.GetValue<string>() is { Length: > 0 } uid)
                    _deletedClips.Add(uid);
                clips.RemoveAt(index);
            }
            if (clips.Count != before)
                list["revision"] = (list["revision"]?.GetValue<ulong>() ?? 0) + 1;
        }
    }

    /// <summary>Drops the clips the operator already agreed to delete with their angle.</summary>
    private void DropConfirmedClips()
    {
        if (_deletedClips.Count == 0 || _replay?["playlists"] is not JsonArray playlists)
            return;
        foreach (var list in playlists.OfType<JsonObject>())
        {
            if (list["clips"] is not JsonArray clips)
                continue;
            var before = clips.Count;
            for (var index = clips.Count - 1; index >= 0; index--)
            {
                if (clips[index] is JsonObject clip
                    && _deletedClips.Contains(clip["uid"]?.GetValue<string>() ?? ""))
                {
                    clips.RemoveAt(index);
                }
            }
            if (clips.Count != before)
                list["revision"] = (list["revision"]?.GetValue<ulong>() ?? 0) + 1;
        }
    }

    /// <summary>
    /// True when a clip names an angle outside <paramref name="kept"/>, for picture or for
    /// sound. A clip whose sound comes from a removed angle makes the control layer refuse
    /// the whole Apply, so the two are counted together.
    /// </summary>
    private static bool NamesRemovedAngle(JsonObject clip, HashSet<uint> kept) =>
        !kept.Contains(clip["angleId"]?.GetValue<uint>() ?? 0)
        || (string.Equals(
                clip["audioKind"]?.GetValue<string>(),
                "Angle",
                StringComparison.OrdinalIgnoreCase)
            && !kept.Contains(clip["audioAngleId"]?.GetValue<uint>() ?? 0));

    /// <summary>How many clips play this angle, or take their sound from it.</summary>
    private int ClipsUsingAngle(uint angleId)
    {
        if (_replay?["playlists"] is not JsonArray playlists)
            return 0;
        var count = 0;
        foreach (var list in playlists)
        {
            if (list is not JsonObject playlist || playlist["clips"] is not JsonArray clips)
                continue;
            foreach (var item in clips)
            {
                if (item is not JsonObject clip)
                    continue;
                var picture = clip["angleId"]?.GetValue<uint>() == angleId;
                var audio = string.Equals(clip["audioKind"]?.GetValue<string>(), "Angle", StringComparison.OrdinalIgnoreCase)
                    && clip["audioAngleId"]?.GetValue<uint>() == angleId;
                if (picture || audio)
                    count++;
            }
        }
        return count;
    }

    // ---- apply --------------------------------------------------------------------

    /// <summary>
    /// Measures the machine and reports what it means for the angle count in this dialog.
    /// The measurement encodes frames and writes a scratch file, so it runs off the UI
    /// thread and the window stays usable while it works.
    /// </summary>
    private async void Capacity_Click(object sender, RoutedEventArgs e)
    {
        CapacityButton.IsEnabled = false;
        CapacityText.Text = Loc.T("replay.capacityRunning");
        try
        {
            var storage = (_replay?["storage"] as JsonArray)?.FirstOrDefault()?["path"]?.GetValue<string>() ?? "";
            var width = _replay?["format"]?["width"]?.GetValue<uint>() ?? 1920;
            var height = _replay?["format"]?["height"]?.GetValue<uint>() ?? 1080;
            var backend = (Application.Current as App)?.Backend;
            var measured = backend is null
                ? null
                : await Task.Run(() => backend.BenchmarkCapacity(storage, width, height));
            if (string.IsNullOrWhiteSpace(measured))
            {
                CapacityText.Text = Loc.T("replay.capacityFailed");
                return;
            }
            var root = JsonNode.Parse(measured)?.AsObject();
            double Number(string name) => root?[name]?.GetValue<double>() ?? 0;
            CapacityText.Text = string.Format(
                Loc.T("replay.capacityResult"),
                Number("encodeFps"),
                Number("diskWriteMbS"),
                Number("diskReadMbS"),
                (int)Number("anglesAt60"),
                Number("totalFps"));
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
    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_replay is null)
            return;
        if (!uint.TryParse(QueueBox.Text.Trim(), out var queue) || queue is < 2 or > 60
            || !uint.TryParse(BufferBox.Text.Trim(), out var buffer) || buffer is < 64 or > 8192
            || !uint.TryParse(ReserveBox.Text.Trim(), out var reserve))
        {
            Refuse(Loc.T("replay.badBuffering"));
            return;
        }
        // The segment length is the operator's setting: the recorder no longer
        // substitutes one when it is missing or out of range.
        if (!uint.TryParse(SegmentFramesBox.Text.Trim(), out var segmentFrames)
            || segmentFrames is < 30 or > 1800)
        {
            Refuse(Loc.T("replay.segmentFramesRange"));
            return;
        }
        var unit = _session.Units.FirstOrDefault();
        if (unit is null)
        {
            Refuse(Loc.T("replay.needMixingUnit"));
            return;
        }
        if (_storages.Count == 0 || _storages.All(storage => string.IsNullOrWhiteSpace(storage.Path)))
        {
            Refuse(Loc.T("replay.needStorable"));
            return;
        }
        // Every angle records somewhere, and every angle records something: the row it
        // is missing from is the one that turns red.
        var unassigned = _angles.FirstOrDefault(angle => angle.DriveIndex < 0 || angle.DriveIndex >= _storages.Count);
        if (unassigned is not null)
        {
            Refuse(Loc.Format("replay.angleNeedsDrive", AngleName(unassigned.Id)));
            AngleList.SelectedItem = unassigned;
            return;
        }
        // A recording that starts short is worse than one that never starts, so the encoder
        // load is checked here rather than left to the health line afterwards.
        var gpuAngles = _angles.Count(angle =>
            string.Equals(angle.EncoderOption?.Value, "Gpu", StringComparison.OrdinalIgnoreCase));
        if (gpuAngles > GpuAnglesPerEncoder)
        {
            Warn(Loc.Format("replay.gpuAnglesOverCapacity", gpuAngles, GpuAnglesPerEncoder));
        }
        var sourceless = _angles.FirstOrDefault(angle => angle.SourceId == 0);
        if (sourceless is not null)
        {
            Refuse(Loc.Format("replay.angleNeedsSource", AngleName(sourceless.Id)));
            AngleList.SelectedItem = sourceless;
            return;
        }
        var duplicate = _angles
            .GroupBy(angle => (angle.SourceKind, angle.SourceId))
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            var first = duplicate.First();
            Refuse(Loc.Format(
                first.SourceKind == "Input" ? "replay.angleDuplicateInput" : "replay.angleDuplicate",
                AngleName(first.Id)));
            AngleList.SelectedItem = first;
            return;
        }
        if (_angles.Count == 0)
        {
            Refuse(Loc.T("replay.needStorable"));
            return;
        }

        var drives = _storages
            .Where(storage => !string.IsNullOrWhiteSpace(storage.Path))
            .ToList();
        var storage = new JsonArray();
        foreach (var drive in drives)
        {
            var ids = new JsonArray();
            foreach (var angle in _angles.Where(angle => ReferenceEquals(_storages[angle.DriveIndex], drive)).OrderBy(angle => angle.Id))
                ids.Add(angle.Id);
            storage.Add(new JsonObject
            {
                ["path"] = drive.Path.Trim(),
                ["angleIds"] = ids,
            });
        }
        _replay["storage"] = storage;
        _replay["enabled"] = true;

        var format = _replay["format"] as JsonObject ?? new JsonObject();
        // The whole format travels: a document that keeps a zero resolution or a zero
        // segment length can never record, and the mixer could only say so much later.
        format["width"] = unit.Width;
        format["height"] = unit.Height;
        format["fpsNum"] = unit.FpsNum;
        format["fpsDen"] = unit.FpsDen;
        format["profile"] = ComboTag(ProfileBox, "Sq");
        format["segmentFrames"] = segmentFrames;
        _replay["format"] = format;
        _replay["buffering"] = new JsonObject
        {
            ["encodeQueueFrames"] = queue,
            ["writeBufferMb"] = buffer,
            ["overflowPolicy"] = ComboTag(OverflowBox, "DropFrames"),
            ["reserveMb"] = reserve,
        };
        _replay["retention"] = ComboTag(RetentionBox, "StopWhenFull");
        _replay["autoAddToPlaylist"] = AutoAddBox.IsChecked == true;
        _replay["decodeAhead"] = DecodeAheadBox.IsChecked == true;
        _replay["profiling"] = ProfilingBox.IsChecked == true;
        _replay["warnings"] = new JsonObject
        {
            ["remainingWarnSecs"] = uint.TryParse(WarnBox.Text, out var warnSecs) ? warnSecs : 600,
            ["remainingAlertSecs"] = uint.TryParse(AlertBox.Text, out var alertSecs) ? alertSecs : 300,
            ["remainingCriticalSecs"] = uint.TryParse(CriticalBox.Text, out var criticalSecs) ? criticalSecs : 60,
        };

        var angles = new JsonArray();
        foreach (var angle in _angles.OrderBy(angle => angle.Id))
        {
            angles.Add(new JsonObject
            {
                ["id"] = angle.Id,
                ["name"] = string.IsNullOrWhiteSpace(angle.Name) ? $"#{angle.Id}" : angle.Name.Trim(),
                ["source"] = angle.SourceKind,
                ["sceneId"] = angle.SceneId,
                ["inputId"] = angle.InputId,
                ["audio"] = angle.AudioMode,
                ["audioUnitId"] = angle.AudioUnitId,
                ["encoder"] = angle.Encoder,
            });
        }
        _replay["angles"] = angles;

        // This window owns the storage, the angles, the format, the buffering and whether
        // replay is on. The events, the playlists and which playlist each channel plays
        // belong to the deck: an operator who marked a clip while this window was open
        // must not lose it to an Apply. Sending the snapshot back whole did exactly that,
        // and the mixer then played a playlist whose clip transitions had been reverted.
        //
        // `enabled` is this window's to set, not the deck's. A fresh project starts with
        // replay disabled, and Apply is what turns it on; copying the old value back made
        // the first Apply fail with "replay has a drive and an angle, so it must be
        // enabled", so a new project could never start recording at all.
        if (JsonNode.Parse(_session.ReplayJson) is JsonObject current)
        {
            foreach (var ownedByDeck in new[]
                     {
                         "events", "playlists", "channels", "activeAngleId",
                         "nextEventId", "nextPlaylistId", "nextAngleId"
                     })
            {
                if (current[ownedByDeck] is { } value)
                    _replay[ownedByDeck] = value.DeepClone();
            }
        }
        // The deck copy above brought back the clips this window already deleted at an
        // angle row. The operator confirmed those, so they go again without a second
        // prompt; only clips filed since then are new to this Apply.
        DropConfirmedClips();

        // Removing an angle strands every clip that plays it, and the control layer
        // refuses the whole change when a clip still takes its sound from it. Say how
        // many clips would go and let the operator decide, rather than failing with a
        // message they cannot act on or deleting their work without asking.
        var keptAngles = _angles.Select(angle => angle.Id).ToHashSet();
        if (_replay["playlists"] is JsonArray lists)
        {
            var stranded = 0;
            foreach (var list in lists.OfType<JsonObject>())
            {
                if (list["clips"] is not JsonArray clips)
                    continue;
                stranded += clips.OfType<JsonObject>()
                    .Count(clip => NamesRemovedAngle(clip, keptAngles));
            }
            if (stranded > 0)
            {
                // WINUI: WinUI has no MessageBox; HostMessage keeps the same native dialog.
                var answer = HostMessage.Show(
                    this,
                    Loc.Format("replay.orphanClips", stranded),
                    Title,
                    HostMessageButtons.OkCancel,
                    HostMessageIcon.Warning);
                if (answer != HostMessageResult.Ok)
                    return;
                foreach (var list in lists.OfType<JsonObject>())
                {
                    if (list["clips"] is not JsonArray clips)
                        continue;
                    for (var index = clips.Count - 1; index >= 0; index--)
                    {
                        if (clips[index] is JsonObject clip
                            && NamesRemovedAngle(clip, keptAngles))
                        {
                            if (clip["uid"]?.GetValue<string>() is { Length: > 0 } uid)
                                _deletedClips.Add(uid);
                            clips.RemoveAt(index);
                        }
                    }
                }
            }
        }

        var json = ReplayModel.Serialize(_replay);
        var previousJson = _session.ReplayJson;
        // Zero is "follow the project". Clamping it used to store "every frame",
        // and the open deck kept painting at the interval it had when it opened.
        var previousInterval = _session.Settings.ReplayPresentInterval;
        if (uint.TryParse(ComboTag(DeckPresentBox, "0"), out var deckInterval))
        {
            _session.Settings.ReplayPresentInterval = deckInterval == 0
                ? 0
                : MultiviewLayout.ClampPresentInterval(deckInterval);
        }
        _session.ReplayJson = json;
        try
        {
            // A clip removed with its angle belongs to the deck, not to the settings, so
            // settings alone would leave the core holding a clip that names an angle this
            // window just removed. The deck mutation names the deletions explicitly;
            // angleEdited is false because this window did not pick a camera.
            if (_deletedClips.Count > 0)
            {
                var deckMutation = ReplayModel.DeckMutation(
                    _replay,
                    angleEdited: false,
                    deletedClips: _deletedClips);
                if (App.IsRemote)
                {
                    if (_owner is MainWindow main)
                        main.RemoteMutate(deckMutation, Title);
                }
                else
                {
                    SessionStore.MutateLocal(deckMutation);
                }
            }
            if (App.IsRemote)
            {
                // A remote core owns the events and playlists too, so sending the whole
                // document from this window would overwrite whatever another operator
                // marked in the meantime. Only the settings travel.
                if (_owner is MainWindow main)
                {
                    main.RemoteMutate(
                        "{\"kind\":\"updateReplaySettings\",\"settings\":" + ReplayModel.SerializeSettings(_replay) + "}",
                        Title);
                }
            }
            else
            {
                // Only the settings travel. The core keeps the events, playlists and
                // channel rows as they are, so a mark taken while this window was open
                // survives an Apply; sending the whole document put them back to this
                // window's copy, which is what the merge above had to compensate for.
                SessionStore.MutateLocal(
                    "{\"kind\":\"updateReplaySettings\",\"settings\":" + ReplayModel.SerializeSettings(_replay) + "}");
            }
        }
        catch (Exception error)
        {
            _session.ReplayJson = previousJson;
            _session.Settings.ReplayPresentInterval = previousInterval;
            Refuse(error.Message);
            return;
        }
        _dirty = false;
        _deletedClips.Clear();
        if (_owner is MainWindow owner)
            owner.NotifyReplaySettingsApplied();
        RefreshFreeSpace();
        // The window stays open: an operator tuning four cameras should not have to
        // reopen it between attempts. Closing keeps what was applied.
        StatusText.Text = Loc.T("replay.applied");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Asks before throwing away edits when the window is closed.
    /// </summary>
    /// <remarks>WINUI: WinUI windows have no <c>OnClosing(CancelEventArgs)</c>; <c>AppWindow.Closing</c>
    /// carries the same cancel flag.</remarks>
    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs e)
    {
        if (_dirty)
        {
            // WINUI: WinUI has no MessageBox; HostMessage keeps the same native dialog.
            var answer = HostMessage.Show(
                this,
                Loc.T("replay.discardEdits"),
                Loc.T("replay.settingsTitle"),
                HostMessageButtons.YesNo,
                HostMessageIcon.Warning);
            if (answer != HostMessageResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }
    }

    private void Refuse(string message) => StatusText.Text = message;
    /// <summary>
    /// Angles one GPU encoder can keep up with at 1080p60, from measurement on the reference
    /// machine: the encoder sustains about 160 frames a second and an angle wants 60.
    /// </summary>
    private const int GpuAnglesPerEncoder = 4;

    /// <summary>
    /// Says something without refusing the change. The operator keeps their setting; this only
    /// makes sure they know what it will cost.
    /// </summary>
    private void Warn(string message) => WarningText.Text = message;



    private static string ComboTag(ComboBox box, string fallback) =>
        (box.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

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
}
