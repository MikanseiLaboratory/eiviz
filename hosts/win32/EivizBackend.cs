using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.UI.Xaml;
using Eiviz.Host.Interop;
using Eiviz.Host.Media;
using Eiviz.Host.Preview;

using Eiviz.Host.I18n;

namespace Eiviz.Host;

internal enum HostConnectionMode
{
    Local,
    Remote
}

internal readonly record struct PublishedVideoOutput(
    ulong Id,
    string Name,
    OutputTransport Transport,
    OutputSourceKind SourceKind,
    ulong UnitId,
    ulong SourceId);

internal interface IEivizBackend
{
    bool IsRemote { get; }
    bool Connected { get; }
    bool CanPreviewInputs { get; }
    bool CanShowSceneThumbs { get; }
    ulong Revision { get; }
    string StatusText { get; }
    event Action? Changed;
    void Poll();
    bool Cut(ulong unitId, bool swap);
    bool Preview(ulong unitId, ulong sceneGpuId);
    bool Auto(ulong unitId, MixingUnitEntry unit, TransitionPreset preset);
    bool SetMix(ulong unitId, float mix, TransitionPreset? preset);
    bool OverlayAuto(ulong unitId, ulong overlayId, uint durationMs, bool toOn);
    /// <summary>
    /// Replay transport. Local mode keeps the mark bookkeeping in the host, which
    /// is why the mark calls return values; in remote mode the core owns it and
    /// the mark calls return null.
    /// </summary>
    bool ReplayRecord(bool on);
    ulong? ReplayMarkIn();
    /// <summary>
    /// Takes the Mark Out. <c>created</c> carries the event when the host owns the
    /// mark; in remote mode the core creates it and the session document brings it
    /// back, so <c>created</c> stays null and the return value alone says whether
    /// the mark was taken. <c>false</c> means it was refused and the range stays
    /// open for another try.
    /// </summary>
    bool ReplayMarkOut(string name, out (string Uuid, ulong InFrame, ulong OutFrame)? created);
    bool ReplayCue(uint channel, string clipUid);
    bool ReplayTransport(uint channel, bool playing, int speedMilli, long seekFrame);
    bool ReplayJumpToNow(uint channel);
    /// <summary>Turns looping on or off for a channel's playlist.</summary>
    bool ReplayLoop(uint channel, bool on);
    /// <summary>Keeps the last clip running past its out point, or stops at it again.</summary>
    bool ReplayHoldLast(uint channel, bool on);

    /// <summary>Moves a channel by whole frames inside the clip it is playing.</summary>
    bool ReplayStep(uint channel, int delta);

    /// <summary>
    /// Measures the machine that owns the mixer: encoder throughput and drive speed, from
    /// which the Replay settings show how many angles fit. Returns the mixer JSON, or null
    /// when the measurement could not run (a remote or disconnected session).
    /// </summary>
    string? BenchmarkCapacity(string path, uint width, uint height);

    /// <summary>
    /// Where a replay channel is playing. Stepping and the waveform playhead need it:
    /// the recorder's frame says nothing about what the channel is showing.
    /// </summary>
    MixerReplayChannelState? ReplayChannelState(uint channel);
    /// <summary>Recorded frame range of one angle, or null when it has none.</summary>
    (ulong First, ulong Last)? ReplayAngleRange(uint angleId);
    /// <summary>MP4 export of recorded segments. Returns the progress JSON.</summary>
    bool ReplayExportStart(string json, out string error);
    string ReplayExportProgress();
    bool ReplayExportCancel();
    bool SceneGoTo(ulong sceneId, ulong stateId);
    bool SceneSequence(ulong sceneId, ulong sequenceId, uint op);
    bool VideoPlay(ulong inputId, bool playing);
    bool VideoLoop(ulong inputId, bool looping);
    bool VideoSeek(ulong inputId, long positionHns);
    bool Mutate(string json, ulong expectedRevision, out string error);
    bool UploadMedia(string path, string kind, string name, bool videoLoop, ulong expectedRevision, out string error);

    /// Blocking network I/O must not run on the UI thread; implementations that talk to a remote
    /// mixer override this to move the transfer to the thread pool.
    async Task<(bool Ok, string Error)> UploadMediaAsync(
        string path, string kind, string name, bool videoLoop, ulong expectedRevision)
    {
        var ok = UploadMedia(path, kind, name, videoLoop, expectedRevision, out var error);
        return (ok, error);
    }

    string Discover(string kind, string query);
    bool TryGetMix(ulong unitId, out float mix);
    void BusSources(ulong unitId, out ulong previewGpuId, out ulong programGpuId);
    IReadOnlyDictionary<ulong, (float L, float R)> Peaks { get; }
    void SetBusGain(ulong busId, float gain, bool mute);
    void SetInputGain(ulong inputId, IReadOnlyList<ulong> units, float gain, bool mute);
    IReadOnlyList<PublishedVideoOutput> PublishedOutputs();
    void BindPreviewProgram(VideoSurface preview, VideoSurface program, ulong unitId);
    void BindMainMultiview(VideoSurface host);
    void BindMultiview(VideoSurface host, MultiviewLayout layout);
    void SyncPublishedVideo();
    void Dispose();
}

internal static class MutationJson
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new InputKindJsonConverter(), new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static readonly JsonSerializerOptions DocumentJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new InputKindJsonConverter(), new JsonStringEnumConverter() }
    };

    public static string SetSceneLayers(ulong sceneId, IEnumerable<SceneLayer> layers) =>
        JsonSerializer.Serialize(new { kind = "setSceneLayers", sceneId, layers }, Json);

    public static string UpsertScene(SceneEntry scene) =>
        JsonSerializer.Serialize(new { kind = "upsertScene", scene = SceneDto.FromPublic(scene) }, Json);

    public static string UpsertOverlay(OverlaySlot slot) =>
        JsonSerializer.Serialize(new
        {
            kind = "upsertOverlay",
            slot = new
            {
                id = slot.Id,
                sceneGpuId = slot.SceneGpuId,
                x = slot.X,
                y = slot.Y,
                width = slot.Width,
                height = slot.Height,
                opacity = slot.Opacity,
                z = slot.Z,
                transitionKind = slot.TransitionKind,
                durationValue = slot.DurationValue,
                durationUnit = slot.DurationUnit,
                audioFollow = slot.AudioFollow,
                sourceKind = slot.SourceKind == OverlaySourceKind.Input ? 1u : 0u,
                locked = slot.Locked,
                hidden = slot.Hidden,
                sizeLinked = slot.SizeLinked,
                cropX = slot.CropX,
                cropY = slot.CropY,
                cropWidth = slot.CropWidth,
                cropHeight = slot.CropHeight,
                easing = slot.Easing,
                bezier = slot.Bezier
            }
        }, Json);

    public static string DeleteOverlay(ulong id) =>
        JsonSerializer.Serialize(new { kind = "deleteOverlay", id }, Json);

    public static string UpsertInput(InputEntry input) =>
        JsonSerializer.Serialize(new { kind = "upsertInput", input = InputWire.From(input) }, Json);

    public static string DeleteInput(ulong id) =>
        JsonSerializer.Serialize(new { kind = "deleteInput", id }, Json);

    public static string RelinkMedia(IReadOnlyList<string> directories) =>
        JsonSerializer.Serialize(new { kind = "relinkMedia", directories }, Json);

    public static string DeleteScene(ulong id) =>
        JsonSerializer.Serialize(new { kind = "deleteScene", id }, Json);

    public static string UpsertUnit(MixingUnitEntry unit) =>
        JsonSerializer.Serialize(new { kind = "upsertUnit", unit }, Json);

    public static string DeleteUnit(ulong id) =>
        JsonSerializer.Serialize(new { kind = "deleteUnit", id }, Json);

    public static string UpsertMultiview(MultiviewLayout layout)
    {
        layout.EnsureTiles();
        return JsonSerializer.Serialize(new
        {
            kind = "upsertMultiview",
            layout = new
            {
                id = layout.Id,
                name = layout.Name,
                previewUnitId = layout.PreviewUnitId,
                programUnitId = layout.ProgramUnitId,
                presentInterval = layout.PresentInterval,
                tiles = layout.Tiles.Select(tile => new
                {
                    kind = tile.Kind.ToString(),
                    sourceId = tile.SourceId,
                    labelFollow = tile.LabelFollow,
                    label = tile.Label ?? ""
                }),
                template = layout.Template.ToString(),
                previewLabelFollow = layout.PreviewLabelFollow,
                previewLabel = layout.PreviewLabel ?? "",
                programLabelFollow = layout.ProgramLabelFollow,
                programLabel = layout.ProgramLabel ?? "",
                labelAnchor = layout.LabelAnchor?.ToString(),
                labelSize = layout.LabelSize,
                labelUnit = layout.LabelUnit?.ToString(),
                alwaysOnTop = layout.AlwaysOnTop
            }
        }, Json);
    }

    public static string DeleteMultiview(ulong id) =>
        JsonSerializer.Serialize(new { kind = "deleteMultiview", id }, Json);

    public static string SetSettings(
        SessionSettings settings,
        IEnumerable<OutputEntry> outputs,
        HeadphoneEntry headphone,
        bool headphoneCopyMonitor,
        ulong nextOutputId,
        IEnumerable<StreamEncoderEntry>? streamEncoders = null,
        ulong nextStreamEncoderId = 0) =>
        JsonSerializer.Serialize(new SetSettingsWire
        {
            Settings = settings,
            Outputs = outputs,
            Headphone = headphone,
            HeadphoneCopyMonitor = headphoneCopyMonitor,
            NextOutputId = nextOutputId,
            StreamEncoders = streamEncoders,
            NextStreamEncoderId = nextStreamEncoderId
        }, DocumentJson);

    private sealed class SetSettingsWire
    {
        public string Kind { get; set; } = "setSettings";
        public SessionSettings Settings { get; set; } = new();
        public IEnumerable<OutputEntry> Outputs { get; set; } = [];
        public HeadphoneEntry Headphone { get; set; } = new();
        public bool HeadphoneCopyMonitor { get; set; }
        public ulong NextOutputId { get; set; }
        public IEnumerable<StreamEncoderEntry>? StreamEncoders { get; set; }
        public ulong NextStreamEncoderId { get; set; }
    }

    private sealed class InputWire
    {
        public ulong Id { get; set; }
        public string Guid { get; set; } = "";
        public string Name { get; set; } = "";
        public InputKind Kind { get; set; }
        public string? PathOrAddress { get; set; }
        public float ColorR { get; set; }
        public float ColorG { get; set; }
        public float ColorB { get; set; }
        public bool Scroll { get; set; }
        public float ToneHz { get; set; }
        public float ToneLevelDbfs { get; set; } = -20;
        public List<ulong> AudioUnits { get; set; } = [];
        public float Gain { get; set; } = 1;
        public bool Mute { get; set; }
        public bool UseGpu { get; set; }
        public bool OmtDecodeExact { get; set; }
        public uint FrameBufferFrames { get; set; } = 1;
        public BandwidthSave BandwidthSave { get; set; }
        public bool KeepFullOnMultiview { get; set; }
        public OmtQuality OmtQuality { get; set; }
        public NdiQualityPolicy NdiQualityPolicy { get; set; } = NdiQualityPolicy.ProgramPreview;
        public bool VideoLoop { get; set; } = true;
        public VideoPlayWhen VideoPlayWhen { get; set; }
        public VideoTriggerWhen VideoRestartWhen { get; set; }
        public VideoTriggerWhen VideoPauseWhen { get; set; }
        public uint CaptureWidth { get; set; }
        public uint CaptureHeight { get; set; }
        public uint CaptureFpsNum { get; set; }
        public uint CaptureFpsDen { get; set; }
        public bool DesktopCursor { get; set; } = true;
        public List<string> Tags { get; set; } = [];
        public MixSource MixSource { get; set; }
        public ulong MixTargetId { get; set; }
        public AudioCaptureMode AudioCaptureMode { get; set; } = AudioCaptureMode.Mic;
        public AudioDeviceKind AudioDeviceKind { get; set; } = AudioDeviceKind.None;
        public string AudioDeviceId { get; set; } = "";
        public int AudioMapLeft { get; set; }
        public int AudioMapRight { get; set; } = 1;
        public string AudioProcessExe { get; set; } = "";
        public string AudioProcessAumid { get; set; } = "";
        public string DecklinkMode { get; set; } = "";

        public static InputWire From(InputEntry input) => new()
        {
            Id = input.Id,
            Guid = input.Guid,
            Name = input.Name,
            Kind = input.Kind,
            PathOrAddress = input.PathOrAddress,
            ColorR = input.ColorR,
            ColorG = input.ColorG,
            ColorB = input.ColorB,
            Scroll = input.Scroll,
            ToneHz = input.ToneHz,
            ToneLevelDbfs = input.ToneLevelDbfs,
            AudioUnits = input.Kind == InputKind.Mix ? [] : [.. input.AudioUnits],
            Gain = input.Gain,
            Mute = input.Mute,
            UseGpu = input.UseGpu,
            OmtDecodeExact = input.OmtDecodeExact,
            FrameBufferFrames = input.FrameBufferFrames,
            BandwidthSave = input.BandwidthSave,
            KeepFullOnMultiview = input.KeepFullOnMultiview,
            OmtQuality = input.OmtQuality,
            NdiQualityPolicy = input.NdiQualityPolicy,
            VideoLoop = input.VideoLoop,
            VideoPlayWhen = input.VideoPlayWhen,
            VideoRestartWhen = input.VideoRestartWhen,
            VideoPauseWhen = input.VideoPauseWhen,
            CaptureWidth = input.CaptureWidth,
            CaptureHeight = input.CaptureHeight,
            CaptureFpsNum = input.CaptureFpsNum,
            CaptureFpsDen = input.CaptureFpsDen,
            DesktopCursor = input.DesktopCursor,
            Tags = [.. input.Tags],
            MixSource = input.MixSource,
            MixTargetId = input.MixTargetId,
            AudioCaptureMode = input.AudioCaptureMode,
            AudioDeviceKind = input.AudioDeviceKind,
            AudioDeviceId = input.AudioDeviceId,
            AudioMapLeft = input.AudioMapLeft,
            AudioMapRight = input.AudioMapRight,
            AudioProcessExe = input.AudioProcessExe,
            AudioProcessAumid = input.AudioProcessAumid,
            DecklinkMode = input.Kind == InputKind.DeckLink ? input.DecklinkMode : ""
        };
    }

    private sealed class SceneDto
    {
        public ulong Id { get; set; }
        public string Name { get; set; } = "";
        public List<SceneLayer> Layers { get; set; } = [];
        public List<string> Tags { get; set; } = [];
        public List<SceneState> States { get; set; } = [];
        public List<SceneSequence> Sequences { get; set; } = [];
        public SceneCamera Camera { get; set; } = new();

        public static SceneDto FromPublic(SceneEntry scene) => new()
        {
            Id = scene.Id,
            Name = scene.Name,
            Layers = [.. scene.Layers],
            Tags = [.. scene.Tags],
            States = [.. scene.States],
            Sequences = [.. scene.Sequences],
            Camera = scene.Camera
        };
    }
}

internal sealed class LocalEivizBackend : IEivizBackend
{
    private ulong _after;
    public bool IsRemote => false;
    public bool Connected => true;
    public bool CanPreviewInputs => true;
    public bool CanShowSceneThumbs => true;
    public ulong Revision { get; private set; }
    public string StatusText => "";
    public event Action? Changed;

    public void Poll()
    {
        var text = MixerNative.PollEventsText(_after);
        if (string.IsNullOrEmpty(text))
            return;
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (!doc.RootElement.TryGetProperty("events", out var events))
                return;
            var changed = false;
            foreach (var item in events.EnumerateArray())
            {
                if (item.TryGetProperty("sequence", out var seq))
                    _after = Math.Max(_after, seq.GetUInt64());
                if (item.TryGetProperty("revision", out var rev))
                    Revision = Math.Max(Revision, rev.GetUInt64());
                var kind = item.TryGetProperty("kind", out var k) ? k.GetString() : "";
                if (kind is "SessionChanged" or "Lag")
                    changed = true;
            }
            if (!changed || Application.Current is not App app)
                return;
            var json = MixerNative.SnapshotText();
            if (string.IsNullOrEmpty(json))
                return;
            var next = SessionStore.FromJson(json);
            next.SelectedUnitId = app.Session.SelectedUnitId;
            app.ReplaceDocument(next);
            Changed?.Invoke();
        }
        catch
        {
            var json = MixerNative.SnapshotText();
            if (string.IsNullOrEmpty(json) || Application.Current is not App app)
                return;
            try
            {
                var next = SessionStore.FromJson(json);
                next.SelectedUnitId = app.Session.SelectedUnitId;
                app.ReplaceDocument(next);
                Changed?.Invoke();
            }
            catch
            {
                // Keep the last good document when snapshot JSON is unusable.
            }
        }
    }

    public bool Cut(ulong unitId, bool swap) => MixerApply.CutLocal(unitId, swap);
    public bool Preview(ulong unitId, ulong sceneGpuId) => MixerApply.PreviewLocal(unitId, sceneGpuId);
    public bool Auto(ulong unitId, MixingUnitEntry unit, TransitionPreset preset) =>
        MixerApply.AutoLocal(unitId, unit, preset);
    public bool SetMix(ulong unitId, float mix, TransitionPreset? preset) =>
        MixerApply.SetMixLocal(unitId, mix, preset);

    public bool OverlayAuto(ulong unitId, ulong overlayId, uint durationMs, bool toOn)
    {
        if (Application.Current is not App app)
            return false;
        var slot = app.Session.Overlays.FirstOrDefault(item => item.Id == overlayId);
        if (slot is null || app.Session.Units.All(item => item.Id != unitId))
            return false;
        unsafe
        {
            var desc = OverlayDescFrom(slot);
            var frames = app.Session.Settings.FramesFor(durationMs, MixerNative.DurationMs);
            var curve = new EivizCurve
            {
                Kind = slot.Easing,
                X1 = slot.Bezier?.X1 ?? 0,
                Y1 = slot.Bezier?.Y1 ?? 0,
                X2 = slot.Bezier?.X2 ?? 1,
                Y2 = slot.Bezier?.Y2 ?? 1
            };
            return MixerNative.OverlayAuto(unitId, toOn ? 1u : 0u, frames, &desc, &curve) == 0;
        }
    }

    public bool SceneGoTo(ulong sceneId, ulong stateId) =>
        MixerNative.SceneGoTo(MixerNative.SceneGpuId(sceneId), stateId) == 0;

    public bool ReplayRecord(bool on) => MixerNative.ReplayRecord(on ? 1u : 0u) == 0;

    public ulong? ReplayMarkIn()
    {
        unsafe
        {
            ulong frame = 0;
            return MixerNative.ReplayMarkIn(&frame) == 0 ? frame : null;
        }
    }

    public bool ReplayMarkOut(string name, out (string Uuid, ulong InFrame, ulong OutFrame)? created)
    {
        _ = name;
        created = null;
        unsafe
        {
            ulong inFrame = 0;
            ulong outFrame = 0;
            var uuid = new byte[80];
            fixed (byte* ptr = uuid)
            {
                if (MixerNative.ReplayMarkOut(&inFrame, &outFrame, ptr, (nuint)uuid.Length) != 0)
                    return false;
            }
            created = (System.Text.Encoding.UTF8.GetString(uuid).TrimEnd('\0'), inFrame, outFrame);
            return true;
        }
    }

    public bool ReplayCue(uint channel, string clipUid)
    {
        if (Application.Current is not App app)
            return false;
        var root = ReplayModel.Parse(app.Session);
        if (root is null)
            return false;
        // A clip lives on whichever playlist holds it, not on the first one: cueing from
        // channel B has to find B's clip even when the project's first list is A's.
        foreach (var clip in ReplayModel.Clips(root, null))
        {
            if (clip.Uid != clipUid)
                continue;
            return MixerNative.ReplayCue(channel, clip.AngleId, clip.InFrame, clip.OutFrame, clip.RecordingUuid) == 0;
        }
        return false;
    }

    public bool ReplayTransport(uint channel, bool playing, int speedMilli, long seekFrame) =>
        MixerNative.ReplayTransport(channel, playing ? 1u : 0u, speedMilli, seekFrame) == 0;

    public bool ReplayJumpToNow(uint channel) => MixerNative.ReplayJumpToNow(channel) == 0;
    public bool ReplayLoop(uint channel, bool on) => MixerNative.ReplayLoop(channel, on ? 1u : 0u) == 0;
    public bool ReplayHoldLast(uint channel, bool on) => MixerNative.ReplayHoldLast(channel, on ? 1u : 0u) == 0;

    public bool ReplayStep(uint channel, int delta) => MixerNative.ReplayChannelStep(channel, delta) == 0;

    public MixerReplayChannelState? ReplayChannelState(uint channel)
    {
        var states = new MixerReplayChannelState[4];
        // The call answers with how many channels it filled, so a count of one is a
        // success. Only a negative code is a failure.
        var count = MixerNative.ReplayCopyChannels(states, (uint)states.Length);
        if (count < 0)
            return null;
        for (var index = 0; index < count && index < states.Length; index++)
        {
            if (states[index].ChannelIndex == channel)
                return states[index];
        }
        return null;
    }
    public (ulong First, ulong Last)? ReplayAngleRange(uint angleId)
    {
        ulong first = 0;
        ulong last = 0;
        unsafe
        {
            if (MixerNative.ReplayAngleRange(angleId, &first, &last) == 0)
                return null;
        }
        return (first, last);
    }

    public bool ReplayExportStart(string json, out string error)
    {
        var status = MixerNative.ReplayExportStart(json);
        // ErrIo here means there is no open recording to read. The recorded material is
        // opened when a recording starts, so a clip from an earlier run cannot be
        // exported until something has been recorded in this one. Saying that beats a
        // bare "failed", which reads as a broken export.
        error = status switch
        {
            0 => "",
            MixerNative.ErrIo => Loc.T("replay.exportNoMaterial"),
            _ => Loc.T("replay.exportFailed"),
        };
        return status == 0;
    }

    /// <summary>
    /// Measures what this machine can record, on a worker thread so the UI stays live.
    /// Returns the mixer JSON, or null when the measurement could not run.
    /// </summary>
    public string? BenchmarkCapacity(string path, uint width, uint height)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(path);
        var buffer = new byte[512];
        unsafe
        {
            fixed (byte* input = bytes)
            fixed (byte* output = buffer)
            {
                nuint written = 0;
                var status = MixerNative.BenchCapacity(
                    input, (nuint)bytes.Length, width, height, output, (nuint)buffer.Length, &written);
                if (status != 0)
                    return null;
                return System.Text.Encoding.UTF8.GetString(buffer, 0, (int)written);
            }
        }
    }

    public string ReplayExportProgress()
    {
        var buffer = new byte[1024];
        unsafe
        {
            fixed (byte* pointer = buffer)
            {
                nuint written = 0;
                if (MixerNative.ReplayExportProgress(pointer, (nuint)buffer.Length, &written) != 0)
                    return "";
                return System.Text.Encoding.UTF8.GetString(buffer, 0, (int)written);
            }
        }
    }

    public bool ReplayExportCancel() => MixerNative.ReplayExportCancel() == 0;

    public bool SceneSequence(ulong sceneId, ulong sequenceId, uint op) =>
        MixerNative.SceneSequence(MixerNative.SceneGpuId(sceneId), sequenceId, op) == 0;

    public bool VideoPlay(ulong inputId, bool playing) =>
        MixerNative.VideoSetPlaying(inputId, playing ? 1u : 0u) == 0;

    public bool VideoLoop(ulong inputId, bool looping) =>
        MixerNative.VideoSetLoop(inputId, looping ? 1u : 0u) == 0;

    public bool VideoSeek(ulong inputId, long positionHns) =>
        MixerNative.VideoSeek(inputId, positionHns) == 0;

    public bool Mutate(string json, ulong expectedRevision, out string error)
    {
        error = "";
        try
        {
            MixerNative.SessionReplaceText(json, expectedRevision);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool UploadMedia(string path, string kind, string name, bool videoLoop, ulong expectedRevision, out string error)
    {
        error = "";
        _ = (kind, name, videoLoop, expectedRevision);
        return File.Exists(path);
    }

    public string Discover(string kind, string query) => kind switch
    {
        "ndi" => MixerNative.DiscoverNdiText(),
        "uvc" => InputHostDiscovery.CapturesJson(MixerNative.EnumVideoCaptures()),
        "uvcModes" => InputHostDiscovery.ModesJson(MixerNative.EnumVideoCaptureModes(query ?? "")),
        "desktop" => MixerNative.DiscoverDesktopText(),
        "audio" => MixerNative.AudioProcessListText(),
        _ => MixerNative.DiscoverText()
    };

    public bool TryGetMix(ulong unitId, out float mix)
    {
        unsafe
        {
            UnitState state = default;
            if (MixerNative.GetUnitState(unitId, &state) != 0)
            {
                mix = 0;
                return false;
            }
            mix = state.Mix;
            return true;
        }
    }

    public void BusSources(ulong unitId, out ulong previewGpuId, out ulong programGpuId)
    {
        unsafe
        {
            UnitState state = default;
            if (MixerNative.GetUnitState(unitId, &state) == 0)
            {
                previewGpuId = state.PreviewSource;
                programGpuId = state.ProgramSource;
                return;
            }
        }
        previewGpuId = 0;
        programGpuId = 0;
    }

    public IReadOnlyDictionary<ulong, (float L, float R)> Peaks { get; } =
        new Dictionary<ulong, (float L, float R)>();

    public void SetBusGain(ulong busId, float gain, bool mute) =>
        MixerNative.AudioSetBusGain(busId, gain, mute ? 1u : 0u);

    public void SetInputGain(ulong inputId, IReadOnlyList<ulong> units, float gain, bool mute) =>
        AudioGraphSync.SetInput(inputId, units, gain, mute);

    public IReadOnlyList<PublishedVideoOutput> PublishedOutputs() =>
        Application.Current is App app ? HostPresentation.From(app.Session) : [];

    public void BindPreviewProgram(VideoSurface preview, VideoSurface program, ulong unitId)
    {
        preview.RetargetUnit(unitId, MixerNative.OutputPreview);
        program.RetargetUnit(unitId, MixerNative.OutputProgram);
    }

    public void BindMainMultiview(VideoSurface host) => _ = host;

    public void BindMultiview(VideoSurface host, MultiviewLayout layout) =>
        host.RetargetMonitor(layout.MonitorId, layout.GpuId);

    public void SyncPublishedVideo() { }
    public void Dispose() { }

    private static OverlayDesc OverlayDescFrom(OverlaySlot slot) => new()
    {
        SourceId = slot.SceneGpuId,
        Rect = new Interop.Rect { X = slot.X, Y = slot.Y, Width = slot.Width, Height = slot.Height },
        Crop = new Interop.Rect { X = slot.CropX, Y = slot.CropY, Width = slot.CropWidth, Height = slot.CropHeight },
        Opacity = slot.Opacity,
        Z = slot.Z,
        AudioFollow = slot.AudioFollow ? 1u : 0u,
        Hidden = slot.Hidden ? 1u : 0u
    };
}

internal sealed class RemoteEivizBackend : IEivizBackend
{
    private readonly int _handle;
    private readonly RemoteVideoPresenter _presenter = new();
    private string _status = "";
    private ulong _seenDocumentRevision;
    private ulong _seenSequence;
    private string _epoch = "";
    private bool _connected;
    private readonly Dictionary<ulong, (ulong Preview, ulong Program)> _buses = [];
    private readonly Dictionary<ulong, float> _mix = [];
    private readonly Dictionary<ulong, (float L, float R)> _peaks = [];
    private readonly object _mutateLock = new();
    private byte[] _statusBuf = new byte[4096];
    private byte[] _liveBuf = new byte[1 << 16];
    private byte[] _snapBuf = new byte[1 << 20];
    private string _lastRemoteError = "";

    public RemoteEivizBackend(int handle) => _handle = handle;
    public int Handle => _handle;
    public bool IsRemote => true;
    public bool Connected => _connected;
    public bool CanPreviewInputs => false;
    public bool CanShowSceneThumbs => false;
    public ulong Revision { get; private set; }
    public string StatusText => _status;
    public bool RemotePreviewOk => _presenter.PreviewOk;
    public bool RemoteProgramOk => _presenter.ProgramOk;
    public string RemoteVideoWarn => _presenter.VideoWarn;
    public event Action? Changed;

    /// The connect handshake can block for several seconds, so it runs on the thread pool. The
    /// backend itself is built and pulled on the caller's (UI) thread after the await.
    public static async Task<RemoteEivizBackend> OpenAsync(string url, string token)
    {
        var handle = await Task.Run(() => MixerRemote.Open(url, token ?? ""));
        if (handle <= 0)
            throw new InvalidOperationException(I18n.Loc.T("msg.remoteConnectFailed"));
        var backend = new RemoteEivizBackend(handle);
        backend.Pull(force: true);
        return backend;
    }

    public void Poll()
    {
        Pull(force: false);
        _presenter.RefreshLive();
    }

    private void ReadStatus(out bool connected, out bool lag, out string epoch, out ulong documentRevision, out ulong sequence, out string error)
    {
        var statusJson = MixerRemote.StatusText(_handle, ref _statusBuf);
        connected = false;
        lag = false;
        error = "";
        epoch = _epoch;
        documentRevision = Revision;
        sequence = _seenSequence;
        try
        {
            using var status = JsonDocument.Parse(string.IsNullOrEmpty(statusJson) ? "{}" : statusJson);
            connected = status.RootElement.TryGetProperty("connected", out var c) && c.GetBoolean();
            lag = status.RootElement.TryGetProperty("lag", out var l) && l.GetBoolean();
            error = status.RootElement.TryGetProperty("error", out var e) ? e.GetString() ?? "" : "";
            _lastRemoteError = error;
            if (status.RootElement.TryGetProperty("revision", out var r))
                Revision = r.GetUInt64();
            documentRevision = status.RootElement.TryGetProperty("documentRevision", out var dr)
                ? dr.GetUInt64()
                : Revision;
            if (documentRevision != 0)
                Revision = documentRevision;
            if (status.RootElement.TryGetProperty("sequence", out var seq))
                sequence = seq.GetUInt64();
            epoch = status.RootElement.TryGetProperty("epoch", out var ep) ? ep.GetString() ?? "" : epoch;
        }
        catch
        {
            connected = false;
        }
        _connected = connected;
        if (!connected)
            _status = I18n.Loc.T("msg.remoteDisconnected");
        else if (!string.IsNullOrEmpty(error))
            _status = string.IsNullOrEmpty(error) ? I18n.Loc.T("msg.remoteAuthFailed") : error;
        else if (lag)
            _status = I18n.Loc.T("msg.remoteResync");
        else
            _status = I18n.Loc.Format("msg.remoteConnected", Revision);
    }

    private void Pull(bool force)
    {
        ReadStatus(out _, out _, out var epoch, out var documentRevision, out var sequence, out _);
        if (force || sequence != _seenSequence)
        {
            PullLive();
            _seenSequence = sequence;
        }
        var docChanged = force || documentRevision != _seenDocumentRevision || epoch != _epoch;
        if (!docChanged || Application.Current is not App app)
            return;
        var json = MixerRemote.SnapshotText(_handle, ref _snapBuf);
        if (string.IsNullOrEmpty(json))
            return;
        var next = SessionStore.FromJson(json);
        next.SelectedUnitId = app.Session.SelectedUnitId;
        _seenDocumentRevision = documentRevision;
        _epoch = epoch;
        app.ReplaceDocument(next);
        SyncPublishedVideo();
        Changed?.Invoke();
    }

    public bool Cut(ulong unitId, bool swap) =>
        MixerRemote.Cut(_handle, unitId, swap ? 1u : 0u) == 0;

    public bool Preview(ulong unitId, ulong sceneGpuId) =>
        MixerRemote.Preview(_handle, unitId, sceneGpuId) == 0;

    public bool Auto(ulong unitId, MixingUnitEntry unit, TransitionPreset preset)
    {
        var settings = Application.Current is App app ? app.Session.Settings : new SessionSettings();
        var curve = preset.Curve();
        var code = MixerRemote.Auto(
            _handle, unitId, preset.Kind, preset.DurationMsForMaster(settings),
            preset.Swap ? 1u : 0u, preset.KeepPreview ? 1u : 0u,
            preset.Easing, preset.Direction, preset.DipR, preset.DipG, preset.DipB,
            preset.DipA <= 0 ? 1 : preset.DipA, preset.Softness, preset.Param,
            curve.X1, curve.Y1, curve.X2, curve.Y2);
        return code == 0;
    }

    public bool SetMix(ulong unitId, float mix, TransitionPreset? preset)
    {
        _ = preset;
        _mix[unitId] = mix;
        return MixerRemote.SetMix(_handle, unitId, mix) == 0;
    }

    public bool OverlayAuto(ulong unitId, ulong overlayId, uint durationMs, bool toOn) =>
        MixerRemote.OverlayAuto(_handle, unitId, overlayId, durationMs, toOn ? 1u : 0u) == 0;

    public bool ReplayRecord(bool on) => MixerRemote.ReplayRecord(_handle, on ? 1u : 0u) == 0;

    /// <summary>The remote core keeps the mark, so there is no frame to return.</summary>
    public ulong? ReplayMarkIn()
    {
        MixerRemote.ReplayMarkIn(_handle);
        return null;
    }

    /// <summary>The remote core creates the event from the mark, so nothing is returned.</summary>
    public bool ReplayMarkOut(string name, out (string Uuid, ulong InFrame, ulong OutFrame)? created)
    {
        created = null;
        return MixerRemote.ReplayMarkOut(_handle, name) == 0;
    }

    public bool ReplayCue(uint channel, string clipUid) =>
        MixerRemote.ReplayCue(_handle, channel, clipUid) == 0;

    public bool ReplayTransport(uint channel, bool playing, int speedMilli, long seekFrame) =>
        MixerRemote.ReplayTransport(_handle, channel, playing ? 1u : 0u, speedMilli, seekFrame) == 0;

    public bool ReplayJumpToNow(uint channel) => MixerRemote.ReplayJumpToNow(_handle, channel) == 0;
    /// <summary>A Remote drives the recording machine, which owns the playlist too.</summary>
    public bool ReplayLoop(uint channel, bool on)
    {
        _ = (channel, on);
        return false;
    }

    /// <summary>The recording machine owns the transport; a Remote cannot change this.</summary>
    public bool ReplayHoldLast(uint channel, bool on)
    {
        _ = (channel, on);
        return false;
    }
    /// <summary>The recording machine owns the channel position; a Remote reports none.</summary>
    public MixerReplayChannelState? ReplayChannelState(uint channel) { _ = channel; return null; }
    public bool ReplayStep(uint channel, int delta) { _ = (channel, delta); return false; }
    public (ulong First, ulong Last)? ReplayAngleRange(uint angleId) => null;

    public bool ReplayExportStart(string json, out string error)
    {
        // The file is written by the machine that owns the recording, so a remote
        // session must run the export there, not here.
        error = Loc.T("replay.exportLocalOnly");
        return false;
    }

    /// <summary>The measurement runs on the machine that owns the mixer.</summary>
    public string? BenchmarkCapacity(string path, uint width, uint height)
    {
        _ = (path, width, height);
        return null;
    }

    public string ReplayExportProgress() => "";

    public bool ReplayExportCancel() => false;

    public bool SceneGoTo(ulong sceneId, ulong stateId) =>
        MixerRemote.SceneGoTo(_handle, sceneId, stateId) == 0;

    public bool SceneSequence(ulong sceneId, ulong sequenceId, uint op) =>
        MixerRemote.SceneSequence(_handle, sceneId, sequenceId, op) == 0;

    public bool VideoPlay(ulong inputId, bool playing) =>
        MixerRemote.VideoPlay(_handle, inputId, playing ? 1u : 0u) == 0;

    public bool VideoLoop(ulong inputId, bool looping) =>
        MixerRemote.VideoLoop(_handle, inputId, looping ? 1u : 0u) == 0;

    public bool VideoSeek(ulong inputId, long positionHns) =>
        MixerRemote.VideoSeek(_handle, inputId, positionHns) == 0;

    public bool Mutate(string json, ulong expectedRevision, out string error)
    {
        lock (_mutateLock)
        {
            ReadStatus(out _, out _, out _, out var revision, out _, out _);
            var expected = expectedRevision == 0 ? revision : Math.Max(expectedRevision, revision);
            var code = MixerRemote.MutateCode(_handle, json, expected);
            ReadStatus(out _, out _, out _, out _, out _, out _);
            if (code == 0)
            {
                error = "";
                return true;
            }
            error = MutateError(code);
            return false;
        }
    }

    internal void AcknowledgeDocument()
    {
        ReadStatus(out _, out _, out var epoch, out var revision, out var sequence, out _);
        _seenDocumentRevision = revision;
        _epoch = epoch;
        if (sequence != _seenSequence)
        {
            PullLive();
            _seenSequence = sequence;
        }
    }

    private string MutateError(int code)
    {
        if (!string.IsNullOrEmpty(_lastRemoteError))
            return _lastRemoteError;
        return code == -3
            ? I18n.Loc.T("msg.revisionConflict")
            : I18n.Loc.Error("Mutate session", code < 0 ? -code : code);
    }

    public bool UploadMedia(string path, string kind, string name, bool videoLoop, ulong expectedRevision, out string error)
    {
        var code = MixerRemote.Upload(_handle, path, kind, name, videoLoop ? 1u : 0u, expectedRevision);
        if (code == 0)
        {
            error = "";
            Pull(force: true);
            return true;
        }
        error = I18n.Loc.T("msg.uploadFailed");
        return false;
    }

    public async Task<(bool Ok, string Error)> UploadMediaAsync(
        string path, string kind, string name, bool videoLoop, ulong expectedRevision)
    {
        var code = await Task.Run(() =>
            MixerRemote.Upload(_handle, path, kind, name, videoLoop ? 1u : 0u, expectedRevision));
        if (code != 0)
            return (false, I18n.Loc.T("msg.uploadFailed"));
        Pull(force: true);
        return (true, "");
    }

    public string Discover(string kind, string query) =>
        MixerRemote.Discover(_handle, kind ?? "", query ?? "");

    public bool TryGetMix(ulong unitId, out float mix) =>
        _mix.TryGetValue(unitId, out mix);

    public void BusSources(ulong unitId, out ulong previewGpuId, out ulong programGpuId)
    {
        if (_buses.TryGetValue(unitId, out var pair))
        {
            previewGpuId = pair.Preview;
            programGpuId = pair.Program;
            return;
        }
        previewGpuId = 0;
        programGpuId = 0;
    }

    public IReadOnlyDictionary<ulong, (float L, float R)> Peaks => _peaks;

    public void SetBusGain(ulong busId, float gain, bool mute) =>
        MixerRemote.AudioSetBus(_handle, busId, gain, mute ? 1u : 0u);

    public void SetInputGain(ulong inputId, IReadOnlyList<ulong> units, float gain, bool mute)
    {
        var copy = units as ulong[] ?? units.ToArray();
        unsafe
        {
            fixed (ulong* ptr = copy)
            {
                MixerRemote.AudioSetInput(
                    _handle,
                    inputId,
                    copy.Length == 0 ? null : ptr,
                    (uint)copy.Length,
                    gain,
                    mute ? 1u : 0u);
            }
        }
    }

    private void PullLive()
    {
        try
        {
            var json = MixerRemote.LiveText(_handle, ref _liveBuf);
            if (string.IsNullOrEmpty(json))
                return;
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("units", out var units))
            {
                foreach (var unit in units.EnumerateObject())
                {
                    if (!ulong.TryParse(unit.Name, out var id))
                        continue;
                    var preview = unit.Value.TryGetProperty("previewSource", out var previewEl)
                        ? previewEl.GetUInt64()
                        : 0;
                    var program = unit.Value.TryGetProperty("programSource", out var programEl)
                        ? programEl.GetUInt64()
                        : 0;
                    _buses[id] = (preview, program);
                    if (unit.Value.TryGetProperty("mix", out var mixEl))
                        _mix[id] = mixEl.GetSingle();
                }
            }
            if (doc.RootElement.TryGetProperty("peaks", out var peaks) && peaks.ValueKind == JsonValueKind.Array)
            {
                _peaks.Clear();
                foreach (var peak in peaks.EnumerateArray())
                {
                    var id = peak.TryGetProperty("id", out var idEl) ? idEl.GetUInt64() : 0;
                    var left = peak.TryGetProperty("left", out var leftEl) ? leftEl.GetSingle() : 0;
                    var right = peak.TryGetProperty("right", out var rightEl) ? rightEl.GetSingle() : 0;
                    _peaks[id] = (left, right);
                }
            }
        }
        catch
        {
        }
    }

    public IReadOnlyList<PublishedVideoOutput> PublishedOutputs() =>
        Application.Current is App app ? HostPresentation.From(app.Session) : [];

    public void BindPreviewProgram(VideoSurface preview, VideoSurface program, ulong unitId) =>
        _presenter.Bind(preview, program, RemoteVideoCatalog.FromPrefs(true), RemoteVideoCatalog.FromPrefs(false));

    public void BindMainMultiview(VideoSurface host) =>
        _presenter.BindMainMultiview(host, RemoteVideoCatalog.FromPrefsMultiview());

    public void BindMultiview(VideoSurface host, MultiviewLayout layout) =>
        _presenter.BindMultiview(host, layout, PublishedOutputs());

    public void SyncPublishedVideo() => _presenter.Sync(PublishedOutputs());

    public void Dispose()
    {
        _presenter.Release();
        MixerRemote.Close(_handle);
    }
}

internal static class HostPresentation
{
    public static List<PublishedVideoOutput> From(Session session) =>
        session.Outputs
            .Where(output =>
                output.Enabled
                && output.Transport is OutputTransport.Omt or OutputTransport.Ndi
                && output.SourceKind is OutputSourceKind.MuPreview or OutputSourceKind.MuProgram or OutputSourceKind.Multiview)
            .Select(output => new PublishedVideoOutput(
                output.Id, output.Name, output.Transport, output.SourceKind, output.UnitId, output.SourceId))
            .ToList();
}

internal sealed class RemoteVideoPresenter
{
    public const ulong PreviewMonitor = 0x0006_0001;
    public const ulong ProgramMonitor = 0x0006_0002;
    public const ulong MainMultiviewMonitor = 0x0006_0004;
    private const ulong PreviewSourceId = 0x0005_0001;
    private const ulong ProgramSourceId = 0x0005_0002;
    private const ulong MainMultiviewSourceId = 0x0005_0003;
    private const ulong MultiviewMonitor = 0x0006_0003;
    private const ulong MultiviewSourceBase = 0x0005_0100;
    private readonly HashSet<ulong> _connected = [];
    private readonly Dictionary<ulong, string> _boundKey = [];
    public bool PreviewOk { get; private set; }
    public bool ProgramOk { get; private set; }
    public bool MultiviewOk { get; private set; }
    public string VideoWarn { get; private set; } = "";

    public void Bind(VideoSurface preview, VideoSurface program, RemoteVideoChoice previewChoice, RemoteVideoChoice programChoice)
    {
        Disconnect(MainMultiviewSourceId);
        MultiviewOk = false;
        PreviewOk = Connect(PreviewSourceId, previewChoice);
        ProgramOk = Connect(ProgramSourceId, programChoice);
        BindSurface(preview, PreviewMonitor, PreviewOk ? PreviewSourceId : MixerNative.Black);
        BindSurface(program, ProgramMonitor, ProgramOk ? ProgramSourceId : MixerNative.Black);
        RefreshLive();
    }

    public void BindMainMultiview(VideoSurface host, RemoteVideoChoice choice)
    {
        Disconnect(PreviewSourceId);
        Disconnect(ProgramSourceId);
        PreviewOk = false;
        ProgramOk = false;
        MultiviewOk = Connect(MainMultiviewSourceId, choice);
        BindSurface(host, MainMultiviewMonitor, MultiviewOk ? MainMultiviewSourceId : MixerNative.Black);
        RefreshLive();
    }

    internal static void BindIdleSurfaces(VideoSurface preview, VideoSurface program)
    {
        BindSurface(preview, PreviewMonitor, MixerNative.Black);
        BindSurface(program, ProgramMonitor, MixerNative.Black);
    }

    private static void BindSurface(VideoSurface host, ulong monitorId, ulong sourceId) =>
        host.RetargetMonitor(monitorId, sourceId);

    public void RefreshLive()
    {
        VideoWarn = RemoteVideoCatalog.IsMultiviewLayout()
            ? VideoWarnFor(MainMultiviewSourceId, MultiviewOk)
            : VideoWarnFor(PreviewSourceId, PreviewOk, ProgramSourceId, ProgramOk);
    }

    private static string VideoWarnFor(ulong sourceId, bool bound)
    {
        if (!bound)
            return I18n.Loc.T("msg.videoUnavailable");
        var error = MixerNative.SourceErrorText(sourceId);
        if (!string.IsNullOrEmpty(error))
            return error;
        var ready = MixerNative.TrySourceStatus(sourceId, out var status) && status.HasVideo != 0;
        return ready ? "" : I18n.Loc.T("msg.videoWaiting");
    }

    private static string VideoWarnFor(ulong previewId, bool previewBound, ulong programId, bool programBound)
    {
        if (!previewBound || !programBound)
            return I18n.Loc.T("msg.videoUnavailable");
        var previewError = MixerNative.SourceErrorText(previewId);
        var programError = MixerNative.SourceErrorText(programId);
        if (!string.IsNullOrEmpty(previewError))
            return previewError;
        if (!string.IsNullOrEmpty(programError))
            return programError;
        var previewReady = MixerNative.TrySourceStatus(previewId, out var preview) && preview.HasVideo != 0;
        var programReady = MixerNative.TrySourceStatus(programId, out var program) && program.HasVideo != 0;
        if (!previewReady || !programReady)
            return I18n.Loc.T("msg.videoWaiting");
        return "";
    }

    public void BindMultiview(VideoSurface host, MultiviewLayout layout, IReadOnlyList<PublishedVideoOutput> outputs)
    {
        SyncMultiview(outputs);
        BindOne(host, MultiviewMonitor | (layout.Id << 8), SourceForMultiview(outputs, layout.GpuId));
    }

    public void Sync(IReadOnlyList<PublishedVideoOutput> outputs) => SyncMultiview(outputs);

    private void SyncMultiview(IReadOnlyList<PublishedVideoOutput> outputs)
    {
        var keep = new HashSet<ulong>();
        if (RemoteVideoCatalog.IsMultiviewLayout())
            keep.Add(MainMultiviewSourceId);
        else
        {
            keep.Add(PreviewSourceId);
            keep.Add(ProgramSourceId);
        }
        foreach (var output in outputs.Where(item => item.SourceKind == OutputSourceKind.Multiview))
        {
            var id = MultiviewSourceBase | output.Id;
            keep.Add(id);
            Connect(id, new RemoteVideoChoice(output.Transport, output.Name));
        }
        foreach (var id in _connected.ToArray())
        {
            if (keep.Contains(id))
                continue;
            MixerNative.DestroySource(id);
            _connected.Remove(id);
            _boundKey.Remove(id);
        }
    }

    private static ulong? SourceForMultiview(IReadOnlyList<PublishedVideoOutput> outputs, ulong layoutGpuId)
    {
        var matches = outputs.Where(item => item.SourceKind == OutputSourceKind.Multiview && item.SourceId == layoutGpuId).ToList();
        if (matches.Count != 1)
            return null;
        return MultiviewSourceBase | matches[0].Id;
    }

    private bool Connect(ulong id, RemoteVideoChoice choice)
    {
        var resolved = RemoteVideoCatalog.Resolve(choice);
        if (!RemoteVideoCatalog.CanConnect(resolved))
        {
            if (_boundKey.ContainsKey(id) || _connected.Contains(id))
            {
                MixerNative.DestroySource(id);
                _connected.Remove(id);
                _boundKey.Remove(id);
            }
            return false;
        }
        var useGpu = resolved.Transport == OutputTransport.Omt && AppPrefs.Current.RemoteOmtUseGpu;
        var key = resolved.Transport == OutputTransport.Ndi
            ? $"{resolved.Transport}:{resolved.Address}"
            : $"{resolved.Transport}:{resolved.Address}:gpu={useGpu}";
        if (_boundKey.TryGetValue(id, out var prev) && prev == key && _connected.Contains(id))
            return true;
        MixerNative.DestroySource(id);
        _connected.Remove(id);
        _boundKey.Remove(id);
        var code = resolved.Transport == OutputTransport.Ndi
            ? MixerNative.ConnectNdi(id, resolved.Address, 1, (uint)NdiQualityPolicy.ProgramPreview)
            : MixerNative.ConnectOmt(id, resolved.Address, useGpu ? 1u : 0u, 1, 0, 0);
        if (code != 0)
        {
            HostLog.Write("ERROR", MixerNative.LastErrorText());
            return false;
        }
        _connected.Add(id);
        _boundKey[id] = key;
        return true;
    }

    private void BindOne(VideoSurface host, ulong monitorId, ulong? sourceId)
    {
        if (sourceId is ulong id)
            host.RetargetMonitor(monitorId, id);
        else
        {
            host.ReleaseNative();
            host.IsMonitor = true;
            host.MonitorId = 0;
            host.SourceId = 0;
        }
    }

    public void Release()
    {
        foreach (var id in _connected.ToArray())
            MixerNative.DestroySource(id);
        _connected.Clear();
        _boundKey.Clear();
        MixerNative.DestroySource(PreviewSourceId);
        MixerNative.DestroySource(ProgramSourceId);
        MixerNative.DestroySource(MainMultiviewSourceId);
        PreviewOk = false;
        ProgramOk = false;
        MultiviewOk = false;
    }

    private void Disconnect(ulong id)
    {
        if (!_connected.Contains(id) && !_boundKey.ContainsKey(id))
            return;
        MixerNative.DestroySource(id);
        _connected.Remove(id);
        _boundKey.Remove(id);
    }
}

internal readonly record struct RemoteVideoChoice(OutputTransport Transport, string Address)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Address);
}

internal sealed class RemoteVideoItem
{
    public required RemoteVideoChoice Choice { get; init; }
    public required string Label { get; init; }
    public override string ToString() => Label;
}

internal static class RemoteVideoCatalog
{
    private static readonly object Gate = new();
    private static string[] _omt = [];
    private static string[] _ndi = [];
    private static int _started;

    public static event Action? Updated;

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;
        Task.Run(DiscoverLoop);
    }

    public static List<RemoteVideoItem> List(Session session)
    {
        _ = session;
        var items = new List<RemoteVideoItem>
        {
            new() { Choice = new RemoteVideoChoice(OutputTransport.Omt, ""), Label = I18n.Loc.T("chrome.videoNone") }
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(OutputTransport transport, string address)
        {
            if (string.IsNullOrWhiteSpace(address))
                return;
            var key = $"{transport}:{address}";
            if (!seen.Add(key))
                return;
            var prefix = transport == OutputTransport.Ndi ? "NDI" : "OMT";
            items.Add(new RemoteVideoItem
            {
                Choice = new RemoteVideoChoice(transport, address),
                Label = $"{prefix}  {address}"
            });
        }
        string[] omt;
        string[] ndi;
        lock (Gate)
        {
            omt = _omt;
            ndi = _ndi;
        }
        foreach (var line in omt)
            Add(OutputTransport.Omt, line);
        foreach (var line in ndi)
            Add(OutputTransport.Ndi, line);
        return items;
    }

    public static bool IsMultiviewLayout() =>
        string.Equals(AppPrefs.Current.RemoteVideoLayout, "multiview", StringComparison.OrdinalIgnoreCase);

    public static void SaveLayout(bool multiview)
    {
        AppPrefs.Current.RemoteVideoLayout = multiview ? "multiview" : "previewProgram";
        AppPrefs.Current.Save();
    }

    public static RemoteVideoChoice FromPrefs(bool preview)
    {
        var prefs = AppPrefs.Current;
        var address = preview ? prefs.PreviewVideoAddress : prefs.ProgramVideoAddress;
        var transport = ParseTransport(preview ? prefs.PreviewVideoTransport : prefs.ProgramVideoTransport);
        var choice = string.IsNullOrWhiteSpace(address)
            ? UniqueOutput(preview ? OutputSourceKind.MuPreview : OutputSourceKind.MuProgram)
            : new RemoteVideoChoice(transport, address);
        return Resolve(choice);
    }

    public static RemoteVideoChoice FromPrefsMultiview()
    {
        var prefs = AppPrefs.Current;
        var choice = string.IsNullOrWhiteSpace(prefs.MultiviewVideoAddress)
            ? UniqueOutput(OutputSourceKind.Multiview)
            : new RemoteVideoChoice(ParseTransport(prefs.MultiviewVideoTransport), prefs.MultiviewVideoAddress);
        return Resolve(choice);
    }

    public static RemoteVideoChoice Resolve(RemoteVideoChoice choice)
    {
        if (choice.IsEmpty)
            return choice;
        if (CanConnect(choice))
            return choice;
        string[] pool;
        lock (Gate)
            pool = choice.Transport == OutputTransport.Ndi ? _ndi : _omt;
        var matches = pool.Where(item => AddressRefersTo(item, choice.Address)).ToArray();
        if (matches.Length == 1)
            return choice with { Address = matches[0] };
        return choice with { Address = "" };
    }

    public static bool CanConnect(RemoteVideoChoice choice)
    {
        if (choice.IsEmpty)
            return false;
        if (choice.Transport == OutputTransport.Ndi)
            return true;
        return choice.Address.Contains("://", StringComparison.Ordinal);
    }

    public static void Save(bool preview, RemoteVideoChoice choice)
    {
        var name = choice.Transport == OutputTransport.Ndi ? "NDI" : "OMT";
        if (preview)
        {
            AppPrefs.Current.PreviewVideoAddress = choice.Address;
            AppPrefs.Current.PreviewVideoTransport = name;
        }
        else
        {
            AppPrefs.Current.ProgramVideoAddress = choice.Address;
            AppPrefs.Current.ProgramVideoTransport = name;
        }
        AppPrefs.Current.Save();
    }

    public static void SaveMultiview(RemoteVideoChoice choice)
    {
        AppPrefs.Current.MultiviewVideoAddress = choice.Address;
        AppPrefs.Current.MultiviewVideoTransport = choice.Transport == OutputTransport.Ndi ? "NDI" : "OMT";
        AppPrefs.Current.Save();
    }

    public static OutputTransport ParseTransport(string? value) =>
        string.Equals(value, "NDI", StringComparison.OrdinalIgnoreCase)
            ? OutputTransport.Ndi
            : OutputTransport.Omt;

    private static RemoteVideoChoice UniqueOutput(OutputSourceKind kind)
    {
        if (Application.Current is not App app)
            return new RemoteVideoChoice(OutputTransport.Omt, "");
        var matches = HostPresentation.From(app.Session)
            .Where(item => item.SourceKind == kind)
            .Where(item => kind == OutputSourceKind.Multiview || item.UnitId == app.Session.SelectedUnitId)
            .ToList();
        if (matches.Count != 1)
            return new RemoteVideoChoice(OutputTransport.Omt, "");
        return Resolve(new RemoteVideoChoice(matches[0].Transport, matches[0].Name));
    }

    private static bool AddressRefersTo(string discovered, string name)
    {
        if (discovered.Equals(name, StringComparison.OrdinalIgnoreCase))
            return true;
        var slash = discovered.LastIndexOf('/');
        if (slash >= 0 && slash < discovered.Length - 1
            && discovered[(slash + 1)..].Equals(name, StringComparison.OrdinalIgnoreCase))
            return true;
        return discovered.Contains($"({name})", StringComparison.OrdinalIgnoreCase);
    }

    private static void DiscoverLoop()
    {
        for (;;)
        {
            try
            {
                var omt = Split(MixerNative.DiscoverText()).ToArray();
                var ndi = Split(MixerNative.DiscoverNdiText()).ToArray();
                Array.Sort(omt, StringComparer.Ordinal);
                Array.Sort(ndi, StringComparer.Ordinal);
                var changed = false;
                lock (Gate)
                {
                    if (!omt.SequenceEqual(_omt) || !ndi.SequenceEqual(_ndi))
                    {
                        _omt = omt;
                        _ndi = ndi;
                        changed = true;
                    }
                }
                if (changed)
                {
                    var handler = Updated;
                    var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                    if (handler is not null && queue is not null)
                        queue.TryEnqueue(() => handler());
                }
            }
            catch
            {
            }
            Thread.Sleep(2000);
        }
    }

    private static IEnumerable<string> Split(string text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

internal sealed class DisconnectedRemoteBackend : IEivizBackend
{
    public bool IsRemote => true;
    public bool Connected => false;
    public bool CanPreviewInputs => false;
    public bool CanShowSceneThumbs => false;
    public ulong Revision => 0;
    public string StatusText => I18n.Loc.T("msg.remoteIdle");
    public event Action? Changed { add { } remove { } }
    public void Poll() { }
    public bool Cut(ulong unitId, bool swap) { _ = (unitId, swap); return false; }
    public bool Preview(ulong unitId, ulong sceneGpuId) { _ = (unitId, sceneGpuId); return false; }
    public bool Auto(ulong unitId, MixingUnitEntry unit, TransitionPreset preset) { _ = (unitId, unit, preset); return false; }
    public bool SetMix(ulong unitId, float mix, TransitionPreset? preset) { _ = (unitId, mix, preset); return false; }
    public bool OverlayAuto(ulong unitId, ulong overlayId, uint durationMs, bool toOn) { _ = (unitId, overlayId, durationMs, toOn); return false; }

    public bool ReplayRecord(bool on) { _ = on; return false; }
    public ulong? ReplayMarkIn() => null;
    public bool ReplayMarkOut(string name, out (string Uuid, ulong InFrame, ulong OutFrame)? created)
    {
        _ = name;
        created = null;
        return false;
    }
    public bool ReplayCue(uint channel, string clipUid) { _ = (channel, clipUid); return false; }
    public bool ReplayTransport(uint channel, bool playing, int speedMilli, long seekFrame) { _ = (channel, playing, speedMilli, seekFrame); return false; }
    public bool ReplayJumpToNow(uint channel) { _ = channel; return false; }
    public bool ReplayLoop(uint channel, bool on) { _ = (channel, on); return false; }
    public bool ReplayHoldLast(uint channel, bool on) { _ = (channel, on); return false; }

    public MixerReplayChannelState? ReplayChannelState(uint channel) { _ = channel; return null; }
    public bool ReplayStep(uint channel, int delta) { _ = (channel, delta); return false; }
    public (ulong First, ulong Last)? ReplayAngleRange(uint angleId) => null;

    public bool ReplayExportStart(string json, out string error)
    {
        error = "";
        return false;
    }

    /// <summary>The measurement runs on the machine that owns the mixer.</summary>
    public string? BenchmarkCapacity(string path, uint width, uint height)
    {
        _ = (path, width, height);
        return null;
    }

    public string ReplayExportProgress() => "";

    public bool ReplayExportCancel() => false;
    public bool SceneGoTo(ulong sceneId, ulong stateId) { _ = (sceneId, stateId); return false; }
    public bool SceneSequence(ulong sceneId, ulong sequenceId, uint op) { _ = (sceneId, sequenceId, op); return false; }
    public bool VideoPlay(ulong inputId, bool playing) { _ = (inputId, playing); return false; }
    public bool VideoLoop(ulong inputId, bool looping) { _ = (inputId, looping); return false; }
    public bool VideoSeek(ulong inputId, long positionHns) { _ = (inputId, positionHns); return false; }
    public bool Mutate(string json, ulong expectedRevision, out string error)
    {
        error = StatusText;
        _ = (json, expectedRevision);
        return false;
    }
    public bool UploadMedia(string path, string kind, string name, bool videoLoop, ulong expectedRevision, out string error)
    {
        error = StatusText;
        _ = (path, kind, name, videoLoop, expectedRevision);
        return false;
    }
    public string Discover(string kind, string query)
    {
        _ = (kind, query);
        return kind is "uvc" or "uvcModes" or "desktop" ? "[]" : "";
    }
    public bool TryGetMix(ulong unitId, out float mix) { mix = 0; _ = unitId; return false; }
    public void BusSources(ulong unitId, out ulong previewGpuId, out ulong programGpuId)
    {
        previewGpuId = 0;
        programGpuId = 0;
        _ = unitId;
    }
    public IReadOnlyDictionary<ulong, (float L, float R)> Peaks { get; } =
        new Dictionary<ulong, (float L, float R)>();
    public void SetBusGain(ulong busId, float gain, bool mute) { _ = (busId, gain, mute); }
    public void SetInputGain(ulong inputId, IReadOnlyList<ulong> units, float gain, bool mute) { _ = (inputId, units, gain, mute); }
    public IReadOnlyList<PublishedVideoOutput> PublishedOutputs() => [];
    public void BindPreviewProgram(VideoSurface preview, VideoSurface program, ulong unitId)
    {
        RemoteVideoPresenter.BindIdleSurfaces(preview, program);
        _ = unitId;
    }
    public void BindMainMultiview(VideoSurface host) => host.ReleaseNative();
    public void BindMultiview(VideoSurface host, MultiviewLayout layout)
    {
        host.ReleaseNative();
        _ = layout;
    }
    public void SyncPublishedVideo() { }
    public void Dispose() { }
}

internal static class InputHostDiscovery
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private sealed class CaptureDto
    {
        public string Name { get; set; } = "";
        public string Id { get; set; } = "";
    }

    private sealed class AudioProcessDto
    {
        public string Name { get; set; } = "";
        public string Exe { get; set; } = "";
        public string Aumid { get; set; } = "";
    }

    private sealed class ModeDto
    {
        public uint Width { get; set; }
        public uint Height { get; set; }
        public uint FpsNum { get; set; }
        public uint FpsDen { get; set; }
        public uint Format { get; set; }
    }

    private sealed class DesktopTargetDto
    {
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public uint Width { get; set; }
        public uint Height { get; set; }
        public bool Primary { get; set; }
        public uint Index { get; set; }
        public bool Protected { get; set; }
    }

    public static string CapturesJson(IEnumerable<(string Name, string Id)> items) =>
        JsonSerializer.Serialize(items.Select(item => new CaptureDto { Name = item.Name, Id = item.Id }), Json);

    public static string ModesJson(IEnumerable<MixerVideoCaptureMode> modes) =>
        JsonSerializer.Serialize(modes.Select(mode => new ModeDto
        {
            Width = mode.Width,
            Height = mode.Height,
            FpsNum = mode.FpsNum,
            FpsDen = mode.FpsDen,
            Format = mode.Format
        }), Json);

    public static string[] Lines(string payload) =>
        string.IsNullOrWhiteSpace(payload)
            ? []
            : payload.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static List<(string Name, string Exe, string Aumid)> AudioProcesses(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Trim() == "[]")
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<AudioProcessDto>>(payload, Json)?
                .Where(item => !string.IsNullOrWhiteSpace(item.Exe) || !string.IsNullOrWhiteSpace(item.Aumid))
                .Select(item => (
                    string.IsNullOrWhiteSpace(item.Name) ? item.Exe : item.Name,
                    item.Exe,
                    item.Aumid ?? ""))
                .ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static List<(string Name, string Id)> Captures(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Trim() == "[]")
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<CaptureDto>>(payload, Json)?
                .Where(item => !string.IsNullOrWhiteSpace(item.Id) && !string.IsNullOrWhiteSpace(item.Name))
                .Select(item => (item.Name, item.Id))
                .ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static List<MixerVideoCaptureMode> Modes(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Trim() == "[]")
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<ModeDto>>(payload, Json)?
                .Where(item => item.Width > 0 && item.Height > 0)
                .Select(item => new MixerVideoCaptureMode
                {
                    Width = item.Width,
                    Height = item.Height,
                    FpsNum = item.FpsNum,
                    FpsDen = item.FpsDen,
                    Format = item.Format
                })
                .ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static List<DesktopTargetInfo> DesktopTargets(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Trim() == "[]")
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<DesktopTargetDto>>(payload, Json)?
                .Where(item => !string.IsNullOrWhiteSpace(item.Id)
                    && item.Kind is "display" or "window")
                .Select(item => new DesktopTargetInfo
                {
                    Kind = item.Kind,
                    Id = item.Id,
                    Name = item.Name,
                    Width = item.Width,
                    Height = item.Height,
                    Primary = item.Primary,
                    Index = item.Index,
                    Protected = item.Protected
                })
                .ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }
}



