using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Eiviz.Host.Dialogs;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;
using Eiviz.Host.Media;
using Eiviz.Host.Preview;

namespace Eiviz.Host;

public partial class MainWindow
{
    private bool _uploadingMedia;
    private ReplayWindow? _replayWindow;
    private ReplaySettingsWindow? _replaySettingsWindow;

    private bool HasReplayInput => _session.Inputs.Any(input => input.Kind == InputKind.Replay);

    private void Replay_Click(object sender, RoutedEventArgs e) => OpenReplay();

    /// <summary>
    /// Opens the Replay deck, or brings it forward. The deck itself opens the
    /// recording settings, so both entry points share one path.
    /// </summary>
    internal void OpenReplay()
    {
        if (!HasReplayInput)
            return;
        if (_replayWindow is not null)
        {
            _replayWindow.Activate();
            return;
        }
        // Not owned by the main window: an owned window always rides above its owner,
        // and an operator moving the switcher over the deck is a normal thing to do.
        _replayWindow = new ReplayWindow(_session, this);
        _replayWindow.Closed += (_, _) => _replayWindow = null;
        // WINUI: WinUI windows are shown with Activate instead of Show.
        _replayWindow.Activate();
    }

    /// <summary>
    /// Replay Setup has published. The open deck reloads that document and repaints
    /// at the interval the operator just chose.
    /// </summary>
    internal void NotifyReplaySettingsApplied() => _replayWindow?.ApplySessionSettings();

    /// <summary>Opens the recording settings, or brings them forward.</summary>
    internal void OpenReplaySettings()
    {
        if (!HasReplayInput)
            return;
        if (_replaySettingsWindow is not null)
        {
            _replaySettingsWindow.Activate();
            return;
        }
        try
        {
            _replaySettingsWindow = new ReplaySettingsWindow(_session, this);
            _replaySettingsWindow.Closed += (_, _) => _replaySettingsWindow = null;
            // WINUI: WinUI windows are shown with Activate instead of Show.
            _replaySettingsWindow.Activate();
        }
        catch (Exception error)
        {
            HostLog.Write("ERROR", $"replay settings failed: {error}");
            _replaySettingsWindow = null;
        }
    }

    /// Replay is available only while the project has a Replay input. Without one
    /// the chrome hides the deck's entry point and closes anything already open.
    /// The deck itself opens the recording settings, so the main UI has one entry.
    private void RefreshReplayUi()
    {
        ReplayButton.Visibility = HasReplayInput ? Visibility.Visible : Visibility.Collapsed;
        if (!HasReplayInput)
        {
            _replayWindow?.Close();
            _replaySettingsWindow?.Close();
        }
    }

    private async void AddInput_Click(object sender, RoutedEventArgs e)
    {
        if (_uploadingMedia)
            return;
        var dialog = new AddInputWindow(this);
        dialog.BindTags(_session);
        if (await ModalHost.ShowAsync(this, dialog) != true)
            return;
        if (dialog.Kind is not (InputKind.Color or InputKind.Bars or InputKind.Mix or InputKind.Audio or InputKind.Replay or InputKind.Desktop) && dialog.ResultPath is null)
            return;
        var id = dialog.Kind == InputKind.Replay
            ? NextReplayInputId()
            : _session.NextInputId++;
        if (dialog.Kind == InputKind.Replay && _session.Inputs.Any(item => item.Id == id))
        {
            HostMessage.Show(this, Loc.T("replay.channelsFull"), Loc.T("msg.addInput"));
            return;
        }
        // The plan caps channels as well as angles. The core would refuse the
        // document with a bare code, so say which limit was reached here.
        if (dialog.Kind == InputKind.Replay
            && PlanGate.TryReplayLimits(out var angleLimit, out var channelLimit)
            && channelLimit != uint.MaxValue
            && _session.Inputs.Count(item => item.Kind == InputKind.Replay) >= channelLimit)
        {
            HostMessage.Show(
                this,
                Loc.Format("replay.planLimits", angleLimit, channelLimit),
                Loc.T("msg.addInput"));
            return;
        }
        var input = new InputEntry
        {
            Id = id,
            Name = dialog.ResultName ?? $"Input {id}",
            Kind = dialog.Kind,
            AudioUnits = dialog.Kind == InputKind.Mix
                ? []
                : [(_session.Units.FirstOrDefault()?.Id ?? 1)]
        };
        try
        {
            if (App.IsRemote && dialog.Kind is InputKind.Still or InputKind.Video)
            {
                var backend = ((App)Application.Current).Backend;
                _uploadingMedia = true;
                (bool Ok, string Error) upload;
                try
                {
                    // WINUI: WinUI 3 has no Mouse.OverrideCursor, so the wait cursor is dropped.
                    upload = await backend.UploadMediaAsync(
                        dialog.ResultPath!,
                        dialog.Kind == InputKind.Still ? "still" : "video",
                        dialog.ResultName ?? "",
                        dialog.ResultVideoLoop,
                        backend.Revision);
                }
                finally
                {
                    _uploadingMedia = false;
                }
                if (!upload.Ok)
                {
                    HostMessage.Show(this, upload.Error, Loc.T("msg.addInput"));
                    return;
                }
                RefreshInputList();
                RebuildMeters();
                return;
            }
            if (App.IsRemote)
            {
                ApplyInputSource(input, dialog, replacing: false);
                RefreshInputList();
                RebuildMeters();
                return;
            }
            _session.Inputs.Add(input);
            ApplyInputSource(input, dialog, replacing: false);
        }
        catch (Exception ex)
        {
            _session.Inputs.Remove(input);
            if (!App.IsRemote)
            {
                MixerApply.DropSource(input.Id);
                MixerNative.FlushAudio(input.Id);
            }
            RefreshInputList();
            HostMessage.Show(this, ex.Message, Loc.T("msg.addInput"));
            return;
        }
        AudioGraphSync.SetInput(input.Id, input.AudioUnits, 1, false);
        RefreshInputList();
        RebuildMeters();
    }

    private void InputList_DoubleClick(object sender, DoubleTappedRoutedEventArgs e) => EditInput_Click(sender, e);

    private async void EditInput_Click(object sender, RoutedEventArgs e)
    {
        if (InputList.SelectedItem is not InputEntry input)
        {
            HostMessage.Show(this, Loc.T("msg.selectInputEdit"));
            return;
        }
        var dialog = new AddInputWindow(this);
        dialog.BindTags(_session, input.Tags);
        dialog.Load(input);
        if (await ModalHost.ShowAsync(this, dialog) != true)
            return;
        if (dialog.Kind is not (InputKind.Color or InputKind.Bars or InputKind.Mix or InputKind.Audio or InputKind.Desktop) && dialog.ResultPath is null)
            return;
        try
        {
            ApplyInputSource(input, dialog, replacing: true);
        }
        catch (Exception ex)
        {
            HostMessage.Show(this, ex.Message, Loc.T("msg.editInput"));
            return;
        }
        RefreshInputList();
        RebuildMeters();
        TickVideo();
        RefreshMultiviewLabels();
        if (_inputPreviews.TryGetValue(input.Id, out var preview))
            preview.SetTitle(input.ListLabel);
    }

    private void PreviewInput_Click(object sender, RoutedEventArgs e)
    {
        if (App.IsRemote)
        {
            HostMessage.Show(this, Loc.T("msg.remoteNoInputPreview"), Loc.T("chrome.previewInput"));
            return;
        }
        if (InputList.SelectedItem is not InputEntry input)
        {
            HostMessage.Show(this, Loc.T("msg.selectInputPreview"));
            return;
        }
        OpenInputPreview(input);
    }

    private void SnapshotInput_Click(object sender, RoutedEventArgs e)
    {
        if (InputList.SelectedItem is not InputEntry input)
        {
            HostMessage.Show(this, Loc.T("msg.selectInputScreenshot"));
            return;
        }
        SnapshotInput(input);
    }

    private void OpenInputPreview(InputEntry input) => OpenSourcePreview(input.Id, input.ListLabel);

    private void OpenSourcePreview(ulong sourceId, string name)
    {
        if (_inputPreviews.TryGetValue(sourceId, out var existing))
        {
            existing.Activate();
            return;
        }
        var window = new InputPreviewWindow(name, sourceId, SelectedUnit.Width, SelectedUnit.Height);
        // WINUI: WinUI has no Owner property; the parent handle is set through GWLP_HWNDPARENT.
        HostWindows.SetOwner(window, this);
        window.Closed += (_, _) => _inputPreviews.Remove(sourceId);
        _inputPreviews[sourceId] = window;
        window.Activate();
    }

    private void CloseInputPreview(ulong inputId)
    {
        if (!_inputPreviews.TryGetValue(inputId, out var window))
            return;
        _inputPreviews.Remove(inputId);
        window.Close();
    }

    private void ApplyInputSource(InputEntry input, AddInputWindow dialog, bool replacing)
    {
        var previousKind = input.Kind;
        var wasGenerator = previousKind is InputKind.Color or InputKind.Bars or InputKind.Black;
        var nowGenerator = dialog.Kind is InputKind.Color or InputKind.Bars;
        var keepLive = replacing
            && input.Kind == dialog.Kind
            && (
                (dialog.Kind == InputKind.Video
                    && input.PathOrAddress == dialog.ResultPath
                    && input.FrameBufferFrames == dialog.ResultFrameBufferFrames)
                || (dialog.Kind == InputKind.UVC
                    && input.PathOrAddress == dialog.ResultPath
                    && input.CaptureWidth == dialog.ResultCaptureWidth
                    && input.CaptureHeight == dialog.ResultCaptureHeight
                    && input.CaptureFpsNum == dialog.ResultCaptureFpsNum
                    && input.CaptureFpsDen == dialog.ResultCaptureFpsDen
                    && input.FrameBufferFrames == dialog.ResultFrameBufferFrames)
                || (dialog.Kind is InputKind.OMT or InputKind.NDI
                    && input.PathOrAddress == dialog.ResultPath
                    && input.UseGpu == (dialog.Kind == InputKind.OMT && dialog.ResultUseGpu)
                    && input.OmtDecodeExact == (dialog.Kind == InputKind.OMT && dialog.ResultOmtDecodeExact)
                    && input.FrameBufferFrames == dialog.ResultFrameBufferFrames
                    && (dialog.Kind != InputKind.NDI || input.NdiQualityPolicy == dialog.ResultNdiQualityPolicy))
                || (dialog.Kind == InputKind.Desktop
                    && input.PathOrAddress == dialog.ResultPath
                    && input.DesktopCursor == dialog.ResultDesktopCursor
                    && input.CaptureFpsNum == dialog.ResultCaptureFpsNum
                    && input.CaptureFpsDen == dialog.ResultCaptureFpsDen
                    && input.FrameBufferFrames == dialog.ResultFrameBufferFrames)
                || (dialog.Kind == InputKind.Mix
                    && input.MixSource == dialog.ResultMixSource
                    && input.MixTargetId == dialog.ResultMixTargetId
                    && input.FrameBufferFrames == dialog.ResultFrameBufferFrames)
                || (dialog.Kind == InputKind.DeckLink
                    && input.PathOrAddress == dialog.ResultPath
                    && input.DecklinkMode == dialog.ResultDecklinkMode
                    && input.FrameBufferFrames == dialog.ResultFrameBufferFrames));
        if (!App.IsRemote && replacing && !keepLive && !input.IsBuiltin && (!wasGenerator || !nowGenerator))
        {
            MixerApply.DropSource(input.Id);
            MixerNative.FlushAudio(input.Id);
        }
        input.Name = dialog.ResultName ?? input.Name;
        TagCatalog.Replace(input.Tags, dialog.ResultTags);
        TagCatalog.MergeInto(_session.InputTags, input.Tags);
        input.Kind = dialog.Kind;
        input.PathOrAddress = dialog.ResultPath;
        input.ColorR = dialog.ColorR;
        input.ColorG = dialog.ColorG;
        input.ColorB = dialog.ColorB;
        input.Scroll = dialog.Scroll;
        input.ToneHz = dialog.Kind is InputKind.Color or InputKind.Bars ? dialog.ResultToneHz : 0;
        input.ToneLevelDbfs = dialog.Kind is InputKind.Color or InputKind.Bars ? dialog.ResultToneLevelDbfs : -20;
        input.UseGpu = dialog.Kind == InputKind.OMT && dialog.ResultUseGpu;
        input.OmtDecodeExact = dialog.Kind == InputKind.OMT && dialog.ResultOmtDecodeExact;
        input.FrameBufferFrames = dialog.Kind is InputKind.OMT or InputKind.NDI or InputKind.Video or InputKind.UVC or InputKind.Desktop or InputKind.Mix or InputKind.DeckLink
            ? dialog.ResultFrameBufferFrames
            : 1;
        input.DecklinkMode = dialog.Kind == InputKind.DeckLink ? dialog.ResultDecklinkMode : "";
        input.MixSource = dialog.Kind == InputKind.Mix ? dialog.ResultMixSource : MixSource.MuProgram;
        input.MixTargetId = dialog.Kind == InputKind.Mix ? dialog.ResultMixTargetId : 0;
        if (dialog.Kind == InputKind.Mix)
            input.AudioUnits = [];
        if (dialog.Kind == InputKind.Audio)
        {
            input.AudioCaptureMode = dialog.ResultAudioCaptureMode;
            input.AudioDeviceKind = dialog.ResultAudioDeviceKind;
            input.AudioDeviceId = dialog.ResultAudioDeviceId ?? "";
            input.AudioMapLeft = dialog.ResultAudioMapLeft;
            input.AudioMapRight = dialog.ResultAudioMapRight;
            input.AudioProcessExe = dialog.ResultAudioProcessExe ?? "";
            input.AudioProcessAumid = dialog.ResultAudioProcessAumid ?? "";
        }
        input.BandwidthSave = dialog.Kind == InputKind.OMT
            ? dialog.ResultSaveMode
            : BandwidthSave.NotOnPreviewOrProgram;
        input.KeepFullOnMultiview = dialog.Kind == InputKind.OMT
            && dialog.ResultKeepFullOnMultiview;
        input.OmtQuality = dialog.Kind == InputKind.OMT ? dialog.ResultOmtQuality : OmtQuality.Default;
        input.NdiQualityPolicy = dialog.Kind == InputKind.NDI ? dialog.ResultNdiQualityPolicy : NdiQualityPolicy.ProgramPreview;
        input.VideoLoop = dialog.Kind == InputKind.Video && dialog.ResultVideoLoop;
        input.DecodePath = dialog.Kind is InputKind.Video or InputKind.UVC
            ? dialog.ResultDecodePath
            : InputDecodePath.Auto;
        input.DesktopCursor = dialog.Kind == InputKind.Desktop ? dialog.ResultDesktopCursor : true;
        input.VideoPlayWhen = dialog.Kind == InputKind.Video ? dialog.ResultVideoPlayWhen : VideoPlayWhen.Never;
        input.VideoRestartWhen = dialog.Kind == InputKind.Video ? dialog.ResultVideoRestartWhen : VideoTriggerWhen.Never;
        input.VideoPauseWhen = dialog.Kind == InputKind.Video ? dialog.ResultVideoPauseWhen : VideoTriggerWhen.Never;
        if (App.IsRemote)
        {
            RemoteMutate(MutationJson.UpsertInput(input), Loc.T("msg.addInput"));
            return;
        }
        if (keepLive)
        {
            if (dialog.Kind == InputKind.OMT)
            {
                MixerApply.LiveSave(
                    input.Id,
                    input.BandwidthSave,
                    input.KeepFullOnMultiview,
                    input.OmtQuality);
            }
            if (dialog.Kind == InputKind.Video)
                MixerNative.VideoSetLoop(input.Id, input.VideoLoop ? 1u : 0u);
            return;
        }
        switch (dialog.Kind)
        {
            case InputKind.Color:
            case InputKind.Bars:
                MixerApply.DefineGenerator(
                    input.Id,
                    dialog.Kind == InputKind.Bars ? MixerNative.GenBars : MixerNative.GenSolid,
                    dialog.ColorR,
                    dialog.ColorG,
                    dialog.ColorB,
                    dialog.Scroll,
                    input.ToneHz,
                    input.ToneLevelDbfs);
                break;
            case InputKind.Still:
                if (string.IsNullOrWhiteSpace(dialog.ResultPath) || !File.Exists(dialog.ResultPath))
                    throw new InvalidOperationException(Loc.MissingFile("Still load"));
                MixerApply.LoadStill(input.Id, dialog.ResultPath!);
                break;
            case InputKind.Video:
                if (string.IsNullOrWhiteSpace(dialog.ResultPath) || !File.Exists(dialog.ResultPath))
                    throw new InvalidOperationException(Loc.MissingFile("Video start"));
                MixerApply.StartVideo(
                    input.Id,
                    dialog.ResultPath!,
                    input.VideoLoop,
                    input.VideoStartsPlaying,
                    input.FrameBufferFrames,
                    decodePath: input.DecodePath);
                break;
            case InputKind.OMT:
                MixerApply.ConnectOmt(
                    input.Id,
                    dialog.ResultPath!,
                    dialog.ResultUseGpu,
                    input.OmtDecodeExact,
                    dialog.ResultFrameBufferFrames,
                    input.BandwidthSave,
                    input.KeepFullOnMultiview,
                    input.OmtQuality);
                break;
            case InputKind.NDI:
                MixerApply.ConnectNdi(
                    input.Id,
                    dialog.ResultPath!,
                    dialog.ResultFrameBufferFrames,
                    input.NdiQualityPolicy);
                break;
            case InputKind.DeckLink:
                if (string.IsNullOrWhiteSpace(dialog.ResultPath))
                    throw new InvalidOperationException(Loc.T("settings.decklinkNone"));
                MixerNative.ThrowIfFailed(
                    MixerNative.ConnectDeckLink(
                        input.Id,
                        dialog.ResultPath,
                        input.DecklinkMode,
                        input.FrameBufferFrames),
                    "DeckLink connect");
                break;
            case InputKind.UVC:
                input.CaptureWidth = dialog.ResultCaptureWidth;
                input.CaptureHeight = dialog.ResultCaptureHeight;
                input.CaptureFpsNum = dialog.ResultCaptureFpsNum;
                input.CaptureFpsDen = dialog.ResultCaptureFpsDen;
                MixerApply.StartUvc(input.Id, dialog.ResultPath!, dialog.ResultCaptureWidth, dialog.ResultCaptureHeight, dialog.ResultCaptureFpsNum, dialog.ResultCaptureFpsDen, input.FrameBufferFrames, decodePath: input.DecodePath);
                break;
            case InputKind.Desktop:
                input.CaptureWidth = dialog.ResultCaptureWidth;
                input.CaptureHeight = dialog.ResultCaptureHeight;
                input.CaptureFpsNum = dialog.ResultCaptureFpsNum;
                input.CaptureFpsDen = dialog.ResultCaptureFpsDen;
                MixerApply.StartDesktop(
                    input.Id,
                    dialog.ResultPath!,
                    input.DesktopCursor,
                    input.CaptureFpsNum,
                    input.CaptureFpsDen,
                    input.FrameBufferFrames);
                break;
            case InputKind.Mix:
                if (dialog.ResultMixSource != MixSource.SessionMultiview)
                {
                    var unit = _session.Units.FirstOrDefault(item => item.Id == dialog.ResultMixTargetId);
                    if (unit is not null && InputKindNames.UnitUsesSource(_session, unit, input.Id))
                        throw new InvalidOperationException(Loc.T("msg.mixCycle"));
                }
                MixerApply.DefineMixInput(
                    input.Id,
                    dialog.ResultMixTargetId,
                    InputKindNames.MixSourceKind(dialog.ResultMixSource),
                    dialog.ResultFrameBufferFrames);
                break;
            case InputKind.Audio:
                input.AudioCaptureMode = dialog.ResultAudioCaptureMode;
                input.AudioDeviceKind = dialog.ResultAudioDeviceKind;
                input.AudioDeviceId = dialog.ResultAudioDeviceId ?? "";
                input.AudioMapLeft = dialog.ResultAudioMapLeft;
                input.AudioMapRight = dialog.ResultAudioMapRight;
                input.AudioProcessExe = dialog.ResultAudioProcessExe ?? "";
                input.AudioProcessAumid = dialog.ResultAudioProcessAumid ?? "";
                MixerApply.StartAudioCapture(input);
                break;
            case InputKind.Replay:
                EnsureReplayConfiguration(input.Id);
                break;
            default:
                throw new InvalidOperationException($"{dialog.Kind} is not available.");
        }
        SessionStore.Publish(_session);
        RefreshReplayUi();
    }

    /// Replay channel inputs own this band. It must match
    /// `REPLAY_CHANNEL_BASE` in `eiviz-control::session::replay`, which is
    /// `0x0008_0000`; `0x0005_0000` belongs to the remote video sources.
    private const ulong ReplayChannelBase = 0x0008_0000;

    private ulong NextReplayInputId()
    {
        for (var index = 0UL; index < 26; index++)
        {
            var id = ReplayChannelBase | (index + 1);
            if (_session.Inputs.All(input => input.Id != id))
                return id;
        }
        return 0;
    }

    /// <summary>
    /// Gives a freshly added Replay input its channel and the document Replay needs.
    ///
    /// The document's format is seeded from the project's Mixing Unit and the channel is
    /// chosen from the free ones, which is exactly what the core's own
    /// <c>add_channel_input</c> does for a Remote. Writing those rules a second time here
    /// is how the two hosts drifted apart before, so the seed comes from the same place:
    /// the session this host is about to publish has no Replay document yet, and the core
    /// fills it when it adopts the input. This only reports whether that is possible, so
    /// the operator hears about a missing Mixing Unit before the picture is expected.
    /// </summary>
    private void EnsureReplayConfiguration(ulong inputId)
    {
        var unit = _session.Units.FirstOrDefault()
            ?? throw new InvalidOperationException(Loc.T("replay.needMixingUnit"));
        if (unit.Width == 0 || unit.Height == 0 || unit.FpsNum == 0 || unit.FpsDen == 0)
            throw new InvalidOperationException(Loc.T("replay.needMixingUnit"));
        var channel = inputId - ReplayChannelBase - 1;
        if (channel >= 26)
            throw new InvalidOperationException("all Replay channels A-Z already exist");
        // A document that already exists keeps it: only the channel for this input is
        // added, and everything else (angles, events, playlists, retention) stays.
        if (string.IsNullOrWhiteSpace(_session.ReplayJson))
        {
            _session.ReplayJson = ReplayModel.NewDocument(unit.Width, unit.Height, unit.FpsNum, unit.FpsDen, channel, inputId);
            _session.Inputs.FirstOrDefault(item => item.Id == inputId)!.Name = $"Replay {(char)('A' + (int)channel)}";
        }
        else
        {
            _session.ReplayJson = ReplayModel.AddChannel(_session.ReplayJson, channel, inputId);
            _session.Inputs.FirstOrDefault(item => item.Id == inputId)!.Name = $"Replay {(char)('A' + (int)channel)}";
        }
        HostLog.Write("INFO", $"replay EnsureReplayConfiguration input={inputId} channel={channel}");
        MixerNative.ThrowIfFailed(MixerNative.ReplayConfigure(_session.ReplayJson), "Replay configure");
    }

    private void RemoveInput_Click(object sender, RoutedEventArgs e)
    {
        if (RejectIfOnAirLock())
            return;
        if (InputList.SelectedItem is not InputEntry input)
        {
            HostMessage.Show(this, Loc.T("msg.selectInputDelete"));
            return;
        }
        if (input.IsBuiltin)
        {
            HostMessage.Show(this, Loc.T("msg.builtinDelete"));
            return;
        }
        if (TryRemoteMutate(MutationJson.DeleteInput(input.Id), Loc.T("msg.selectInputDelete")))
            return;
        if (input.Kind == InputKind.Replay && !RemoveReplayChannel(input.Id))
            return;
        CloseInputPreview(input.Id);
        CloseAudioInput(input.Id);
        MixerApply.DropSource(input.Id);
        MixerNative.FlushAudio(input.Id);
        foreach (var scene in _session.Scenes)
            scene.Layers.RemoveAll(layer => layer.InputId == input.Id);
        foreach (var layout in _session.Multiviews)
        {
            foreach (var tile in layout.Tiles)
            {
                if (tile.Kind == MvSlotKind.Input && tile.SourceId == input.Id)
                {
                    tile.Kind = MvSlotKind.None;
                    tile.SourceId = 0;
                }
            }
            MixerApply.PushMultiview(layout, SelectedUnit.Width, SelectedUnit.Height);
        }
        _session.Overlays.RemoveAll(slot => slot.SourceKind == OverlaySourceKind.Input && slot.SceneGpuId == input.Id);
        foreach (var unit in _session.Units)
        {
            unit.OverlaysOnAir.RemoveAll(id => _session.Overlays.All(slot => slot.Id != id));
            MixerApply.PatchAux(_session, unit);
        }
        foreach (var scene in _session.Scenes)
            MixerApply.TryDefineScene(scene, SceneWidth, SceneHeight);
        _session.Inputs.Remove(input);
        RefreshInputList();
        RebuildMeters();
        RebuildScenes();
        _overlay?.Reload(SelectedUnit);
        RebuildOverlayToggles();
        RebuildStreamToggles();
        TickVideo();
        SessionStore.Publish(_session);
        RefreshReplayUi();
    }

    private bool RemoveReplayChannel(ulong inputId)
    {
        if (string.IsNullOrWhiteSpace(_session.ReplayJson))
            return true;
        using var document = JsonDocument.Parse(_session.ReplayJson);
        var root = document.RootElement;
        var channels = root.TryGetProperty("channels", out var existing)
            ? existing.EnumerateArray()
                .Where(item => !item.TryGetProperty("inputId", out var id) || id.GetUInt64() != inputId)
                .Select(item => item.GetRawText())
                .ToList()
            : [];
        // The channel index is what an animation step cues, and it follows the
        // reserved input id.
        var channelIndex = inputId > ReplayChannelBase
            ? (uint)(inputId - ReplayChannelBase - 1)
            : 0;
        if (channels.Count == 0)
        {
            if (HostMessage.Show(
                    this,
                    "Removing the last Replay input removes its replay settings, events, and playlists from this session. Continue?",
                    "Remove Replay",
                    HostMessageButtons.YesNo,
                    HostMessageIcon.Warning) != HostMessageResult.Yes)
                return false;
            _session.ReplayJson = "";
            // Scene sequences that cued a channel go with Replay: a cue to a channel
            // nobody owns would stop the session loading.
            ReplayCues.ClearAll(_session.Scenes);
            MixerNative.ThrowIfFailed(MixerNative.ReplayConfigure("null"), "Replay configure");
            return true;
        }
        var properties = root.EnumerateObject()
            .Where(property => property.Name != "channels")
            .Select(property => $"\"{property.Name}\":{property.Value.GetRawText()}");
        _session.ReplayJson = "{" + string.Join(",", properties.Append($"\"channels\":[{string.Join(",", channels)}]")) + "}";
        // Only the cues that named this channel are dead.
        ReplayCues.Clear(_session.Scenes, channel: channelIndex);
        MixerNative.ThrowIfFailed(MixerNative.ReplayConfigure(_session.ReplayJson), "Replay configure");
        return true;
    }

    private async void AddScene_Click(object sender, RoutedEventArgs e)
    {
        if (App.IsRemote)
        {
            var draft = new SceneEntry
            {
                Id = _session.NextSceneId,
                Name = $"Scene {_session.NextSceneId}"
            };
            TryRemoteMutate(MutationJson.UpsertScene(draft), Loc.T("chrome.scenes"));
            return;
        }
        var scene = _session.AddScene($"Scene {_session.NextSceneId}");
        MixerApply.TryDefineScene(scene, SceneWidth, SceneHeight);
        RebuildScenes();
        SelectScene(scene);
        await OpenSceneEditor(scene);
        SessionStore.Publish(_session);
    }

    private void DeleteScene(SceneEntry removed)
    {
        if (RejectIfOnAirLock())
            return;
        if (_session.Scenes.Count <= 1)
        {
            HostMessage.Show(this, Loc.T("msg.oneScene"));
            return;
        }
        if (SceneInUse(removed, out var usedBy))
        {
            HostMessage.Show(this, usedBy, Loc.T("chrome.scenes"), HostMessageButtons.Ok, HostMessageIcon.Warning);
            return;
        }
        if (TryRemoteMutate(MutationJson.DeleteScene(removed.Id), Loc.T("msg.selectSceneDelete")))
            return;
        CloseInputPreview(removed.GpuId);
        MixerApply.DestroyScene(removed.GpuId);
        _session.Scenes.Remove(removed);
        foreach (var layout in _session.Multiviews)
        {
            foreach (var tile in layout.Tiles)
            {
                if (tile.Kind == MvSlotKind.Scene && tile.SourceId == removed.GpuId)
                {
                    tile.Kind = MvSlotKind.None;
                    tile.SourceId = 0;
                }
            }
            MixerApply.PushMultiview(layout, SelectedUnit.Width, SelectedUnit.Height);
        }
        _session.Overlays.RemoveAll(slot => slot.SourceKind == OverlaySourceKind.Scene && slot.SceneGpuId == removed.GpuId);
        foreach (var unit in _session.Units)
        {
            unit.OverlaysOnAir.RemoveAll(id => _session.Overlays.All(slot => slot.Id != id));
            MixerApply.PatchAux(_session, unit);
        }
        var fallback = _session.Scenes[0];
        unsafe
        {
            UnitState state = default;
            if (MixerNative.GetUnitState(SelectedUnit.Id, &state) == 0)
            {
                if (state.ProgramSource == removed.GpuId)
                    state.ProgramSource = fallback.GpuId;
                if (state.PreviewSource == removed.GpuId)
                    state.PreviewSource = fallback.GpuId;
                MixerNative.SetUnitState(SelectedUnit.Id, &state);
            }
        }
        RebuildScenes();
        SelectScene(fallback);
        _overlay?.Reload(SelectedUnit);
        RebuildOverlayToggles();
        RebuildStreamToggles();
        SessionStore.Publish(_session);
    }

    private bool SceneInUse(SceneEntry scene, out string message)
    {
        var names = new List<string>();
        foreach (var unit in _session.Units)
        {
            if (!UnitShowsScene(unit, scene))
                continue;
            names.Add(string.IsNullOrWhiteSpace(unit.Name) ? $"Mixing Unit {unit.Id}" : unit.Name);
        }
        // A Replay angle records this scene's composited output, so the scene is not
        // free to delete while the angle names it.
        if (ReplayModel.Parse(_session) is { } replay && replay["angles"] is JsonArray angles)
        {
            foreach (var item in angles)
            {
                if (item is not JsonObject angle
                    || (angle["sceneId"]?.GetValue<ulong>() ?? 0) != scene.Id)
                {
                    continue;
                }
                names.Add("Replay " + (angle["name"]?.GetValue<string>() ?? "angle"));
            }
        }
        message = names.Count == 0
            ? ""
            : Loc.Format("msg.sceneInUse", string.Join(Environment.NewLine, names));
        return names.Count > 0;
    }

    /// <summary>
    /// True when a Replay angle records this mixing unit's program mix, which makes
    /// the unit the wrong thing to delete.
    /// </summary>
    private bool ReplayRecordsUnit(ulong unitId, out string message)
    {
        if (ReplayModel.Parse(_session) is { } replay && replay["angles"] is JsonArray angles)
        {
            foreach (var item in angles)
            {
                if (item is not JsonObject angle)
                    continue;
                var audio = angle["audio"]?.GetValue<string>() ?? "Silent";
                if (audio != "Unit" || (angle["audioUnitId"]?.GetValue<ulong>() ?? 0) != unitId)
                    continue;
                message = Loc.Format("msg.unitReplayAudio", angle["name"]?.GetValue<string>() ?? "");
                return true;
            }
        }
        message = "";
        return false;
    }

    private bool UnitShowsScene(MixingUnitEntry unit, SceneEntry scene)
    {
        if (unit.PreviewSceneId == scene.Id || unit.ProgramSceneId == scene.Id)
            return true;
        if (Application.Current is not App app)
            return false;
        app.Backend.BusSources(unit.Id, out var preview, out var program);
        return preview == scene.GpuId || program == scene.GpuId;
    }

    private async void EditScene_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedScene is not null)
            await OpenSceneEditor(_selectedScene);
    }

    private async Task OpenSceneEditor(SceneEntry scene)
    {
        var now = Environment.TickCount64;
        if (_sceneEditorOpen || now - _sceneEditorGuard < 400)
            return;
        _sceneEditorOpen = true;
        try
        {
            var monitorId = _session.NextMonitorId++;
            var dialog = new SceneEditorWindow(scene, _session, SceneWidth, SceneHeight, monitorId);
            await ModalHost.ShowAsync(this, dialog);
        }
        finally
        {
            _sceneEditorOpen = false;
            _sceneEditorGuard = Environment.TickCount64;
        }
        if (Application.Current is not App appAfter || appAfter.Session is null || _fatalHandled)
            return;
        RefreshSceneList();
        SelectScene(scene);
        RefreshMultiviewLabels();
    }

    private void UnitBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUnitChange || UnitBox.SelectedItem is not MixingUnitEntry unit)
            return;
        _session.SelectedUnitId = unit.Id;
        BindMainVideo();
        ApplyAspect();
        _overlay?.Reload(unit);
        _tbarPresetIndex = 0;
        RebuildTransitions();
        RebuildOverlayToggles();
        RebuildStreamToggles();
        if (!HostRole.IsRemote)
            MixerNative.AudioSetHeadphoneCue(unit.Id);
        SyncSelectedSceneFromMixer();
        RefreshSceneTiles();
    }

    private void OpenSwitcher_Click(object sender, RoutedEventArgs e) =>
        OpenSwitcher(SelectedUnit);

    internal void OpenSwitcher(MixingUnitEntry unit)
    {
        if (_switchers.TryGetValue(unit.Id, out var existing))
        {
            existing.Activate();
            return;
        }
        // WINUI: WinUI has no Owner/Topmost properties; the switcher takes the owner and
        // applies the unit's always-on-top flag itself.
        var window = new SwitcherWindow(unit, unit.AlwaysOnTop ? this : null);
        window.Closed += (_, _) => _switchers.Remove(unit.Id);
        _switchers[unit.Id] = window;
        window.Activate();
    }

    private void CloseSwitcher(ulong unitId)
    {
        if (!_switchers.TryGetValue(unitId, out var window))
            return;
        _switchers.Remove(unitId);
        window.Close();
    }

    private void CloseAllSwitchers()
    {
        foreach (var window in _switchers.Values.ToArray())
            window.Close();
        _switchers.Clear();
    }

    private async void AddUnit_Click(object sender, RoutedEventArgs e)
    {
        if (!PlanGate.CanAddMixingUnit(_session.Units.Count))
        {
            PlanGate.Tip(this, "msg.planMixingUnit");
            return;
        }
        var draft = new MixingUnitEntry
        {
            Id = _session.NextUnitId,
            Name = $"Mixing Unit {_session.NextUnitId}",
            Width = _session.Settings.DefaultWidth,
            Height = _session.Settings.DefaultHeight,
            FpsNum = _session.Settings.MasterFpsNum,
            FpsDen = _session.Settings.MasterFpsDen
        };
        var dialog = new MixingUnitWindow(this, draft);
        if (await ModalHost.ShowAsync(this, dialog) != true)
            return;
        var unit = dialog.Result;
        unit.Id = _session.NextUnitId++;
        if (TryRemoteMutate(MutationJson.UpsertUnit(unit), Loc.T("chrome.mixingUnit")))
            return;
        MixerNative.ThrowIfFailed(MixerNative.CreateUnit(unit.Id, unit.Width, unit.Height), "Create Mixing Unit");
        MixerNative.ThrowIfFailed(
            MixerNative.ConfigureUnit(unit.Id, unit.Width, unit.Height, unit.FpsNum, unit.FpsDen),
            "Configure Mixing Unit");
        MixerNative.AudioUnitBusSet(
            unit.Id,
            (uint)unit.Audio.DeviceKind,
            unit.Audio.DeviceId ?? "",
            unit.Audio.MapLeft,
            unit.Audio.MapRight);
        MixerNative.AudioSetUnitLink(unit.Id, (uint)unit.AudioLink);
        var preview = _session.Scenes.Count > 0 ? _session.Scenes[0].GpuId : MixerNative.Bars;
        var program = _session.Scenes.Count > 1 ? _session.Scenes[1].GpuId : preview;
        MixerApply.PushUnitState(unit.Id, MixerApply.BuildState(unit, program, preview, 0, MixerNative.TransitionFade));
        MixerApply.PushOverlays(_session, unit);
        _session.Units.Add(unit);
        // WINUI: Items.Refresh has no WinUI equivalent; rebinding the source repaints the list.
        UnitBox.ItemsSource = null;
        UnitBox.ItemsSource = _session.Units;
        UnitBox.SelectedItem = unit;
    }

    private async void EditUnit_Click(object sender, RoutedEventArgs e)
    {
        var unit = SelectedUnit;
        var dialog = new MixingUnitWindow(this, unit);
        if (await ModalHost.ShowAsync(this, dialog) != true)
            return;
        unit.Name = dialog.Result.Name;
        unit.Width = dialog.Result.Width;
        unit.Height = dialog.Result.Height;
        unit.FpsNum = dialog.Result.FpsNum;
        unit.FpsDen = dialog.Result.FpsDen;
        unit.Audio = dialog.Result.Audio.Clone();
        unit.AudioLink = dialog.Result.AudioLink;
        if (TryRemoteMutate(MutationJson.UpsertUnit(unit), Loc.T("chrome.mixingUnit")))
            return;
        MixerNative.ThrowIfFailed(
            MixerNative.ConfigureUnit(unit.Id, unit.Width, unit.Height, unit.FpsNum, unit.FpsDen),
            "Configure Mixing Unit");
        MixerNative.AudioUnitBusSet(
            unit.Id,
            (uint)unit.Audio.DeviceKind,
            unit.Audio.DeviceId ?? "",
            unit.Audio.MapLeft,
            unit.Audio.MapRight);
        MixerNative.AudioSetUnitLink(unit.Id, (uint)unit.AudioLink);
        foreach (var scene in _session.Scenes)
            MixerApply.TryDefineScene(scene, unit.Width, unit.Height);
        foreach (var layout in _session.Multiviews)
            MixerApply.PushMultiview(layout, unit.Width, unit.Height);
        // WINUI: Items.Refresh has no WinUI equivalent; rebinding the source repaints the
        // renamed row and the selection is restored, so the change handler stays quiet.
        _suppressUnitChange = true;
        UnitBox.ItemsSource = null;
        UnitBox.ItemsSource = _session.Units;
        UnitBox.SelectedItem = unit;
        _suppressUnitChange = false;
        ApplyAspect();
        if (_switchers.TryGetValue(unit.Id, out var switcher))
            switcher.SyncFromUnit();
    }

    private void DeleteUnit_Click(object sender, RoutedEventArgs e)
    {
        if (RejectIfOnAirLock())
            return;
        if (_session.Units.Count <= 1)
        {
            HostMessage.Show(this, Loc.T("msg.oneUnit"));
            return;
        }
        var unit = SelectedUnit;
        if (ReplayRecordsUnit(unit.Id, out var replayMessage))
        {
            HostMessage.Show(this, replayMessage, Loc.T("replay.windowTitle"), HostMessageButtons.Ok, HostMessageIcon.Warning);
            return;
        }
        if (TryRemoteMutate(MutationJson.DeleteUnit(unit.Id), Loc.T("chrome.delete")))
            return;
        foreach (var output in _session.Outputs.Where(item => item.UnitId == unit.Id).ToArray())
        {
            MixerApply.RemoveOutput(output.Id);
            _session.Outputs.Remove(output);
        }
        MixerNative.ThrowIfFailed(MixerNative.DestroyUnit(unit.Id), "Delete Mixing Unit");
        CloseSwitcher(unit.Id);
        _session.Units.Remove(unit);
        // WINUI: Items.Refresh has no WinUI equivalent; rebinding the source repaints the list.
        UnitBox.ItemsSource = null;
        UnitBox.ItemsSource = _session.Units;
        UnitBox.SelectedIndex = 0;
    }

    private async void SaveSession_Click(object sender, RoutedEventArgs e)
    {
        if (HostRole.IsRemote)
        {
            SaveRemoteSession();
            return;
        }
        var current = SessionStore.CurrentPath();
        if (SessionStore.CanOverwrite(current))
        {
            SaveSessionTo(current!);
            return;
        }
        await SaveSessionAs();
    }

    private void SaveSessionMenu_Click(object sender, RoutedEventArgs e)
    {
        if (HostRole.IsRemote)
            return;
        // WINUI: WPF's ContextMenu becomes a MenuFlyout shown at the same button.
        var menu = new MenuFlyout();
        var saveAs = new MenuFlyoutItem { Text = Loc.T("chrome.saveAs") };
        saveAs.Click += async (_, _) => await SaveSessionAs();
        var export = new MenuFlyoutItem { Text = Loc.T("chrome.export") };
        export.Click += async (_, _) => await ExportSession();
        menu.Items.Add(saveAs);
        menu.Items.Add(export);
        menu.ShowAt(SaveSessionMenuButton);
    }

    private async Task SaveSessionAs()
    {
        var last = SessionStore.CurrentPath() ?? AppPrefs.Current.RecentSessions.FirstOrDefault();
        var name = string.IsNullOrEmpty(last)
            ? "session.eivz"
            : System.IO.Path.GetFileNameWithoutExtension(last) + ".eivz";
        // WINUI: the open/save pickers take an extension list instead of the WPF filter string.
        var path = await FilePicker.PickSaveAsync(this, name, [".eivz"]);
        if (path is null)
            return;
        SaveSessionTo(path);
    }

    private void SaveSessionTo(string path)
    {
        try
        {
            SessionStore.Save(_session, path);
            AppPrefs.Current.RememberSession(path);
            StatusToast.Show(this, Loc.T("msg.saved"));
        }
        catch (Exception ex)
        {
            HostMessage.Show(this, ex.Message, Loc.T("action.Save session"));
        }
    }

    private void SaveRemoteSession()
    {
        if (Application.Current is not App { Backend: RemoteEivizBackend remote } || !remote.Connected)
            return;
        try
        {
            using var payload = JsonDocument.Parse(MixerRemote.SaveSessionJson(remote.Handle));
            var path = payload.RootElement.TryGetProperty("path", out var pathEl)
                ? pathEl.GetString() ?? ""
                : "";
            var history = payload.RootElement.TryGetProperty("historyCount", out var countEl)
                ? countEl.GetUInt32()
                : 0;
            StatusToast.Show(this, Loc.Format("msg.remoteSaved", path, history));
        }
        catch (Exception ex)
        {
            HostMessage.Show(this, ex.Message, Loc.T("action.Save session"));
        }
    }

    private async Task ExportSession()
    {
        var last = SessionStore.CurrentPath() ?? AppPrefs.Current.RecentSessions.FirstOrDefault();
        var name = string.IsNullOrEmpty(last)
            ? "session.eivzx"
            : System.IO.Path.GetFileNameWithoutExtension(last) + ".eivzx";
        // WINUI: the open/save pickers take an extension list instead of the WPF filter string.
        var path = await FilePicker.PickSaveAsync(this, name, [".eivzx"]);
        if (path is null)
            return;
        try
        {
            SessionStore.Export(_session, path);
            AppPrefs.Current.RememberSession(path);
        }
        catch (Exception ex)
        {
            HostMessage.Show(this, ex.Message, Loc.T("action.Export session"));
        }
    }

    private void NewSession_Click(object sender, RoutedEventArgs e)
    {
        if (RejectIfOnAirLock())
            return;
        MixerNative.SessionClearCurrent();
        ((App)Application.Current).ReloadSession(Session.Default());
    }

    private async void LoadSession_Click(object sender, RoutedEventArgs e)
    {
        if (RejectIfOnAirLock())
            return;
        // WINUI: the open/save pickers take an extension list instead of the WPF filter string.
        var path = await FilePicker.PickOpenAsync(this, [".eivz", ".eivzx"]);
        if (path is null)
            return;
        uint? historyIndex = null;
        try
        {
            var entries = SessionHistoryDialog.Parse(MixerNative.SessionHistoryText(path));
            if (entries.Count > 0)
            {
                var picker = new SessionHistoryDialog(entries, this);
                if (await ModalHost.ShowAsync(this, picker) != true)
                    return;
                historyIndex = picker.HistoryIndex;
            }
        }
        catch (Exception ex)
        {
            HostMessage.Show(this, ex.Message, Loc.T("msg.loadSession"));
            return;
        }
        await LoadSessionFrom(path, historyIndex);
    }

    private async void LoadLastSession_Click(object sender, RoutedEventArgs e)
    {
        if (RejectIfOnAirLock())
            return;
        var last = AppPrefs.Current.ExistingSessions().FirstOrDefault();
        if (string.IsNullOrEmpty(last))
        {
            HostMessage.Show(this, Loc.T("msg.noLastSession"), Loc.T("chrome.loadLast"));
            return;
        }
        await LoadSessionFrom(last);
    }

    private async void RelinkMedia_Click(object sender, RoutedEventArgs e)
    {
        var directory = await PickRelinkDirectory();
        if (string.IsNullOrEmpty(directory))
            return;
        var dirs = new[] { directory };
        var before = _session.Inputs.ToDictionary(input => input.Id, input => input.PathOrAddress);
        int updated;
        if (TryRemoteMutate(MutationJson.RelinkMedia(dirs), Loc.T("input.relinkFolder")))
        {
            updated = _session.Inputs.Count(input =>
                before.TryGetValue(input.Id, out var path) && path != input.PathOrAddress);
        }
        else
        {
            updated = SessionStore.RelinkMissingMedia(_session, dirs);
            SessionStore.Publish(_session);
            RefreshInputList();
        }
        HostMessage.Show(this, Loc.Format("msg.relinked", updated), Loc.T("input.relinkFolder"));
    }

    private async void RelinkInputFile_Click(object sender, RoutedEventArgs e)
    {
        if (InputList.SelectedItem is not InputEntry input
            || input.Kind is not (InputKind.Still or InputKind.Video))
        {
            HostMessage.Show(this, Loc.T("msg.selectInputRelink"));
            return;
        }
        var path = await PickRelinkFile(input);
        if (string.IsNullOrEmpty(path))
            return;
        if (HostRole.IsRemote)
        {
            input.PathOrAddress = path;
            RemoteMutate(MutationJson.UpsertInput(input), Loc.T("input.relinkFile"));
            return;
        }
        if (!SessionStore.RelinkInput(input, path))
            return;
        SessionStore.Publish(_session);
        RefreshInputList();
        HostMessage.Show(this, Loc.Format("msg.relinked", 1), Loc.T("input.relinkFile"));
    }

    private async Task<string?> PickRelinkDirectory()
    {
        if (HostRole.IsRemote)
        {
            var prompt = new RelinkMediaDialog(owner: this);
            return await ModalHost.ShowAsync(this, prompt) == true ? prompt.Directory : null;
        }
        // WINUI: the folder picker has no Title, so the same label becomes the commit text.
        return await FilePicker.PickFolderAsync(this, Loc.T("input.relinkFolder"));
    }

    internal async Task<string?> PickRelinkFile(InputEntry input, Window? owner = null)
    {
        owner ??= this;
        if (HostRole.IsRemote)
        {
            var prompt = new RelinkMediaDialog(Loc.T("input.relinkFile"), Loc.T("input.relinkFileHost"), owner);
            return await ModalHost.ShowAsync(owner, prompt) == true ? prompt.Directory : null;
        }
        // WINUI: the open picker takes an extension list instead of the WPF filter string, and
        // the dialog title the WPF picker had becomes the commit button text.
        var extensions = input.Kind == InputKind.Still
            ? new[] { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff" }
            : new[] { ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".mxf" };
        return await FilePicker.PickOpenAsync(owner, extensions, commitButtonText: Loc.T("input.relinkFile"));
    }

    private async Task LoadSessionFrom(string path, uint? historyIndex = null)
    {
        if (RejectIfOnAirLock())
            return;
        try
        {
            if (historyIndex is null && SessionStore.FileHasAssets(path))
            {
                // WINUI: out parameters cannot cross an await, so the import reports a tuple.
                var (ok, imported, dest) = await TryImportExport(path);
                if (!ok)
                    return;
                ((App)Application.Current).ReloadSession(imported);
                AppPrefs.Current.RememberSession(dest);
                return;
            }
            ((App)Application.Current).ReloadSession(SessionStore.Load(path, historyIndex));
            AppPrefs.Current.RememberSession(path);
        }
        catch (Exception ex)
        {
            HostMessage.Show(this, ex.Message, Loc.T("msg.loadSession"));
        }
    }

    private async Task<(bool Ok, Session Imported, string Dest)> TryImportExport(string exportPath)
    {
        var prompt = new ImportExportDialog(exportPath, this);
        if (await ModalHost.ShowAsync(this, prompt) != true)
            return (false, null!, "");
        var session = SessionStore.Import(exportPath, prompt.SessionPath, prompt.MediaDirectory);
        return (true, session, prompt.SessionPath);
    }

    internal async Task PromptMissingMedia()
    {
        if (HostRole.IsRemote)
            return;
        var missing = SessionStore.MissingMedia(_session);
        if (missing.Count == 0)
            return;
        var dialog = new MissingMediaDialog(_session, this);
        await ModalHost.ShowAsync(this, dialog);
        SessionStore.Publish(_session);
        RefreshInputList();
    }

    private void ShowInputInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (InputList.SelectedItem is not InputEntry input)
            return;
        ShowPathInExplorer(input.PathOrAddress);
    }

    internal static void ShowPathInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        var target = path.Trim();
        if (!File.Exists(target) && !Directory.Exists(target))
        {
            var parent = Path.GetDirectoryName(target);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
                return;
            target = parent;
        }
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = Directory.Exists(target) ? $"\"{target}\"" : $"/select,\"{target}\"",
            UseShellExecute = true
        });
    }

    internal void CloseOwnedSurfaces()
    {
        _overlay?.Close();
        _resourcesWindow?.Close();
        _logWindow?.Close();
        CloseAllSwitchers();
        foreach (var window in _multiviews.ToArray())
            window.Close();
        foreach (var preview in _inputPreviews.Values.ToArray())
            preview.Close();
        foreach (var audio in _audioInputs.Values.ToArray())
            audio.Close();
        PreviewHost.AutoAttach = false;
        ProgramHost.AutoAttach = false;
        MainMultiviewHost.AutoAttach = false;
        PreviewHost.ReleaseNative();
        ProgramHost.ReleaseNative();
        MainMultiviewHost.ReleaseNative();
        foreach (var tile in ScenePanel.Children.OfType<SceneTile>())
            tile.SetThumbWanted(false);
    }

    private async void Preferences_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PreferencesWindow(this);
        if (await ModalHost.ShowAsync(this, dialog) != true)
            return;
        var app = (App)Application.Current;
        if (dialog.RendererChanged)
            app.ReloadSession(_session);
        else if (HostRole.IsRemote && dialog.RemoteOmtDecodeChanged)
        {
            BindMainVideo();
            app.Backend.SyncPublishedVideo();
        }
        // Bind address, port, token, and media directory are host-owned; Preferences is
        // where they change, so this is where they take effect. The call is a no-op when
        // none of them moved.
        if (!HostRole.IsRemote)
            App.ApplyVmixApi();
    }

    private async void Settings_Click(object sender, RoutedEventArgs e) => await OpenSettings(0);

    internal async Task OpenSettings(int category)
    {
        var dialog = new SettingsWindow(this, _session, category);
        if (await ModalHost.ShowAsync(this, dialog) != true)
            return;
        if (App.IsRemote)
        {
            var merged = _session.Settings.Clone();
            SessionSettings.ApplyChanges(merged, dialog.OpenedWith, dialog.Settings);
            RemoteMutate(
                MutationJson.SetSettings(
                    merged,
                    dialog.Outputs,
                    dialog.Headphone,
                    dialog.HeadphoneCopyMonitor,
                    dialog.NextOutputId,
                    dialog.StreamEncoders,
                    dialog.NextStreamEncoderId),
                Loc.T("chrome.settings"));
            return;
        }
        var restartMedia = _session.Settings.InternalColorFormat != dialog.Settings.InternalColorFormat
            || _session.Settings.FrameBufferFrames != dialog.Settings.FrameBufferFrames;
        // Apply only what this dialog changed; see SessionSettings.ApplyChanges.
        SessionSettings.ApplyChanges(_session.Settings, dialog.OpenedWith, dialog.Settings);
        AppPrefs.Current.NativeApiEnabled = _session.Settings.NativeApiEnabledValue;
        AppPrefs.Current.NativeApiPort = _session.Settings.NativeApiPort;
        AppPrefs.Current.Save();
        BusTheme.PushMultiviewLabels(_session);
        ApplyBusColors();
        RefreshSceneTiles();
        RebuildTransitions();
        foreach (var window in _switchers.Values)
            window.ApplyBusColors();
        _session.HeadphoneCopyMonitor = dialog.HeadphoneCopyMonitor;
        _session.Headphone = dialog.Headphone.Clone();
        AudioGraphSync.Push(_session);
        MixerNative.ThrowIfFailed(
            MixerNative.SetFrameBuffer(_session.Settings.FrameBufferFrames),
            "Set frame buffer");
        MixerNative.ThrowIfFailed(
            MixerNative.SetRebarOptimization(_session.Settings.RebarOptimizationEnabled ? 1u : 0u),
            "Set ReBAR optimization");
        MixerNative.ThrowIfFailed(
            MixerNative.SetNdiGpuUpload(_session.Settings.NdiGpuUploadEnabled ? 1u : 0u),
            "Set NDI GPU upload");
        foreach (var layout in _session.Multiviews)
        {
            layout.PushPresentInterval(_session.Settings);
            MixerApply.PushMultiview(layout, SelectedUnit.Width, SelectedUnit.Height);
        }
        foreach (var window in _multiviews)
            window.SyncPresentInterval();
        PushScenePresentIntervals();
        MixerNative.VideoFormat = _session.Settings.InternalColorFormat == InternalColorFormat.Bgra
            ? MixerNative.FormatBgra
            : MixerNative.FormatUyvy;
        if (restartMedia)
            RestartMediaPumps();
        _session.StreamEncoders.Clear();
        foreach (var encoder in dialog.StreamEncoders)
            _session.StreamEncoders.Add(encoder.Clone());
        _session.NextStreamEncoderId = dialog.NextStreamEncoderId;
        ApplyOutputs(dialog.Outputs);
        RebuildMeters();
        App.ApplyVmixApi();
        SessionStore.Publish(_session);
    }

    private void RestartMediaPumps()
    {
        foreach (var input in _session.Inputs)
        {
            if (string.IsNullOrWhiteSpace(input.PathOrAddress))
                continue;
            if (input.Kind == InputKind.Video)
            {
                var playing = input.VideoStartsPlaying;
                var position = 0L;
                if (TryVideoInfo(input.Id, out var info))
                {
                    playing = info.Playing != 0;
                    position = info.PositionHns;
                }
                MixerApply.StartVideo(
                    input.Id,
                    input.PathOrAddress,
                    input.VideoLoop,
                    playing,
                    input.FrameBufferFrames,
                    position,
                    decodePath: input.DecodePath);
            }
            else if (input.Kind == InputKind.UVC)
                MixerApply.StartUvc(input.Id, input.PathOrAddress, input.CaptureWidth, input.CaptureHeight, input.CaptureFpsNum, input.CaptureFpsDen, input.FrameBufferFrames, decodePath: input.DecodePath);
            else if (input.Kind == InputKind.Desktop)
                MixerApply.StartDesktop(
                    input.Id,
                    input.PathOrAddress,
                    input.DesktopCursor,
                    input.CaptureFpsNum == 0 ? 60u : input.CaptureFpsNum,
                    input.CaptureFpsDen == 0 ? 1u : input.CaptureFpsDen,
                    input.FrameBufferFrames);
        }
    }

    internal void RemoteMutate(string json, string title, bool reloadDocument = true)
    {
        if (!App.IsRemote || Application.Current is not App app)
            return;
        var backend = app.Backend;
        var dispatcher = DispatcherQueue;
        Task.Run(() =>
        {
            var revision = backend.Revision;
            var ok = backend.Mutate(json, revision, out var error);
            // WINUI: Dispatcher.BeginInvoke becomes DispatcherQueue.TryEnqueue.
            dispatcher.TryEnqueue(() =>
            {
                if (reloadDocument)
                    backend.Poll();
                else if (backend is RemoteEivizBackend remote)
                    remote.AcknowledgeDocument();
                if (!ok)
                    HostMessage.Show(this, error, title);
            });
        });
    }

    private bool TryRemoteMutate(string json, string title)
    {
        if (!App.IsRemote)
            return false;
        RemoteMutate(json, title);
        return true;
    }

    private void ApplyOutputs(IReadOnlyList<OutputEntry> outputs)
    {
        var next = outputs.ToList();
        var previous = _session.Outputs.ToList();
        var nextIds = next.Select(item => item.Id).ToHashSet();
        foreach (var existing in previous.Where(item => !nextIds.Contains(item.Id)))
        {
            if (existing.Transport == OutputTransport.Rtmp)
                continue;
            MixerApply.RemoveOutput(existing.Id);
        }
        foreach (var output in next)
        {
            if (output.Transport == OutputTransport.Rtmp)
                continue;
            if (output.Transport == OutputTransport.DeckLink && !PlanGate.DeckLinkOutput)
            {
                MixerApply.RemoveOutput(output.Id);
                continue;
            }
            var prior = previous.FirstOrDefault(item => item.Id == output.Id);
            if (prior is not null && SameOutput(prior, output))
                continue;
            if (prior is not null)
                MixerApply.RemoveOutput(output.Id);
            if (!output.Enabled)
                continue;
            if (output.Transport is OutputTransport.Omt or OutputTransport.Ndi)
            {
                MixerApply.TryAddOutput(output);
                continue;
            }
            try
            {
                MixerApply.AddOutput(output);
            }
            catch (Exception ex)
            {
                HostMessage.Show(this, ex.Message, Loc.T("msg.output"));
            }
        }
        _session.Outputs.Clear();
        foreach (var output in next)
            _session.Outputs.Add(output);
    }

    private static bool SameOutput(OutputEntry left, OutputEntry right) =>
        left.Id == right.Id
        && left.Name == right.Name
        && left.Transport == right.Transport
        && left.SourceKind == right.SourceKind
        && left.SourceId == right.SourceId
        && left.UnitId == right.UnitId
        && left.UseGpu == right.UseGpu
        && left.Enabled == right.Enabled
        && left.AudioUnitId == right.AudioUnitId
        && left.SkipEncodeWhenNoReceivers == right.SkipEncodeWhenNoReceivers
        && left.Width == right.Width
        && left.Height == right.Height
        && left.FpsNum == right.FpsNum
        && left.FpsDen == right.FpsDen
        && left.DecklinkDevice == right.DecklinkDevice
        && left.DecklinkMode == right.DecklinkMode
        && left.DecklinkExternalKey == right.DecklinkExternalKey
        && left.RtmpUrl == right.RtmpUrl
        && left.RtmpSecretRef == right.RtmpSecretRef
        && left.StreamEncoderId == right.StreamEncoderId;
}