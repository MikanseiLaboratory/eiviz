using Microsoft.UI.Xaml;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

internal static class SessionStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new InputKindJsonConverter(), new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Puts an edited scene back into the live document before it is published.
    ///
    /// A window keeps the object it opened. The document itself is replaced whenever
    /// the mixer reports a change, so publishing without this wrote the version from
    /// before the edit: the picture changed (the mixer was told directly) while the
    /// saved document did not.
    /// </summary>
    public static void AdoptScene(Session session, SceneEntry scene)
    {
        var index = session.Scenes.FindIndex(item => item.Id == scene.Id);
        if (index < 0)
        {
            session.Scenes.Add(scene);
            return;
        }
        if (ReferenceEquals(session.Scenes[index], scene))
            return;
        session.Scenes[index] = scene;
    }

    public static void Save(Session session, string path)
    {
        MixerApply.CaptureSceneBuses(session);
        session.Settings.LastSessionPath = null;
        var dto = Document.From(session);
        // The WinRT save picker creates the chosen file when the operator confirms. The core
        // opens an existing file to copy its history and refuses anything that is not an EIVZ
        // container ("this file is not a valid session"), so the empty placeholder has to go
        // first. The picker has already asked about overwriting that path.
        if (File.Exists(path) && !IsSessionFile(path))
            File.Delete(path);
        MixerNative.SessionSaveText(path, JsonSerializer.Serialize(dto, Json));
    }

    public static void Export(Session session, string path)
    {
        MixerApply.CaptureSceneBuses(session);
        session.Settings.LastSessionPath = null;
        var dto = Document.From(session);
        MixerNative.SessionExportText(path, JsonSerializer.Serialize(dto, Json));
    }

    public static Session Import(string exportPath, string sessionDest, string mediaDir)
    {
        var json = MixerNative.SessionImportText(exportPath, sessionDest, mediaDir);
        var session = FromJson(json);
        if (ReplayModel.Parse(session) is { } replay)
            ReplayModel.EnsureRecordings(session, replay);
        return session;
    }

    public static bool FileHasAssets(string path) => MixerNative.SessionFileHasAssets(path);

    public static string? CurrentPath()
    {
        var path = MixerNative.SessionCurrentPathText();
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    public static bool CanOverwrite(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && path.EndsWith(".eivz", StringComparison.OrdinalIgnoreCase)
        && !path.EndsWith(".eivzx", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<InputEntry> MissingMedia(Session session) =>
        [.. session.Inputs.Where(input => input.IsMissingMedia())];

    public static Session FromJson(string json)
    {
        var dto = JsonSerializer.Deserialize<Document>(json, Json)
            ?? throw new InvalidOperationException(Loc.Error("Load session", 3));
        return dto.ToSession();
    }

    public static string ToJson(Session session) => JsonSerializer.Serialize(Document.From(session), Json);

    public static void Publish(Session session)
    {
        if (Application.Current is App { Backend.IsRemote: true })
            return;
        EnsureStreamEncoder(session);
        foreach (var output in session.Outputs)
        {
            if (output.Transport != OutputTransport.Rtmp || string.IsNullOrEmpty(output.RtmpSecretRef))
                continue;
            var key = CredentialStore.Load("rtmp/" + output.RtmpSecretRef);
            if (string.IsNullOrEmpty(key))
            {
                HostLog.Write("WARN", "RTMP secret " + output.RtmpSecretRef + " is not stored");
                continue;
            }
            MixerNative.ThrowIfFailed(MixerNative.SecretSet(output.RtmpSecretRef, key), "RTMP secret");
        }
        var json = ToJson(session);
        // A publish replaces the whole document in the core, so anything the DTO forgets
        // is silently reset there. The scene camera bit us that way: every replay edit
        // put the framing back to default. Fail loudly instead of quietly.
        var framed = session.Scenes.Any(scene =>
            scene.Camera.X != 0.5f || scene.Camera.Y != 0.5f || scene.Camera.Zoom != 1f);
        if (framed && !json.Contains("\"camera\""))
        {
            HostLog.Write(
                "ERROR",
                "session publish drops the scene camera; the document DTO is missing the field");
        }
        // A recording started through the API (or by another host) is not linked by the
        // deck, so the publish links whatever is recording now. The id the clips carry
        // then points at a drive the session knows.
        if (Application.Current is App { Backend.IsRemote: false } && MixerNative.ReplayRecordingUuid() is { Length: > 0 } recording
            && ReplayModel.Parse(session) is { } replayDocument)
        {
            var format = replayDocument["format"] as System.Text.Json.Nodes.JsonObject;
            ReplayModel.AddRecording(
                replayDocument,
                recording,
                ReplayModel.Storages(replayDocument).FirstOrDefault() ?? "",
                ReplayModel.Angles(replayDocument).Select(angle => angle.Id).ToList(),
                format?["width"]?.GetValue<uint>() ?? 0,
                format?["height"]?.GetValue<uint>() ?? 0,
                format?["fpsNum"]?.GetValue<uint>() ?? 0,
                format?["fpsDen"]?.GetValue<uint>() ?? 0,
                0);
            json = ToJson(session);
        }
        MixerNative.SessionReplaceText(json);
        AdoptCanonicalReplay(session);
        NoteReplayPublish(session);
    }

    /// The last replay document the core settled on, so a publish can be compared
    /// with what was on air before it.
    private static string _settledReplay = "";

    /// <summary>Names the window whose edit the next publish carries, for the log.</summary>
    public static string NextPublishSource = "";

    /// Writes one line per publish that changed the replay document: which parts
    /// changed and how the selected angle moved. A replay edit that quietly undid
    /// another window's edit showed up only as "it changed by itself" in the UI; with
    /// this line the log says which publish did it and what it replaced.
    private static void NoteReplayPublish(Session session)
    {
        var source = NextPublishSource;
        NextPublishSource = "";
        var current = session.ReplayJson;
        if (string.Equals(current, _settledReplay, StringComparison.Ordinal))
            return;
        if (string.IsNullOrEmpty(_settledReplay))
        {
            // The first publish of a process has nothing to compare with: taking the
            // document as the baseline keeps the log free of a bogus "everything
            // changed" line.
            _settledReplay = current;
            return;
        }
        try
        {
            using var before = JsonDocument.Parse(string.IsNullOrWhiteSpace(_settledReplay) ? "{}" : _settledReplay);
            using var after = JsonDocument.Parse(string.IsNullOrWhiteSpace(current) ? "{}" : current);
            var changed = new List<string>();
            foreach (var name in new[]
                     {
                         "enabled", "storage", "format", "buffering", "retention", "warnings",
                         "angles", "autoAddToPlaylist", "decodeAhead", "profiling", "channels",
                         "events", "playlists", "activeAngleId", "nextEventId", "nextPlaylistId",
                     })
            {
                var was = before.RootElement.TryGetProperty(name, out var left) ? left.GetRawText() : "-";
                var now = after.RootElement.TryGetProperty(name, out var right) ? right.GetRawText() : "-";
                if (!string.Equals(was, now, StringComparison.Ordinal))
                    changed.Add(name);
            }
            if (changed.Count == 0)
            {
                _settledReplay = current;
                return;
            }
            HostLog.Write(
                "INFO",
                $"replay publish from={source} changed=[{string.Join(",", changed)}] " +
                $"active={AngleOf(before.RootElement)}->{AngleOf(after.RootElement)} " +
                $"angles={Count(before.RootElement, "angles")}->{Count(after.RootElement, "angles")} " +
                $"events={Count(before.RootElement, "events")}->{Count(after.RootElement, "events")} " +
                $"playlists={Count(before.RootElement, "playlists")}->{Count(after.RootElement, "playlists")}");
            _settledReplay = current;
        }
        catch (JsonException)
        {
        }
    }

    private static bool IsSessionFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> magic = stackalloc byte[4];
            return stream.Read(magic) == 4 && magic.SequenceEqual("EIVZ"u8);
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string AngleOf(JsonElement replay) =>
        replay.TryGetProperty("activeAngleId", out var angle) ? angle.ToString() : "-";

    private static int Count(JsonElement replay, string name) =>
        replay.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.GetArrayLength()
            : 0;

    /// The core normalizes the replay document on replace, so the host keeps that copy
    /// instead of the string it sent, which keeps repaired fields and counters.
    ///
    /// A `null` is the core saying Replay is gone: the last channel was removed and the
    /// document went with it. Holding on to the string would publish the deleted Replay
    /// back on the next save, and the core would then refuse the session, because a
    /// Replay input cannot exist without its document.
    private static void AdoptCanonicalReplay(Session session)
    {
        try
        {
            var snapshot = MixerNative.SnapshotText();
            if (string.IsNullOrWhiteSpace(snapshot))
                return;
            using var document = JsonDocument.Parse(snapshot);
            if (!document.RootElement.TryGetProperty("replay", out var replay)
                || replay.ValueKind == JsonValueKind.Undefined)
            {
                return;
            }
            session.ReplayJson = replay.ValueKind == JsonValueKind.Null ? "" : replay.GetRawText();
        }
        catch (JsonException)
        {
        }
    }

    public static void ReplaceRuntime(Session session) => Publish(session);

    /// <summary>
    /// Applies one session mutation to the live document, then adopts what the core kept.
    /// <para>
    /// This is the way a window edits the document. Reading the document, changing it and
    /// publishing it back loses anything another writer added in between, which is why
    /// every window used to grow its own merge; the core now owns that rule.
    /// </para>
    /// </summary>
    public static void MutateLocal(string mutation)
    {
        MixerNative.SessionMutateText(mutation);
        AdoptCanonical(session: Application.Current is App app ? app.Session : null);
    }

    /// <summary>Takes the core's canonical document back onto the session.</summary>
    private static void AdoptCanonical(Session? session)
    {
        if (session is null)
            return;
        AdoptCanonicalReplay(session);
    }

    /// An enabled RTMP row with no encode profile never opens a socket. Create
    /// the same default profile the settings page uses and point those rows at it.
    private static void EnsureStreamEncoder(Session session)
    {
        var missing = session.Outputs.Where(output =>
            output.Transport == OutputTransport.Rtmp
            && output.Enabled
            && session.StreamEncoders.All(encoder => encoder.Id != output.StreamEncoderId)).ToList();
        if (missing.Count == 0)
            return;
        if (session.StreamEncoders.Count == 0)
        {
            if (session.NextStreamEncoderId == 0)
                session.NextStreamEncoderId = 1;
            var unit = session.Units.Count > 0 ? session.Units[0].Id : 1UL;
            var gap = Loc.Language == AppLanguage.Ja ? "" : " ";
            session.StreamEncoders.Add(new StreamEncoderEntry
            {
                Id = session.NextStreamEncoderId++,
                Name = Loc.T("settings.encodeName") + gap + "1",
                SourceKind = OutputSourceKind.MuProgram,
                UnitId = unit,
                AudioUnitId = unit,
                Width = 1920,
                Height = 1080,
                FpsNum = 60_000,
                FpsDen = 1_001,
                VideoBitrate = 6_000_000,
                AudioBitrate = 128_000,
                Keyint = 120,
                EncoderThreads = 0,
                Encoder = "OpenH264",
                RefFrames = 1,
                Deblock = true
            });
        }
        var id = session.StreamEncoders[0].Id;
        foreach (var output in missing)
            output.StreamEncoderId = id;
    }

    public static bool RelinkInput(InputEntry input, string path)
    {
        if (input.Kind is not (InputKind.Still or InputKind.Video))
            return false;
        var trimmed = path.Trim();
        if (trimmed.Length == 0)
            return false;
        input.PathOrAddress = trimmed;
        return true;
    }

    public static int RelinkMissingMedia(Session session, IReadOnlyList<string> directories)
    {
        var unique = UniqueFilenames(directories);
        var count = 0;
        foreach (var input in session.Inputs)
        {
            if (!input.IsMissingMedia())
                continue;
            var name = System.IO.Path.GetFileName(input.PathOrAddress);
            if (string.IsNullOrEmpty(name))
                continue;
            if (!unique.TryGetValue(name, out var found))
                continue;
            input.PathOrAddress = found;
            count++;
        }
        return count;
    }

    private static Dictionary<string, string> UniqueFilenames(IReadOnlyList<string> directories)
    {
        var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var directory in directories)
        {
            var trimmed = directory.Trim();
            if (trimmed.Length == 0 || !System.IO.Directory.Exists(trimmed))
                continue;
            CollectFiles(trimmed, found, 0);
        }
        var unique = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, paths) in found)
        {
            var distinct = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (distinct.Count == 1)
                unique[name] = distinct[0];
        }
        return unique;
    }

    private static void CollectFiles(string directory, Dictionary<string, List<string>> found, int depth)
    {
        if (depth > 16)
            return;
        IEnumerable<string> entries;
        try
        {
            entries = System.IO.Directory.EnumerateFileSystemEntries(directory);
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        foreach (var path in entries)
        {
            try
            {
                if (System.IO.Directory.Exists(path))
                {
                    CollectFiles(path, found, depth + 1);
                    continue;
                }
            }
            catch (IOException)
            {
                continue;
            }
            var name = System.IO.Path.GetFileName(path);
            if (string.IsNullOrEmpty(name))
                continue;
            if (!found.TryGetValue(name, out var list))
            {
                list = [];
                found[name] = list;
            }
            list.Add(path);
        }
    }

    public static Session Load(string path, uint? historyIndex = null)
    {
        try
        {
            var json = historyIndex is uint index
                ? MixerNative.SessionLoadRevText(path, index)
                : MixerNative.SessionLoadText(path);
            var dto = JsonSerializer.Deserialize<Document>(json, Json)
                ?? throw new InvalidOperationException(Loc.Error("Load session", 3));
            var session = dto.ToSession();
            // A session written before the recording list existed names its recordings
            // only on the clips. Link them once, here, so playback and the deck use the
            // list from then on.
            if (ReplayModel.Parse(session) is { } replay)
                ReplayModel.EnsureRecordings(session, replay);
            return session;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (JsonException)
        {
            throw new InvalidOperationException(Loc.Error("Load session", 3));
        }
    }

    private sealed class Document
    {
        public int Version { get; set; } = 2;
        public SessionSettings Settings { get; set; } = new();
        public List<InputDto> Inputs { get; set; } = [];
        public List<SceneDto> Scenes { get; set; } = [];
        public List<UnitDto> Units { get; set; } = [];
        public List<TransitionPreset> Transitions { get; set; } = [];
        public List<OverlaySlot> Overlays { get; set; } = [];
        public ulong NextOverlayId { get; set; } = 1;
        public List<OutputEntry> Outputs { get; set; } = [];
        public List<StreamEncoderEntry> StreamEncoders { get; set; } = [];
        public List<MultiviewDto> Multiviews { get; set; } = [];
        public List<SceneLayoutPreset> ScenePresets { get; set; } = [];
        public List<string> InputTags { get; set; } = [];
        public List<string> SceneTags { get; set; } = [];
        public List<string> ReplayTags { get; set; } = [];
        public ulong NextInputId { get; set; }
        public ulong NextSceneId { get; set; }
        public ulong NextUnitId { get; set; }
        public ulong NextOutputId { get; set; }
        public ulong NextStreamEncoderId { get; set; } = 1;
        public ulong NextMultiviewId { get; set; }
        public ulong SelectedUnitId { get; set; }
        public HeadphoneEntry Headphone { get; set; } = new();
        public bool HeadphoneCopyMonitor { get; set; }
        public uint HeadphoneListenKind { get; set; }
        public ulong HeadphoneListenId { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? Replay { get; set; }

        public static Document From(Session session) => new()
        {
            Version = 2,
            Settings = session.Settings,
            Inputs = session.Inputs.Select(InputDto.From).ToList(),
            Scenes = session.Scenes.Select(SceneDto.From).ToList(),
            Units = session.Units.Select(UnitDto.From).ToList(),
            Transitions = [.. session.Transitions],
            Overlays = [.. session.Overlays],
            NextOverlayId = session.NextOverlayId,
            Outputs = session.Outputs.Select(output => output.Clone()).ToList(),
            StreamEncoders = session.StreamEncoders.Select(encoder => encoder.Clone()).ToList(),
            Multiviews = session.Multiviews.Select(MultiviewDto.From).ToList(),
            ScenePresets = session.ScenePresets.Select(preset => new SceneLayoutPreset
            {
                Name = preset.Name,
                Layers = [.. preset.Layers]
            }).ToList(),
            InputTags = [.. session.InputTags],
            SceneTags = [.. session.SceneTags],
            ReplayTags = [.. session.ReplayTags],
            NextInputId = session.NextInputId,
            NextSceneId = session.NextSceneId,
            NextUnitId = session.NextUnitId,
            NextOutputId = session.NextOutputId,
            NextStreamEncoderId = session.NextStreamEncoderId,
            NextMultiviewId = session.NextMultiviewId,
            SelectedUnitId = session.SelectedUnitId,
            Headphone = session.Headphone.Clone(),
            HeadphoneCopyMonitor = session.HeadphoneCopyMonitor,
            HeadphoneListenKind = session.HeadphoneListenKind,
            HeadphoneListenId = session.HeadphoneListenId,
            Replay = string.IsNullOrWhiteSpace(session.ReplayJson)
                ? null
                : JsonSerializer.Deserialize<JsonElement>(session.ReplayJson, Json)
        };

        public Session ToSession()
        {
            var session = new Session
            {
                SelectedUnitId = SelectedUnitId,
                Headphone = Headphone.Clone(),
                HeadphoneCopyMonitor = HeadphoneCopyMonitor,
                HeadphoneListenKind = HeadphoneListenKind,
                HeadphoneListenId = HeadphoneListenId,
                ReplayJson = Replay is { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null }
                    ? ""
                    : Replay?.GetRawText() ?? ""
            };
            session.Settings.AdoptFrom(Settings);
            foreach (var input in Inputs)
                session.Inputs.Add(input.ToEntry());
            foreach (var scene in Scenes)
                session.Scenes.Add(scene.ToEntry(session));
            foreach (var preset in Transitions)
                session.Transitions.Add(preset);
            foreach (var overlay in Overlays)
                session.Overlays.Add(overlay);
            session.NextOverlayId = NextOverlayId == 0 ? 1 : NextOverlayId;
            foreach (var unit in Units)
                session.Units.Add(unit.ToEntry());
            foreach (var output in Outputs)
                session.Outputs.Add(output);
            foreach (var encoder in StreamEncoders)
                session.StreamEncoders.Add(encoder.Clone());
            foreach (var layout in Multiviews)
                session.Multiviews.Add(layout.ToEntry(session));
            foreach (var preset in ScenePresets)
                session.ScenePresets.Add(preset);
            session.InputTags.AddRange(TagCatalog.NormalizeList(InputTags));
            session.SceneTags.AddRange(TagCatalog.NormalizeList(SceneTags));
            session.ReplayTags.AddRange(TagCatalog.NormalizeList(ReplayTags));
            foreach (var output in session.Outputs)
            {
                if (output.SourceKind == OutputSourceKind.Multiview)
                    output.AudioUnitId = 0;
            }
            session.MergeTagCatalogs();
            session.NextInputId = Math.Max(NextInputId, session.Inputs.Count == 0 ? 10 : session.Inputs.Max(item => item.Id) + 1);
            session.NextSceneId = Math.Max(NextSceneId, session.Scenes.Count == 0 ? 1 : session.Scenes.Max(item => item.Id) + 1);
            session.NextUnitId = Math.Max(NextUnitId, session.Units.Count == 0 ? 1 : session.Units.Max(item => item.Id) + 1);
            session.NextOutputId = Math.Max(NextOutputId, session.Outputs.Count == 0 ? 100 : session.Outputs.Max(item => item.Id) + 1);
            session.NextStreamEncoderId = Math.Max(
                NextStreamEncoderId == 0 ? 1 : NextStreamEncoderId,
                session.StreamEncoders.Count == 0 ? 1 : session.StreamEncoders.Max(item => item.Id) + 1);
            session.NextMultiviewId = Math.Max(NextMultiviewId, session.Multiviews.Count == 0 ? 1 : session.Multiviews.Max(item => item.Id) + 1);
            session.EnsureDefaultTransitions();
            if (session.Units.Count == 0)
            {
                session.Units.Add(new MixingUnitEntry { Id = 1, Name = "Mixing Unit 1" });
                session.NextUnitId = 2;
            }
            if (session.Scenes.Count == 0)
                session.AddScene("Scene 1", MixerNative.Bars);
            return session;
        }
    }

    private sealed class InputDto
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
        /// Decode OMT video on the GPU bit-identically to the CPU decoder. A publish
        /// replaces the whole document, so leaving it out reset the operator's choice.
        public bool OmtDecodeExact { get; set; }
        /// Decoder choice for video files and UVC cameras. A publish replaces the
        /// whole document, so leaving it out reset the operator's choice.
        public InputDecodePath DecodePath { get; set; } = InputDecodePath.Auto;
        public uint FrameBufferFrames { get; set; } = 1;
        public BandwidthSave BandwidthSave { get; set; } = BandwidthSave.NotOnPreviewOrProgram;
        public bool KeepFullOnMultiview { get; set; }
        public OmtQuality OmtQuality { get; set; } = OmtQuality.Default;
        public NdiQualityPolicy NdiQualityPolicy { get; set; } = NdiQualityPolicy.ProgramPreview;
        public bool VideoLoop { get; set; } = true;
        public VideoPlayWhen VideoPlayWhen { get; set; } = VideoPlayWhen.Never;
        public VideoTriggerWhen VideoRestartWhen { get; set; } = VideoTriggerWhen.Never;
        public VideoTriggerWhen VideoPauseWhen { get; set; } = VideoTriggerWhen.Never;
        public uint CaptureWidth { get; set; }
        public uint CaptureHeight { get; set; }
        public uint CaptureFpsNum { get; set; }
        public uint CaptureFpsDen { get; set; }
        /// Draw the OS cursor in a desktop capture.
        public bool DesktopCursor { get; set; } = true;
        public List<string> Tags { get; set; } = [];
        public MixSource MixSource { get; set; } = MixSource.MuProgram;
        public ulong MixTargetId { get; set; }
        public AudioCaptureMode AudioCaptureMode { get; set; } = AudioCaptureMode.Mic;
        public AudioDeviceKind AudioDeviceKind { get; set; } = AudioDeviceKind.None;
        public string AudioDeviceId { get; set; } = "";
        public int AudioMapLeft { get; set; }
        public int AudioMapRight { get; set; } = 1;
        public string AudioProcessExe { get; set; } = "";
        public string AudioProcessAumid { get; set; } = "";
        public string DecklinkMode { get; set; } = "";

        public static InputDto From(InputEntry input) => new()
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
            DecodePath = input.DecodePath,
            FrameBufferFrames = input.FrameBufferFrames == 0 ? 1 : Math.Clamp(input.FrameBufferFrames, 1u, 8u),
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
            MixSource = input.Kind == InputKind.Mix ? input.MixSource : MixSource.MuProgram,
            MixTargetId = input.Kind == InputKind.Mix ? input.MixTargetId : 0,
            AudioCaptureMode = input.Kind == InputKind.Audio ? input.AudioCaptureMode : AudioCaptureMode.Mic,
            AudioDeviceKind = input.Kind == InputKind.Audio ? input.AudioDeviceKind : AudioDeviceKind.None,
            AudioDeviceId = input.Kind == InputKind.Audio ? input.AudioDeviceId : "",
            AudioMapLeft = input.Kind == InputKind.Audio ? input.AudioMapLeft : 0,
            AudioMapRight = input.Kind == InputKind.Audio ? input.AudioMapRight : 1,
            AudioProcessExe = input.Kind == InputKind.Audio ? input.AudioProcessExe : "",
            AudioProcessAumid = input.Kind == InputKind.Audio ? input.AudioProcessAumid : "",
            DecklinkMode = input.Kind == InputKind.DeckLink ? input.DecklinkMode : ""
        };

        public InputEntry ToEntry() => new()
        {
            Id = Id,
            Guid = string.IsNullOrWhiteSpace(Guid) ? System.Guid.NewGuid().ToString() : Guid,
            Name = Name,
            Kind = Kind,
            PathOrAddress = PathOrAddress,
            ColorR = ColorR,
            ColorG = ColorG,
            ColorB = ColorB,
            Scroll = Scroll,
            ToneHz = ToneHz,
            ToneLevelDbfs = ToneLevelDbfs,
            AudioUnits = Kind == InputKind.Mix ? [] : [.. AudioUnits],
            Gain = MixerNative.MixerGain(Gain),
            Mute = Mute,
            UseGpu = UseGpu,
            OmtDecodeExact = OmtDecodeExact,
            DecodePath = DecodePath,
            FrameBufferFrames = FrameBufferFrames == 0 ? 1 : Math.Clamp(FrameBufferFrames, 1u, 8u),
            BandwidthSave = BandwidthSave,
            KeepFullOnMultiview = KeepFullOnMultiview,
            OmtQuality = OmtQuality,
            NdiQualityPolicy = NdiQualityPolicy,
            VideoLoop = VideoLoop,
            VideoPlayWhen = VideoPlayWhen,
            VideoRestartWhen = VideoRestartWhen,
            VideoPauseWhen = VideoPauseWhen,
            CaptureWidth = CaptureWidth,
            CaptureHeight = CaptureHeight,
            CaptureFpsNum = CaptureFpsNum,
            CaptureFpsDen = CaptureFpsDen,
            DesktopCursor = DesktopCursor,
            Tags = TagCatalog.NormalizeList(Tags),
            MixSource = Kind == InputKind.Mix ? MixSource : MixSource.MuProgram,
            MixTargetId = Kind == InputKind.Mix ? MixTargetId : 0,
            AudioCaptureMode = Kind == InputKind.Audio ? AudioCaptureMode : AudioCaptureMode.Mic,
            AudioDeviceKind = Kind == InputKind.Audio ? AudioDeviceKind : AudioDeviceKind.None,
            AudioDeviceId = Kind == InputKind.Audio ? AudioDeviceId : "",
            AudioMapLeft = Kind == InputKind.Audio ? AudioMapLeft : 0,
            AudioMapRight = Kind == InputKind.Audio ? AudioMapRight : 1,
            AudioProcessExe = Kind == InputKind.Audio ? AudioProcessExe : "",
            AudioProcessAumid = Kind == InputKind.Audio ? AudioProcessAumid : "",
            DecklinkMode = Kind == InputKind.DeckLink ? DecklinkMode : ""
        };
    }

    private sealed class SceneDto
    {
        public ulong Id { get; set; }
        public string Guid { get; set; } = "";
        public string Name { get; set; } = "";
        public List<SceneLayer> Layers { get; set; } = [];
        public List<string> Tags { get; set; } = [];
        public bool PreviewCollapsed { get; set; }
        /// <summary>
        /// The scene's framing. It has to travel with the scene: leaving it out resets the
        /// camera in the core, so the operator's framing jumps back the moment anything
        /// else is edited or a replay angle is chosen.
        /// </summary>
        public SceneCamera Camera { get; set; } = new();
        public List<SceneState> States { get; set; } = [];
        public List<SceneSequence> Sequences { get; set; } = [];

        public static SceneDto From(SceneEntry scene) => new()
        {
            Id = scene.Id,
            Guid = scene.Guid,
            Name = scene.Name,
            Layers = [.. scene.Layers],
            Tags = [.. scene.Tags],
            PreviewCollapsed = scene.PreviewCollapsed,
            Camera = scene.Camera.Clone(),
            States = [.. scene.States],
            Sequences = [.. scene.Sequences]
        };

        public SceneEntry ToEntry(Session session)
        {
            var scene = new SceneEntry
            {
                Id = Id,
                Guid = string.IsNullOrWhiteSpace(Guid) ? System.Guid.NewGuid().ToString() : Guid,
                Name = Name,
                MonitorId = session.NextMonitorId++,
                Tags = TagCatalog.NormalizeList(Tags),
                PreviewCollapsed = PreviewCollapsed,
                Camera = Camera.Clone()
            };
            foreach (var layer in Layers)
                scene.Layers.Add(layer);
            foreach (var state in States)
                scene.States.Add(state);
            foreach (var sequence in Sequences)
                scene.Sequences.Add(sequence);
            return scene;
        }
    }

    private sealed class UnitDto
    {
        public ulong Id { get; set; }
        public string Name { get; set; } = "";
        public uint Width { get; set; }
        public uint Height { get; set; }
        public uint FpsNum { get; set; }
        public uint FpsDen { get; set; }
        public List<ulong> OverlaysOnAir { get; set; } = [];
        public MuAudio Audio { get; set; } = new();
        public AudioLinkMode AudioLink { get; set; } = AudioLinkMode.Follow;
        public bool? AlwaysOnTop { get; set; }
        public ulong PreviewSceneId { get; set; }
        public ulong ProgramSceneId { get; set; }
        public SwitcherSceneFilter SwitcherSceneFilter { get; set; } = SwitcherSceneFilter.All;
        public List<ulong> SwitcherSceneIds { get; set; } = [];

        public static UnitDto From(MixingUnitEntry unit) => new()
        {
            Id = unit.Id,
            Name = unit.Name,
            Width = unit.Width,
            Height = unit.Height,
            FpsNum = unit.FpsNum,
            FpsDen = unit.FpsDen,
            OverlaysOnAir = [.. unit.OverlaysOnAir],
            Audio = unit.Audio.Clone(),
            AudioLink = unit.AudioLink,
            AlwaysOnTop = unit.AlwaysOnTop,
            PreviewSceneId = unit.PreviewSceneId,
            ProgramSceneId = unit.ProgramSceneId,
            SwitcherSceneFilter = unit.SwitcherSceneFilter,
            SwitcherSceneIds = [.. unit.SwitcherSceneIds]
        };

        public MixingUnitEntry ToEntry()
        {
            var unit = new MixingUnitEntry
            {
                Id = Id,
                Name = Name,
                Width = Width == 0 ? 1920 : Width,
                Height = Height == 0 ? 1080 : Height,
                FpsNum = FpsNum == 0 ? 60_000 : FpsNum,
                FpsDen = FpsDen == 0 ? 1_001 : FpsDen,
                Audio = Audio.Clone(),
                AudioLink = AudioLink,
                AlwaysOnTop = AlwaysOnTop ?? false,
                PreviewSceneId = PreviewSceneId,
                ProgramSceneId = ProgramSceneId,
                SwitcherSceneFilter = SwitcherSceneFilter
            };
            foreach (var id in OverlaysOnAir)
                unit.OverlaysOnAir.Add(id);
            foreach (var id in SwitcherSceneIds)
                unit.SwitcherSceneIds.Add(id);
            return unit;
        }
    }

    private sealed class MultiviewDto
    {
        public ulong Id { get; set; }
        public string Name { get; set; } = "";
        public ulong PreviewUnitId { get; set; }
        public ulong ProgramUnitId { get; set; }
        public uint PresentInterval { get; set; }
        public MultiviewTemplate Template { get; set; } = MultiviewTemplate.PreviewProgram8;
        public List<MvSlot> Tiles { get; set; } = [];
        public bool PreviewLabelFollow { get; set; } = true;
        public string PreviewLabel { get; set; } = "";
        public bool ProgramLabelFollow { get; set; } = true;
        public string ProgramLabel { get; set; } = "";
        public MvLabelAnchor? LabelAnchor { get; set; }
        public float? LabelSize { get; set; }
        public MvLabelUnit? LabelUnit { get; set; }
        public bool? AlwaysOnTop { get; set; }

        public static MultiviewDto From(MultiviewLayout layout) => new()
        {
            Id = layout.Id,
            Name = layout.Name,
            PreviewUnitId = layout.PreviewUnitId,
            ProgramUnitId = layout.ProgramUnitId,
            PresentInterval = layout.PresentInterval == 0 ? 0 : MultiviewLayout.ClampPresentInterval(layout.PresentInterval),
            Template = layout.Template,
            Tiles = [.. layout.Tiles],
            PreviewLabelFollow = layout.PreviewLabelFollow,
            PreviewLabel = layout.PreviewLabel ?? "",
            ProgramLabelFollow = layout.ProgramLabelFollow,
            ProgramLabel = layout.ProgramLabel ?? "",
            LabelAnchor = layout.LabelAnchor,
            LabelSize = layout.LabelSize,
            LabelUnit = layout.LabelUnit,
            AlwaysOnTop = layout.AlwaysOnTop
        };

        public MultiviewLayout ToEntry(Session session)
        {
            var layout = new MultiviewLayout
            {
                Id = Id,
                Name = string.IsNullOrWhiteSpace(Name) ? $"Multiview {Id}" : Name,
                MonitorId = session.NextMonitorId++,
                PreviewUnitId = PreviewUnitId == 0 ? session.Settings.DefaultMultiviewUnitId : PreviewUnitId,
                ProgramUnitId = ProgramUnitId == 0 ? session.Settings.DefaultMultiviewUnitId : ProgramUnitId,
                PresentInterval = PresentInterval == 0 ? 0 : MultiviewLayout.ClampPresentInterval(PresentInterval),
                Template = Template,
                PreviewLabelFollow = PreviewLabelFollow,
                PreviewLabel = PreviewLabel ?? "",
                ProgramLabelFollow = ProgramLabelFollow,
                ProgramLabel = ProgramLabel ?? "",
                LabelAnchor = LabelAnchor ?? session.Settings.MultiviewLabelAnchor,
                LabelSize = LabelSize ?? session.Settings.MultiviewLabelSize,
                LabelUnit = LabelUnit ?? session.Settings.MultiviewLabelUnit,
                AlwaysOnTop = AlwaysOnTop ?? false
            };
            foreach (var tile in Tiles)
                layout.Tiles.Add(tile);
            layout.EnsureTiles();
            return layout;
        }
    }

}

internal sealed class InputKindJsonConverter : JsonConverter<InputKind>
{
    public override InputKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        return text switch
        {
            "OMT" or "Omt" or "omt" => InputKind.OMT,
            "NDI" or "Ndi" or "ndi" => InputKind.NDI,
            "UVC" or "Uvc" or "uvc" => InputKind.UVC,
            "Desktop" or "desktop" => InputKind.Desktop,
            "Color" or "color" => InputKind.Color,
            "Bars" or "bars" => InputKind.Bars,
            "Black" or "black" => InputKind.Black,
            "Still" or "still" => InputKind.Still,
            "Video" or "video" => InputKind.Video,
            "Mix" or "mix" => InputKind.Mix,
            "Audio" or "audio" => InputKind.Audio,
            "DeckLink" or "deckLink" or "decklink" => InputKind.DeckLink,
            "Replay" or "replay" => InputKind.Replay,
            _ => throw new JsonException($"Unknown InputKind '{text}'.")
        };
    }

    public override void Write(Utf8JsonWriter writer, InputKind value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            InputKind.OMT => "OMT",
            InputKind.NDI => "NDI",
            InputKind.UVC => "UVC",
            InputKind.Desktop => "Desktop",
            InputKind.Audio => "Audio",
            _ => value.ToString()
        });
}

