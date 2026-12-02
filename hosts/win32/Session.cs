using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

public enum InputKind
{
    Color,
    Bars,
    Black,
    Still,
    Video,
    OMT,
    NDI,
    UVC,
    Mix,
    Audio,
    DeckLink,
    Replay
}

public enum AudioCaptureMode
{
    Mic,
    EndpointLoopback,
    ProcessLoopback
}

public enum MixSource
{
    MuPreview,
    MuProgram,
    SessionMultiview
}

/// Which decoder a video file or UVC camera may use. `Auto` keeps the OS default,
/// `Accelerated` requires the GPU path, `Cpu` stays on the CPU, and the two Windows
/// kinds name a path explicitly. The names match the session document's strings.
public enum InputDecodePath
{
    Auto,
    Accelerated,
    Cpu,
    MediaFoundation,
    VulkanVideo,
}

public enum BandwidthSave
{
    AlwaysLow = 0,
    NotOnProgram = 1,
    NotOnPreviewOrProgram = 2,
    AlwaysFull = 3
}

public enum OmtQuality
{
    Default = 0,
    Low = 1,
    Medium = 50,
    High = 100
}

public enum NdiQualityPolicy
{
    /// Full only while the input is on PGM.
    Program = 1,
    /// Full on PGM or PVW. The default.
    ProgramPreview = 0,
    AlwaysFull = 2,
    AlwaysReduced = 3
}

public enum OutputTransport
{
    Omt = 0,
    Ndi = 1,
    DeckLink = 2,
    Rtmp = 3
}

public enum OutputSourceKind
{
    Scene = 0,
    MuPreview = 1,
    MuProgram = 2,
    Multiview = 3,
    Input = 4
}

public enum MvSlotKind
{
    None,
    Input,
    Scene,
    MuPreview,
    MuProgram
}

public enum MultiviewTemplate
{
    PreviewProgram8,
    PreviewProgram8Bottom,
    PreviewProgram8Left,
    PreviewProgram8Right,
    PreviewProgram2,
    Quad4TopLeft,
    Quad4TopRight,
    Quad4BottomLeft,
    Quad4BottomRight,
    Large5TopLeft,
    Large5TopRight,
    Large5BottomLeft,
    Large5BottomRight,
    Grid2x2,
    Grid3x3,
    Grid4x4
}

internal static class MultiviewGeometry
{
    public static readonly (string Title, MultiviewTemplate[] Items)[] Groups =
    [
        ("Preview + Program + 8",
        [
            MultiviewTemplate.PreviewProgram8,
            MultiviewTemplate.PreviewProgram8Bottom,
            MultiviewTemplate.PreviewProgram8Left,
            MultiviewTemplate.PreviewProgram8Right
        ]),
        ("Preview + Program + 2", [MultiviewTemplate.PreviewProgram2]),
        ("1 + 5",
        [
            MultiviewTemplate.Large5TopLeft,
            MultiviewTemplate.Large5TopRight,
            MultiviewTemplate.Large5BottomLeft,
            MultiviewTemplate.Large5BottomRight
        ]),
        ("3 + 4",
        [
            MultiviewTemplate.Quad4TopLeft,
            MultiviewTemplate.Quad4TopRight,
            MultiviewTemplate.Quad4BottomLeft,
            MultiviewTemplate.Quad4BottomRight
        ]),
        ("Grid",
        [
            MultiviewTemplate.Grid2x2,
            MultiviewTemplate.Grid3x3,
            MultiviewTemplate.Grid4x4
        ])
    ];

    public static IEnumerable<MultiviewTemplate> Choices => Groups.SelectMany(group => group.Items);

    public static int TileCount(MultiviewTemplate template) => template switch
    {
        MultiviewTemplate.PreviewProgram2 or MultiviewTemplate.Grid2x2 => 4,
        MultiviewTemplate.Quad4TopLeft or MultiviewTemplate.Quad4TopRight
            or MultiviewTemplate.Quad4BottomLeft or MultiviewTemplate.Quad4BottomRight => 7,
        MultiviewTemplate.Large5TopLeft or MultiviewTemplate.Large5TopRight
            or MultiviewTemplate.Large5BottomLeft or MultiviewTemplate.Large5BottomRight => 6,
        MultiviewTemplate.Grid3x3 => 9,
        MultiviewTemplate.Grid4x4 => 16,
        _ => 10
    };

    public static string Title(MultiviewTemplate template) => template switch
    {
        MultiviewTemplate.PreviewProgram8 => "Buses on top",
        MultiviewTemplate.PreviewProgram8Bottom => "Buses on bottom",
        MultiviewTemplate.PreviewProgram8Left => "Buses on left",
        MultiviewTemplate.PreviewProgram8Right => "Buses on right",
        MultiviewTemplate.PreviewProgram2 => "Buses on top",
        MultiviewTemplate.Large5TopLeft => "Large top-left",
        MultiviewTemplate.Large5TopRight => "Large top-right",
        MultiviewTemplate.Large5BottomLeft => "Large bottom-left",
        MultiviewTemplate.Large5BottomRight => "Large bottom-right",
        MultiviewTemplate.Quad4TopLeft => "Four top-left",
        MultiviewTemplate.Quad4TopRight => "Four top-right",
        MultiviewTemplate.Quad4BottomLeft => "Four bottom-left",
        MultiviewTemplate.Quad4BottomRight => "Four bottom-right",
        MultiviewTemplate.Grid2x2 => "2×2",
        MultiviewTemplate.Grid3x3 => "3×3",
        MultiviewTemplate.Grid4x4 => "4×4",
        _ => template.ToString()
    };

    public static IReadOnlyList<MultiviewPane> Panes(MultiviewTemplate template)
    {
        var panes = new List<MultiviewPane>();
        switch (template)
        {
            case MultiviewTemplate.PreviewProgram2:
                panes.Add(new MultiviewPane(0f, 0f, 0.5f, 0.5f));
                panes.Add(new MultiviewPane(0.5f, 0f, 0.5f, 0.5f));
                AddGrid(panes, 2, 1, 0f, 0.5f, 1f, 0.5f);
                break;
            case MultiviewTemplate.PreviewProgram8:
                panes.Add(new MultiviewPane(0f, 0f, 0.5f, 0.5f));
                panes.Add(new MultiviewPane(0.5f, 0f, 0.5f, 0.5f));
                AddGrid(panes, 4, 2, 0f, 0.5f, 1f, 0.5f);
                break;
            case MultiviewTemplate.PreviewProgram8Bottom:
                AddGrid(panes, 4, 2, 0f, 0f, 1f, 0.5f);
                panes.Add(new MultiviewPane(0f, 0.5f, 0.5f, 0.5f));
                panes.Add(new MultiviewPane(0.5f, 0.5f, 0.5f, 0.5f));
                break;
            case MultiviewTemplate.PreviewProgram8Left:
                panes.Add(new MultiviewPane(0f, 0.5f, 0.5f, 0.5f));
                panes.Add(new MultiviewPane(0f, 0f, 0.5f, 0.5f));
                AddGrid(panes, 2, 4, 0.5f, 0f, 0.5f, 1f);
                break;
            case MultiviewTemplate.PreviewProgram8Right:
                AddGrid(panes, 2, 4, 0f, 0f, 0.5f, 1f);
                panes.Add(new MultiviewPane(0.5f, 0.5f, 0.5f, 0.5f));
                panes.Add(new MultiviewPane(0.5f, 0f, 0.5f, 0.5f));
                break;
            case MultiviewTemplate.Quad4TopLeft:
                AddQuad4(panes, 0);
                break;
            case MultiviewTemplate.Quad4TopRight:
                AddQuad4(panes, 1);
                break;
            case MultiviewTemplate.Quad4BottomLeft:
                AddQuad4(panes, 2);
                break;
            case MultiviewTemplate.Quad4BottomRight:
                AddQuad4(panes, 3);
                break;
            case MultiviewTemplate.Large5TopLeft:
                AddLarge5(panes, 0, 0);
                break;
            case MultiviewTemplate.Large5TopRight:
                AddLarge5(panes, 1, 0);
                break;
            case MultiviewTemplate.Large5BottomLeft:
                AddLarge5(panes, 0, 1);
                break;
            case MultiviewTemplate.Large5BottomRight:
                AddLarge5(panes, 1, 1);
                break;
            case MultiviewTemplate.Grid3x3:
                AddGrid(panes, 3, 3, 0f, 0f, 1f, 1f);
                break;
            case MultiviewTemplate.Grid4x4:
                AddGrid(panes, 4, 4, 0f, 0f, 1f, 1f);
                break;
            default:
                AddGrid(panes, 2, 2, 0f, 0f, 1f, 1f);
                break;
        }
        return panes;
    }

    private static void AddGrid(List<MultiviewPane> panes, int cols, int rows, float x, float y, float w, float h)
    {
        for (var i = 0; i < cols * rows; i++)
        {
            var col = i % cols;
            var row = i / cols;
            var x0 = x + w * col / cols;
            var y0 = y + h * row / rows;
            var x1 = x + w * (col + 1) / cols;
            var y1 = y + h * (row + 1) / rows;
            panes.Add(new MultiviewPane(x0, y0, x1 - x0, y1 - y0));
        }
    }

    private static void AddQuad4(List<MultiviewPane> panes, int smallQuad)
    {
        for (var quad = 0; quad < 4; quad++)
        {
            var x = quad % 2 * 0.5f;
            var y = quad / 2 * 0.5f;
            if (quad == smallQuad)
                AddGrid(panes, 2, 2, x, y, 0.5f, 0.5f);
            else
                panes.Add(new MultiviewPane(x, y, 0.5f, 0.5f));
        }
    }

    private static void AddLarge5(List<MultiviewPane> panes, int largeCol, int largeRow)
    {
        var x0 = largeCol / 3f;
        var y0 = largeRow / 3f;
        var x1 = (largeCol + 2) / 3f;
        var y1 = (largeRow + 2) / 3f;
        panes.Add(new MultiviewPane(x0, y0, x1 - x0, y1 - y0));
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                if (col >= largeCol && col < largeCol + 2 && row >= largeRow && row < largeRow + 2)
                    continue;
                var sx0 = col / 3f;
                var sy0 = row / 3f;
                var sx1 = (col + 1) / 3f;
                var sy1 = (row + 1) / 3f;
                panes.Add(new MultiviewPane(sx0, sy0, sx1 - sx0, sy1 - sy0));
            }
        }
    }
}

internal readonly record struct MultiviewPane(float X, float Y, float Width, float Height);

public enum VideoPlayWhen
{
    Never = 0,
    OnActive = 1,
    OnPreview = 2,
    Always = 3
}

public enum VideoTriggerWhen
{
    Never = 0,
    OnActive = 1,
    OnDeactivated = 2,
    OnPreview = 3
}

public sealed class MvSlot
{
    public MvSlotKind Kind { get; set; }
    public ulong SourceId { get; set; }
    public bool LabelFollow { get; set; } = true;
    public string Label { get; set; } = "";
}

public sealed class InputEntry
{
    public ulong Id { get; init; }
    public string Guid { get; set; } = System.Guid.NewGuid().ToString();
    public required string Name { get; set; }
    public InputKind Kind { get; set; }
    public string? PathOrAddress { get; set; }
    public float ColorR { get; set; } = 1;
    public float ColorG { get; set; }
    public float ColorB { get; set; }
    public bool Scroll { get; set; }
    public float ToneHz { get; set; }
    public float ToneLevelDbfs { get; set; } = -20;
    public List<ulong> AudioUnits { get; set; } = [];
    public float Gain { get; set; } = 1;
    public bool Mute { get; set; }
    public bool UseGpu { get; set; }
    /// Decode OMT video on the GPU bit-identically to the CPU decoder.
    public bool OmtDecodeExact { get; set; }
    /// Decoder choice for video files and UVC cameras.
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
    public bool Unavailable =>
        Kind == InputKind.DeckLink && !InputKindNames.DeckLinkInputAllowed();
    public string? UnavailableTip => Unavailable ? Loc.T("msg.planDecklinkInput") : null;
    public bool VideoStartsPlaying =>
        VideoPlayWhen is VideoPlayWhen.Never or VideoPlayWhen.Always;

    internal bool IsMissingMedia() =>
        Kind is InputKind.Still or InputKind.Video
        && (string.IsNullOrWhiteSpace(PathOrAddress) || !File.Exists(PathOrAddress));

    public string ListLabel
    {
        get
        {
            var name = !HostRole.IsRemote && IsMissingMedia()
                ? $"{Name} ({Loc.T("input.invalid")})"
                : Name;
            var number = ListNumber();
            return number > 0 ? $"{number}. {name}" : name;
        }
    }

    public override string ToString() => ListLabel;

    private int ListNumber()
    {
        if (Application.Current is not App app)
            return 0;
        var index = app.Session.Inputs.FindIndex(item => item.Id == Id);
        return index >= 0 ? index + 1 : 0;
    }
    public bool IsBuiltin => Id is MixerNative.Color or MixerNative.Bars or MixerNative.Black or MixerNative.Blue;
}

internal static class InputKindNames
{
    public static readonly InputKind[] TabKinds =
    [
        InputKind.Color,
        InputKind.Still,
        InputKind.Video,
        InputKind.OMT,
        InputKind.NDI,
        InputKind.UVC,
        InputKind.DeckLink,
        InputKind.Mix,
        InputKind.Audio,
        InputKind.Replay
    ];

    public static string Category(InputKind kind) => kind switch
    {
        InputKind.Color or InputKind.Bars or InputKind.Black => "Colours",
        InputKind.Still => "Still",
        InputKind.Video => "Video",
        InputKind.OMT => "OMT",
        InputKind.NDI => "NDI®",
        InputKind.UVC => "UVC",
        InputKind.Mix => "Mix",
        InputKind.Audio => "Audio",
        InputKind.DeckLink => "DeckLink",
        InputKind.Replay => "Replay",
        _ => kind.ToString()
    };

    public static uint MixSourceKind(MixSource source) => source switch
    {
        MixSource.MuPreview => MixerNative.SrcKindMuPreview,
        MixSource.SessionMultiview => MixerNative.SrcKindMuMultiview,
        _ => MixerNative.SrcKindMuProgram
    };

    public static bool UnitUsesSource(Session session, MixingUnitEntry unit, ulong sourceId)
    {
        if (session.Overlays.Any(overlay => overlay.SceneGpuId == sourceId))
            return true;
        unsafe
        {
            var state = new UnitState();
            if (MixerNative.GetUnitState(unit.Id, &state) == 0)
            {
                if (state.ProgramSource == sourceId || state.PreviewSource == sourceId)
                    return true;
                if (SceneUses(session, state.ProgramSource, sourceId)
                    || SceneUses(session, state.PreviewSource, sourceId))
                    return true;
            }
        }
        return session.Overlays.Any(overlay => SceneUses(session, overlay.SceneGpuId, sourceId));
    }

    private static bool SceneUses(Session session, ulong sceneGpuId, ulong sourceId) =>
        session.Scenes.Any(scene =>
            scene.GpuId == sceneGpuId && scene.Layers.Any(layer => layer.InputId == sourceId));

    public static bool DeckLinkInputAllowed()
    {
        var caps = MixerNative.QueryCapabilities();
        return caps.DecklinkLinked != 0 && caps.DecklinkInputLimit != 0;
    }

    public static bool SameCategory(InputKind left, InputKind right) =>
        left == right || (IsColour(left) && IsColour(right));

    public static bool IsColour(InputKind kind) =>
        kind is InputKind.Color or InputKind.Bars or InputKind.Black;
}

public enum CropEdit
{
    All,
    Left,
    Up,
    Right,
    Down
}

internal static class CropInsets
{
    public static void FromRect(float x, float y, float w, float h, out float left, out float up, out float right, out float down)
    {
        left = x;
        up = y;
        right = 1f - x - w;
        down = 1f - y - h;
    }

    public static void Apply(ref float x, ref float y, ref float w, ref float h, CropEdit edit, float? value = null)
    {
        FromRect(x, y, w, h, out var left, out var up, out var right, out var down);
        if (value is float inset)
        {
            switch (edit)
            {
                case CropEdit.Left: left = inset; break;
                case CropEdit.Up: up = inset; break;
                case CropEdit.Right: right = inset; break;
                case CropEdit.Down: down = inset; break;
            }
        }
        left = Math.Max(0, left);
        up = Math.Max(0, up);
        right = Math.Max(0, right);
        down = Math.Max(0, down);
        switch (edit)
        {
            case CropEdit.Left:
                left = Math.Clamp(left, 0, Math.Max(0, 1 - right));
                break;
            case CropEdit.Up:
                up = Math.Clamp(up, 0, Math.Max(0, 1 - down));
                break;
            case CropEdit.Right:
                right = Math.Clamp(right, 0, Math.Max(0, 1 - left));
                break;
            case CropEdit.Down:
                down = Math.Clamp(down, 0, Math.Max(0, 1 - up));
                break;
            default:
                left = Math.Clamp(left, 0, 1);
                up = Math.Clamp(up, 0, 1);
                right = Math.Clamp(right, 0, Math.Max(0, 1 - left));
                down = Math.Clamp(down, 0, Math.Max(0, 1 - up));
                break;
        }
        x = left;
        y = up;
        w = Math.Max(0, 1 - left - right);
        h = Math.Max(0, 1 - up - down);
    }
}

public sealed class SceneLayer
{
    public ulong InputId { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; } = 1;
    public float Height { get; set; } = 1;
    public float Opacity { get; set; } = 1;
    public int Z { get; set; }
    public bool AudioFollow { get; set; } = true;
    public bool Locked { get; set; }
    public bool Hidden { get; set; }
    public bool SizeLinked { get; set; } = true;
    public float CropX { get; set; }
    public float CropY { get; set; }
    public float CropWidth { get; set; } = 1;
    public float CropHeight { get; set; } = 1;
    public ulong LayerId { get; set; }

    public void SetCropInset(CropEdit edit, float value)
    {
        var x = CropX;
        var y = CropY;
        var w = CropWidth;
        var h = CropHeight;
        CropInsets.Apply(ref x, ref y, ref w, ref h, edit, value);
        CropX = x;
        CropY = y;
        CropWidth = w;
        CropHeight = h;
    }

    public void ClampCrop(float minX = 0f, float minY = 0f, CropEdit edit = CropEdit.All)
    {
        var x = CropX;
        var y = CropY;
        var w = CropWidth;
        var h = CropHeight;
        CropInsets.Apply(ref x, ref y, ref w, ref h, edit);
        CropX = x;
        CropY = y;
        CropWidth = w;
        CropHeight = h;
    }

    public void ResetLayout()
    {
        X = 0;
        Y = 0;
        Width = 1;
        Height = 1;
        SizeLinked = true;
        ResetLayoutExtras();
    }

    public void ResetLayoutExtras()
    {
        Opacity = 1;
        CropX = 0;
        CropY = 0;
        CropWidth = 1;
        CropHeight = 1;
    }
}

public sealed class SceneEntry
{
    public ulong Id { get; set; }
    public string Guid { get; set; } = System.Guid.NewGuid().ToString();
    public required string Name { get; set; }
    public ulong MonitorId { get; set; }
    public List<SceneLayer> Layers { get; } = [];
    public List<SceneState> States { get; } = [];
    public List<SceneSequence> Sequences { get; } = [];
    public List<string> Tags { get; set; } = [];
    public bool PreviewCollapsed { get; set; }
    public SceneCamera Camera { get; set; } = new();
    public ulong GpuId => MixerNative.SceneBase | Id;
    public override string ToString() => Name;

    public void AssignLayerIds()
    {
        ulong next = 0;
        foreach (var layer in Layers)
        {
            if (layer.LayerId > next)
                next = layer.LayerId;
        }
        var seen = new HashSet<ulong>();
        foreach (var layer in Layers)
        {
            if (layer.LayerId == 0 || !seen.Add(layer.LayerId))
            {
                next++;
                layer.LayerId = next;
                seen.Add(layer.LayerId);
            }
        }
    }
}

public sealed class BezierHandles
{
    public float X1 { get; set; }
    public float Y1 { get; set; }
    public float X2 { get; set; } = 1;
    public float Y2 { get; set; } = 1;
}

public sealed class SceneLayerGeom
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; } = 1;
    public float Height { get; set; } = 1;
    public float Opacity { get; set; } = 1;
    public int Z { get; set; }
    public float CropX { get; set; }
    public float CropY { get; set; }
    public float CropWidth { get; set; } = 1;
    public float CropHeight { get; set; } = 1;

    public static SceneLayerGeom From(SceneLayer layer) => new()
    {
        X = layer.X,
        Y = layer.Y,
        Width = layer.Width,
        Height = layer.Height,
        Opacity = layer.Opacity,
        Z = layer.Z,
        CropX = layer.CropX,
        CropY = layer.CropY,
        CropWidth = layer.CropWidth,
        CropHeight = layer.CropHeight
    };
}

public sealed class LayerKey
{
    public ulong LayerId { get; set; }
    public SceneLayerGeom Geom { get; set; } = new();
}

public sealed class Motion
{
    public uint DurationFrames { get; set; } = 15;
    public uint Easing { get; set; }
    public BezierHandles? Bezier { get; set; }
}

public sealed class SceneCamera
{
    public float X { get; set; } = 0.5f;
    public float Y { get; set; } = 0.5f;
    public float Zoom { get; set; } = 1f;

    public SceneCamera Clone() => new() { X = X, Y = Y, Zoom = Zoom };
}

public sealed class SceneState
{
    public ulong Id { get; set; }
    public string Name { get; set; } = "";
    public List<LayerKey> Layers { get; set; } = [];
    public SceneCamera? Camera { get; set; }
    public Motion Enter { get; set; } = new();
}

public sealed class SequenceStep
{
    public ulong StateId { get; set; }
    public Motion? Motion { get; set; }
    public uint HoldFrames { get; set; }
    /// <summary>Replay action fired when the step is reached.</summary>
    public SequenceReplayAction? Replay { get; set; }
}

/// <summary>What an animation step does to Replay.</summary>
public sealed class SequenceReplayAction
{
    public uint Channel { get; set; }
    /// <summary>Empty means the newest clip on the channel.</summary>
    public string ClipUid { get; set; } = "";
    public bool Play { get; set; }
}

public sealed class SceneSequence
{
    public ulong Id { get; set; }
    public string Name { get; set; } = "";
    public List<SequenceStep> Steps { get; set; } = [];
}

public sealed class TransitionPreset
{
    public uint Kind { get; set; } = MixerNative.TransitionFade;
    public uint DurationValue { get; set; } = 30;
    public uint DurationUnit { get; set; }
    public bool Swap { get; set; } = true;
    public bool KeepPreview { get; set; } = true;
    public uint Easing { get; set; }
    public BezierHandles? Bezier { get; set; }
    public uint Direction { get; set; }
    public float DipR { get; set; }
    public float DipG { get; set; }
    public float DipB { get; set; }
    public float DipA { get; set; } = 1;
    public float Softness { get; set; } = 0.02f;
    public float Param { get; set; }
    public string? CustomWgsl { get; set; }
    public string Label => MixerNative.TransitionLabel(Kind);

    public bool HasDuration => Kind != MixerNative.TransitionCut;
    public bool HasEasing => HasDuration;
    public bool HasDirection => TransitionCatalog.Info(Kind).HasDirection;
    public bool HasDipColor => TransitionCatalog.Info(Kind).HasDipColor;
    public bool HasSoftness => TransitionCatalog.ShowsSoftness(Kind);
    public bool HasParam => TransitionCatalog.Info(Kind).HasParam;
    public bool HasCustomWgsl => Kind == MixerNative.TransitionCustom;

    public uint DurationMsFor(MixingUnitEntry unit) =>
        DurationUnit == MixerNative.DurationMs
            ? Math.Max(1, DurationValue)
            : unit.DurationMs(DurationValue);

    public uint DurationFrames(SessionSettings settings) =>
        settings.FramesFor(DurationValue, DurationUnit);

    public uint DurationMsForMaster(SessionSettings settings) =>
        DurationUnit == MixerNative.DurationMs
            ? Math.Max(1, DurationValue)
            : settings.WallMs(Math.Max(1, DurationValue));

    internal EivizCurve Curve()
    {
        var bezier = Bezier;
        return new EivizCurve
        {
            Kind = Easing,
            X1 = bezier?.X1 ?? 0,
            Y1 = bezier?.Y1 ?? 0,
            X2 = bezier?.X2 ?? 1,
            Y2 = bezier?.Y2 ?? 1
        };
    }

    internal bool ApplyAuto(ulong unitId, MixingUnitEntry unit) =>
        MixerApply.Auto(unitId, unit, this);
}

public enum OverlaySourceKind
{
    Scene,
    Input
}

public sealed class OverlaySlot
{
    public ulong Id { get; set; }
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonNumberEnumConverter<OverlaySourceKind>))]
    public OverlaySourceKind SourceKind { get; set; }
    public ulong SceneGpuId { get; set; }
    public float X { get; set; } = 0.62f;
    public float Y { get; set; } = 0.08f;
    public float Width { get; set; } = 0.32f;
    public float Height { get; set; } = 0.32f;
    public float Opacity { get; set; } = 1;
    public int Z { get; set; }
    public uint TransitionKind { get; set; } = MixerNative.TransitionFade;
    public uint DurationValue { get; set; } = 15;
    public uint DurationUnit { get; set; }
    public uint Easing { get; set; }
    public BezierHandles? Bezier { get; set; }
    public bool AudioFollow { get; set; } = true;
    public bool Locked { get; set; }
    public bool Hidden { get; set; }
    public bool SizeLinked { get; set; } = true;
    public float CropX { get; set; }
    public float CropY { get; set; }
    public float CropWidth { get; set; } = 1;
    public float CropHeight { get; set; } = 1;

    public string DisplayName(Session session) =>
        SourceKind == OverlaySourceKind.Input
            ? session.Inputs.FirstOrDefault(item => item.Id == SceneGpuId)?.ListLabel ?? "Input"
            : session.Scenes.FirstOrDefault(item => item.GpuId == SceneGpuId)?.Name ?? "Scene";

    public void SetCropInset(CropEdit edit, float value)
    {
        var x = CropX;
        var y = CropY;
        var w = CropWidth;
        var h = CropHeight;
        CropInsets.Apply(ref x, ref y, ref w, ref h, edit, value);
        CropX = x;
        CropY = y;
        CropWidth = w;
        CropHeight = h;
    }

    public void ClampCrop(float minX = 0f, float minY = 0f, CropEdit edit = CropEdit.All)
    {
        var x = CropX;
        var y = CropY;
        var w = CropWidth;
        var h = CropHeight;
        CropInsets.Apply(ref x, ref y, ref w, ref h, edit);
        CropX = x;
        CropY = y;
        CropWidth = w;
        CropHeight = h;
    }

    public void ResetLayout()
    {
        X = 0.62f;
        Y = 0.08f;
        Width = 0.32f;
        Height = 0.32f;
        SizeLinked = true;
        Opacity = 1;
        CropX = 0;
        CropY = 0;
        CropWidth = 1;
        CropHeight = 1;
    }
}

public sealed class SceneLayoutPreset
{
    public required string Name { get; set; }
    public List<SceneLayer> Layers { get; set; } = [];
}

public sealed class MultiviewLayout
{
    public ulong Id { get; set; }
    public required string Name { get; set; }
    public ulong MonitorId { get; set; }
    public ulong PreviewUnitId { get; set; } = 1;
    public ulong ProgramUnitId { get; set; } = 1;
    public uint PresentInterval { get; set; }
    public MultiviewTemplate Template { get; set; } = MultiviewTemplate.PreviewProgram8;
    public List<MvSlot> Tiles { get; } = [];
    public bool PreviewLabelFollow { get; set; } = true;
    public string PreviewLabel { get; set; } = "";
    public bool ProgramLabelFollow { get; set; } = true;
    public string ProgramLabel { get; set; } = "";
    public MvLabelAnchor? LabelAnchor { get; set; }
    public float? LabelSize { get; set; }
    public MvLabelUnit? LabelUnit { get; set; }
    public bool AlwaysOnTop { get; set; } = true;
    public ulong GpuId => MixerNative.MultiviewBase | Id;
    public override string ToString() => Name;

    public static uint ClampPresentInterval(uint frames) => Math.Clamp(frames, 1u, 8u);

    public uint ResolvedPresentInterval(SessionSettings settings)
    {
        if (PresentInterval == 0)
            return ClampPresentInterval(settings.DefaultPresentInterval == 0 ? 2 : settings.DefaultPresentInterval);
        return ClampPresentInterval(PresentInterval);
    }

    public void PushPresentInterval(SessionSettings settings) =>
        MixerNative.SetMonitorPresentInterval(MonitorId, ResolvedPresentInterval(settings));

    public MvLabelAnchor ResolvedLabelAnchor(SessionSettings settings) =>
        LabelAnchor ?? settings.MultiviewLabelAnchor;

    public float ResolvedLabelSize(SessionSettings settings)
    {
        var size = LabelSize ?? settings.MultiviewLabelSize;
        return size <= 0 ? 18 : Math.Clamp(size, 1f, 200f);
    }

    public MvLabelUnit ResolvedLabelUnit(SessionSettings settings) =>
        LabelUnit ?? settings.MultiviewLabelUnit;

    public void PushLabelStyle(SessionSettings settings) =>
        MixerNative.ThrowIfFailed(
            MixerNative.SetMvLabel(
                GpuId,
                ResolvedLabelSize(settings),
                ResolvedLabelUnit(settings) == MvLabelUnit.Percent ? 1u : 0u,
                ResolvedLabelAnchor(settings) == MvLabelAnchor.Top ? 1u : 0u),
            "Set Multiview label");

    public void EnsureTiles()
    {
        AbsorbFixedBusPanes();
        var want = MultiviewGeometry.TileCount(Template);
        while (Tiles.Count < want)
            Tiles.Add(new MvSlot());
        while (Tiles.Count > want)
            Tiles.RemoveAt(Tiles.Count - 1);
    }

    private void AbsorbFixedBusPanes()
    {
        var buses = new[]
        {
            new MvSlot
            {
                Kind = MvSlotKind.MuPreview,
                SourceId = PreviewUnitId == 0 ? 1 : PreviewUnitId,
                LabelFollow = PreviewLabelFollow,
                Label = PreviewLabel ?? ""
            },
            new MvSlot
            {
                Kind = MvSlotKind.MuProgram,
                SourceId = ProgramUnitId == 0 ? 1 : ProgramUnitId,
                LabelFollow = ProgramLabelFollow,
                Label = ProgramLabel ?? ""
            }
        };
        switch (Template)
        {
            case MultiviewTemplate.PreviewProgram2 when Tiles.Count == 2:
            case MultiviewTemplate.PreviewProgram8 or MultiviewTemplate.PreviewProgram8Left when Tiles.Count == 8:
                Tiles.InsertRange(0, buses);
                break;
            case MultiviewTemplate.PreviewProgram8Bottom or MultiviewTemplate.PreviewProgram8Right when Tiles.Count == 8:
                Tiles.AddRange(buses);
                break;
        }
    }

    public void SeedDefaultBuses(ulong unitId)
    {
        if (unitId == 0 || Tiles.Count < 2)
            return;
        if (Tiles.Any(tile => tile.Kind != MvSlotKind.None))
            return;
        Tiles[0].Kind = MvSlotKind.MuPreview;
        Tiles[0].SourceId = unitId;
        Tiles[1].Kind = MvSlotKind.MuProgram;
        Tiles[1].SourceId = unitId;
    }
}

public enum SwitcherSceneFilter
{
    All,
    Include,
    Exclude
}

public sealed class MixingUnitEntry
{
    public ulong Id { get; set; }
    public required string Name { get; set; }
    public uint Width { get; set; } = 1920;
    public uint Height { get; set; } = 1080;
    public uint FpsNum { get; set; } = 60_000;
    public uint FpsDen { get; set; } = 1_001;
    public List<ulong> OverlaysOnAir { get; } = [];
    public MuAudio Audio { get; set; } = new();
    public AudioLinkMode AudioLink { get; set; } = AudioLinkMode.Follow;
    public bool AlwaysOnTop { get; set; } = true;
    public ulong PreviewSceneId { get; set; }
    public ulong ProgramSceneId { get; set; }
    public SwitcherSceneFilter SwitcherSceneFilter { get; set; } = SwitcherSceneFilter.All;
    public List<ulong> SwitcherSceneIds { get; } = [];
    public override string ToString() => $"{Name}  {Width}x{Height} {FormatFps()}";

    public bool ShowsOnSwitcher(SceneEntry scene) => SwitcherSceneFilter switch
    {
        SwitcherSceneFilter.Include => SwitcherSceneIds.Contains(scene.Id),
        SwitcherSceneFilter.Exclude => !SwitcherSceneIds.Contains(scene.Id),
        _ => true
    };

    public string FormatFps()
    {
        if (FpsNum == 24_000 && FpsDen == 1_001)
            return "23.976p";
        if (FpsNum == 30_000 && FpsDen == 1_001)
            return "29.97p";
        if (FpsNum == 60_000 && FpsDen == 1_001)
            return "59.94p";
        if (FpsNum == 120_000 && FpsDen == 1_001)
            return "119.88p";
        if (FpsDen == 1)
            return $"{FpsNum}p";
        return $"{FpsNum}/{FpsDen}";
    }

    public uint DurationMs(uint frames) =>
        (uint)Math.Max(1, Math.Round(frames * 1000.0 * FpsDen / FpsNum));

}

public sealed class OutputEntry
{
    public ulong Id { get; set; }
    public required string Name { get; set; }
    public OutputTransport Transport { get; set; } = OutputTransport.Omt;
    public OutputSourceKind SourceKind { get; set; } = OutputSourceKind.MuProgram;
    public ulong SourceId { get; set; }
    public ulong UnitId { get; set; } = 1;
    public bool UseGpu { get; set; }
    public bool Enabled { get; set; } = true;
    public ulong AudioUnitId { get; set; }
    public bool SkipEncodeWhenNoReceivers { get; set; } = true;
    public uint Width { get; set; }
    public uint Height { get; set; }
    public uint FpsNum { get; set; }
    public uint FpsDen { get; set; }
    public string DecklinkDevice { get; set; } = "";
    public string DecklinkMode { get; set; } = "";
    public bool DecklinkExternalKey { get; set; }
    public string RtmpUrl { get; set; } = "";
    public string RtmpSecretRef { get; set; } = "";
    public ulong StreamEncoderId { get; set; }

    public OutputEntry Clone() => new()
    {
        Id = Id,
        Name = Name,
        Transport = Transport,
        SourceKind = SourceKind,
        SourceId = SourceId,
        UnitId = UnitId,
        UseGpu = UseGpu,
        Enabled = Enabled,
        AudioUnitId = AudioUnitId,
        SkipEncodeWhenNoReceivers = SkipEncodeWhenNoReceivers,
        Width = Width,
        Height = Height,
        FpsNum = FpsNum,
        FpsDen = FpsDen,
        DecklinkDevice = DecklinkDevice,
        DecklinkMode = DecklinkMode,
        DecklinkExternalKey = DecklinkExternalKey,
        RtmpUrl = RtmpUrl,
        RtmpSecretRef = RtmpSecretRef,
        StreamEncoderId = StreamEncoderId
    };
}

public sealed class StreamEncoderEntry
{
    public ulong Id { get; set; }
    public string Name { get; set; } = "";
    public OutputSourceKind SourceKind { get; set; } = OutputSourceKind.MuProgram;
    public ulong SourceId { get; set; }
    public ulong UnitId { get; set; } = 1;
    public ulong AudioUnitId { get; set; } = 1;
    public uint Width { get; set; } = 1920;
    public uint Height { get; set; } = 1080;
    public uint FpsNum { get; set; } = 60_000;
    public uint FpsDen { get; set; } = 1_001;
    public uint VideoBitrate { get; set; } = 6_000_000;
    public uint AudioBitrate { get; set; } = 128_000;
    public uint Keyint { get; set; } = 120;
    public bool VideoOnly { get; set; }
    public uint EncoderThreads { get; set; }
    public uint BufferMs { get; set; }
    public string Encoder { get; set; } = "OpenH264";
    // Encoder device the operator picked, by the name the mixer reports.
    // Empty uses the mixer's own order.
    public string EncoderDevice { get; set; } = "";
    public uint Complexity { get; set; }
    public uint RefFrames { get; set; } = 1;
    public bool Cabac { get; set; }
    public bool Deblock { get; set; } = true;
    public bool BackgroundDetection { get; set; } = true;
    public bool AdaptiveQuant { get; set; }
    public bool SceneChange { get; set; }
    public uint AudioDelayMs { get; set; }
    // Folded in Settings > Streaming.
    public bool Collapsed { get; set; }

    public StreamEncoderEntry Clone() => new()
    {
        Id = Id,
        Name = Name,
        SourceKind = SourceKind,
        SourceId = SourceId,
        UnitId = UnitId,
        AudioUnitId = AudioUnitId,
        Width = Width,
        Height = Height,
        FpsNum = FpsNum,
        FpsDen = FpsDen,
        VideoBitrate = VideoBitrate,
        AudioBitrate = AudioBitrate,
        Keyint = Keyint,
        VideoOnly = VideoOnly,
        EncoderThreads = EncoderThreads,
        BufferMs = BufferMs,
        Encoder = Encoder,
        EncoderDevice = EncoderDevice,
        Complexity = Complexity,
        RefFrames = RefFrames,
        Cabac = Cabac,
        Deblock = Deblock,
        BackgroundDetection = BackgroundDetection,
        AdaptiveQuant = AdaptiveQuant,
        SceneChange = SceneChange,
        AudioDelayMs = AudioDelayMs,
        Collapsed = Collapsed
    };
}

public enum MvLabelUnit
{
    Px,
    Percent
}

public enum MvLabelAnchor
{
    Bottom,
    Top
}

public enum InternalColorFormat
{
    Uyvy = 0,
    Bgra = 1
}

public enum GpuRenderer
{
    Auto,
    Dx12,
    Vulkan,
    Metal
}

internal static class GpuRendererAbi
{
    public static uint CreateAbi(this GpuRenderer renderer) => renderer switch
    {
        GpuRenderer.Dx12 => 1,
        GpuRenderer.Vulkan => 2,
        GpuRenderer.Metal => 0,
        _ => 0
    };
}

public enum AudioDeviceKind
{
    None = 0,
    Wasapi = 1,
    Asio = 2,
    CoreAudio = 3
}

public enum AudioLinkMode
{
    Follow = 0,
    Independent = 1
}

public sealed class MuAudio
{
    public AudioDeviceKind DeviceKind { get; set; }
    public string DeviceId { get; set; } = "";
    public int MapLeft { get; set; }
    public int MapRight { get; set; } = 1;
    public float Gain { get; set; } = 1;
    public bool Mute { get; set; }

    public MuAudio Clone() => new()
    {
        DeviceKind = DeviceKind,
        DeviceId = DeviceId,
        MapLeft = MapLeft,
        MapRight = MapRight,
        Gain = Gain,
        Mute = Mute
    };
}

public sealed class HeadphoneEntry
{
    public AudioDeviceKind DeviceKind { get; set; }
    public string DeviceId { get; set; } = "";
    public int MapLeft { get; set; }
    public int MapRight { get; set; } = 1;

    public HeadphoneEntry Clone() => new()
    {
        DeviceKind = DeviceKind,
        DeviceId = DeviceId,
        MapLeft = MapLeft,
        MapRight = MapRight
    };
}

public sealed class SessionSettings
{
    public uint MasterFpsNum { get; set; } = 60_000;
    public uint MasterFpsDen { get; set; } = 1_001;

    /// <summary>A copy, so a dialog can tell what the operator changed.</summary>
    public SessionSettings Clone() => (SessionSettings)MemberwiseClone();

    /// <summary>
    /// Applies the values a dialog changed onto a live settings object, leaving every
    /// other value as it is. Copying the whole object put back values the operator never
    /// touched, undoing settings changed elsewhere (the replay deck, the API, a port
    /// conflict at startup) while the dialog was open.
    /// </summary>
    public static void ApplyChanges(SessionSettings live, SessionSettings opened, SessionSettings edited)
    {
        static void Apply<T>(T was, T now, Action<T> set)
        {
            if (!EqualityComparer<T>.Default.Equals(was, now))
                set(now);
        }
        Apply(opened.MasterFpsNum, edited.MasterFpsNum, value => live.MasterFpsNum = value);
        Apply(opened.MasterFpsDen, edited.MasterFpsDen, value => live.MasterFpsDen = value);
        Apply(opened.DefaultWidth, edited.DefaultWidth, value => live.DefaultWidth = value);
        Apply(opened.DefaultHeight, edited.DefaultHeight, value => live.DefaultHeight = value);
        Apply(opened.DefaultMultiviewUnitId, edited.DefaultMultiviewUnitId, value => live.DefaultMultiviewUnitId = value);
        Apply(opened.FrameBufferFrames, edited.FrameBufferFrames, value => live.FrameBufferFrames = value);
        Apply(opened.DefaultPresentInterval, edited.DefaultPresentInterval, value => live.DefaultPresentInterval = value);
        Apply(opened.FlipSwapchainLimit, edited.FlipSwapchainLimit, value => live.FlipSwapchainLimit = value);
        Apply(opened.InternalColorFormat, edited.InternalColorFormat, value => live.InternalColorFormat = value);
        Apply(opened.RebarOptimization, edited.RebarOptimization, value => live.RebarOptimization = value);
        Apply(opened.NdiGpuUpload, edited.NdiGpuUpload, value => live.NdiGpuUpload = value);
        if (!EqualityComparer<RgbColor>.Default.Equals(opened.PreviewColor!, edited.PreviewColor!))
            live.PreviewColor = RgbColor.FromOrDefault(edited.PreviewColor, RgbColor.PreviewDefault);
        if (!EqualityComparer<RgbColor>.Default.Equals(opened.ProgramColor!, edited.ProgramColor!))
            live.ProgramColor = RgbColor.FromOrDefault(edited.ProgramColor, RgbColor.ProgramDefault);
        if (!EqualityComparer<RgbColor>.Default.Equals(opened.InactiveColor!, edited.InactiveColor!))
            live.InactiveColor = RgbColor.FromOrDefault(edited.InactiveColor, RgbColor.InactiveDefault);
        Apply(opened.MultiviewLabelSize, edited.MultiviewLabelSize, value => live.MultiviewLabelSize = value);
        Apply(opened.MultiviewLabelUnit, edited.MultiviewLabelUnit, value => live.MultiviewLabelUnit = value);
        Apply(opened.MultiviewLabelAnchor, edited.MultiviewLabelAnchor, value => live.MultiviewLabelAnchor = value);
        Apply(opened.VmixApiEnabled, edited.VmixApiEnabled, value => live.VmixApiEnabled = value);
        if (opened.VmixApiPort != edited.VmixApiPort)
            live.VmixApiPort = edited.VmixApiPort == 0 ? 8088 : edited.VmixApiPort;
        Apply(opened.VmixApiUser, edited.VmixApiUser, value => live.VmixApiUser = value ?? "");
        Apply(opened.VmixApiPassword, edited.VmixApiPassword, value => live.VmixApiPassword = value ?? "");
        Apply(opened.VmixTcpEnabled, edited.VmixTcpEnabled, value => live.VmixTcpEnabled = value);
        Apply(opened.NativeApiEnabled, edited.NativeApiEnabled, value => live.NativeApiEnabled = value);
        if (opened.NativeApiPort != edited.NativeApiPort)
            live.NativeApiPort = edited.NativeApiPort == 0 ? 9400 : edited.NativeApiPort;
    }

    public uint FramesFor(uint value, uint unit) =>
        unit == MixerNative.DurationMs
            ? (uint)Math.Max(1, Math.Round(value * (double)MasterFpsNum / Math.Max(1, MasterFpsDen) / 1000.0))
            : Math.Max(1, value);

    public uint WallMs(uint frames) =>
        (uint)Math.Max(1, Math.Round(frames * 1000.0 * MasterFpsDen / Math.Max(1, MasterFpsNum)));
    public uint DefaultWidth { get; set; } = 1920;
    public uint DefaultHeight { get; set; } = 1080;
    public string Theme { get; set; } = "Charcoal";
    public ulong DefaultMultiviewUnitId { get; set; } = 1;
    public uint FrameBufferFrames { get; set; } = 3;
    /// <summary>
    /// Presentation interval for preview surfaces. Every second frame by default: a
    /// preview at half the master rate is still smooth to the eye, and it costs half the
    /// GPU time of presenting every frame.
    /// </summary>
    public uint DefaultPresentInterval { get; set; } = 2;
    /// <summary>
    /// Presentation interval for the replay deck's monitors. Zero follows
    /// <see cref="DefaultPresentInterval"/>.
    /// </summary>
    public uint ReplayPresentInterval { get; set; }
    public uint FlipSwapchainLimit { get; set; }
    public InternalColorFormat InternalColorFormat { get; set; } = InternalColorFormat.Uyvy;
    public bool? RebarOptimization { get; set; } = true;
    public bool? RebarDirectSample { get; set; } = false;
    public bool? NdiGpuUpload { get; set; } = true;
    public RgbColor PreviewColor { get; set; } = RgbColor.PreviewDefault;
    public RgbColor ProgramColor { get; set; } = RgbColor.ProgramDefault;
    public RgbColor InactiveColor { get; set; } = RgbColor.InactiveDefault;
    public float MultiviewLabelSize { get; set; } = 18;
    public MvLabelUnit MultiviewLabelUnit { get; set; } = MvLabelUnit.Px;
    public MvLabelAnchor MultiviewLabelAnchor { get; set; } = MvLabelAnchor.Bottom;
    public bool? VmixApiEnabled { get; set; }
    public uint VmixApiPort { get; set; } = 8088;
    public string VmixApiUser { get; set; } = "";
    public string VmixApiPassword { get; set; } = "";
    public bool? VmixTcpEnabled { get; set; }
    public bool? NativeApiEnabled { get; set; }
    public uint NativeApiPort { get; set; } = 9400;
    public bool VmixApiEnabledValue => VmixApiEnabled != false;
    public bool VmixTcpEnabledValue => VmixTcpEnabled != false;
    public bool NativeApiEnabledValue => NativeApiEnabled != false;

    public bool RebarOptimizationEnabled => RebarOptimization != false;
    public bool NdiGpuUploadEnabled => NdiGpuUpload != false;
    [System.Text.Json.Serialization.JsonIgnore]
    public string? LastSessionPath { get; set; }

    public void ResetBusColors()
    {
        PreviewColor = RgbColor.PreviewDefault;
        ProgramColor = RgbColor.ProgramDefault;
        InactiveColor = RgbColor.InactiveDefault;
        MultiviewLabelSize = 18;
        MultiviewLabelUnit = MvLabelUnit.Px;
        MultiviewLabelAnchor = MvLabelAnchor.Bottom;
    }

    public uint ResolvedPresentInterval() =>
        MultiviewLayout.ClampPresentInterval(DefaultPresentInterval == 0 ? 2 : DefaultPresentInterval);

    /// <summary>
    /// How often the replay deck's monitors are presented. Zero follows
    /// <see cref="ResolvedPresentInterval"/>. Any other value is that many master frames.
    /// </summary>
    public uint ResolvedReplayPresentInterval() =>
        ReplayPresentInterval == 0
            ? ResolvedPresentInterval()
            : MultiviewLayout.ClampPresentInterval(ReplayPresentInterval);

    /// Copies every stored setting, then applies the load-time clamps. A new
    /// field on this class survives a save and an open without another assignment.
    public void AdoptFrom(SessionSettings source)
    {
        foreach (var property in typeof(SessionSettings).GetProperties())
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0)
                continue;
            property.SetValue(this, property.GetValue(source));
        }
        ClampLoaded();
    }

    /// The values a saved session is allowed to hold. Zero on a present interval
    /// that follows the project stays zero.
    public void ClampLoaded()
    {
        FrameBufferFrames = FrameBufferFrames == 0 ? 3 : Math.Clamp(FrameBufferFrames, 1u, 8u);
        DefaultPresentInterval = DefaultPresentInterval == 0
            ? 2
            : Math.Clamp(DefaultPresentInterval, 1u, 8u);
        ReplayPresentInterval = ReplayPresentInterval == 0
            ? 0
            : MultiviewLayout.ClampPresentInterval(ReplayPresentInterval);
        if (FlipSwapchainLimit is not (0 or 4 or 6 or 8 or 10 or 12 or 16))
            FlipSwapchainLimit = 0;
        RebarOptimization = RebarOptimization != false;
        NdiGpuUpload = NdiGpuUpload != false;
        PreviewColor = RgbColor.FromOrDefault(PreviewColor, RgbColor.PreviewDefault);
        ProgramColor = RgbColor.FromOrDefault(ProgramColor, RgbColor.ProgramDefault);
        InactiveColor = RgbColor.FromOrDefault(InactiveColor, RgbColor.InactiveDefault);
        if (MultiviewLabelSize <= 0)
            MultiviewLabelSize = 18;
        else
            MultiviewLabelSize = Math.Clamp(MultiviewLabelSize, 1f, 200f);
        if (VmixApiEnabled is null)
            VmixApiEnabled = true;
        if (VmixTcpEnabled is null)
            VmixTcpEnabled = true;
        if (NativeApiEnabled is null)
            NativeApiEnabled = true;
        if (VmixApiPort == 0)
            VmixApiPort = 8088;
        VmixApiUser ??= "";
        VmixApiPassword ??= "";
        if (NativeApiPort == 0)
            NativeApiPort = 9400;
    }
}

public sealed class RgbColor
{
    public byte R { get; set; }
    public byte G { get; set; }
    public byte B { get; set; }

    public static RgbColor PreviewDefault => new() { R = 0, G = 255, B = 0 };
    public static RgbColor ProgramDefault => new() { R = 255, G = 0, B = 0 };
    public static RgbColor InactiveDefault => new() { R = 64, G = 64, B = 64 };

    public RgbColor Clone() => new() { R = R, G = G, B = B };

    public static RgbColor FromOrDefault(RgbColor? color, RgbColor fallback) =>
        color is null ? fallback.Clone() : color.Clone();
}

public sealed class Session
{
    public SessionSettings Settings { get; } = new();
    public List<InputEntry> Inputs { get; } = [];
    public List<SceneEntry> Scenes { get; } = [];
    public List<MixingUnitEntry> Units { get; } = [];
    public List<TransitionPreset> Transitions { get; } = [];
    public List<OverlaySlot> Overlays { get; } = [];
    public List<OutputEntry> Outputs { get; } = [];
    public List<StreamEncoderEntry> StreamEncoders { get; } = [];
    public List<MultiviewLayout> Multiviews { get; } = [];
    public List<SceneLayoutPreset> ScenePresets { get; } = [];
    public List<string> InputTags { get; } = [];
    public List<string> SceneTags { get; } = [];
    /// Tag suggestions for replay clips, the same way inputs and scenes have one.
    public List<string> ReplayTags { get; } = [];
    public ulong NextInputId { get; set; } = 10;
    public ulong NextSceneId { get; set; } = 1;
    public ulong NextUnitId { get; set; } = 1;
    public ulong NextMonitorId { get; set; } = 1000;
    public ulong NextOutputId { get; set; } = 100;
    public ulong NextStreamEncoderId { get; set; } = 1;
    public ulong NextMultiviewId { get; set; } = 1;
    public ulong NextOverlayId { get; set; } = 1;
    public ulong SelectedUnitId { get; set; } = 1;
    public HeadphoneEntry Headphone { get; set; } = new();
    public bool HeadphoneCopyMonitor { get; set; }
    public uint HeadphoneListenKind { get; set; }
    public ulong HeadphoneListenId { get; set; }
    public string ReplayJson { get; set; } = "";

    public void EnsureDefaultTransitions()
    {
        if (Transitions.Count > 0)
            return;
        Transitions.Add(new TransitionPreset { Kind = MixerNative.TransitionCut, DurationValue = 1, Swap = true });
        Transitions.Add(new TransitionPreset { Kind = MixerNative.TransitionFade, DurationValue = 30, Swap = true, KeepPreview = true });
    }

    public static Session Default()
    {
        var session = new Session();
        session.Inputs.Add(new InputEntry { Id = MixerNative.Color, Name = "Color Red", Kind = InputKind.Color, ColorR = 1, AudioUnits = [1] });
        session.Inputs.Add(new InputEntry { Id = MixerNative.Bars, Name = "SMPTE HD Bars", Kind = InputKind.Bars, ToneHz = 1000, Scroll = true, AudioUnits = [1] });
        session.Inputs.Add(new InputEntry { Id = MixerNative.Black, Name = "Black", Kind = InputKind.Black, ColorR = 0, ColorG = 0, ColorB = 0, AudioUnits = [1] });
        session.Inputs.Add(new InputEntry { Id = MixerNative.Blue, Name = "Blue", Kind = InputKind.Color, ColorR = 0, ColorG = 0, ColorB = 1, AudioUnits = [1] });
        var unit = new MixingUnitEntry { Id = 1, Name = "Mixing Unit 1", AudioLink = AudioLinkMode.Follow };
        session.Transitions.Add(new TransitionPreset { Kind = MixerNative.TransitionCut, DurationValue = 1, Swap = true });
        session.Transitions.Add(new TransitionPreset { Kind = MixerNative.TransitionFade, DurationValue = 30, Swap = true });
        session.Units.Add(unit);
        session.NextUnitId = 2;
        session.AddScene("Scene 1", MixerNative.Bars);
        SeedPreviewAnimation(session.Scenes[0]);
        session.AddScene("Scene 2", MixerNative.Color);
        unit.PreviewSceneId = session.Scenes[0].Id;
        unit.ProgramSceneId = session.Scenes[1].Id;
        session.Outputs.Add(new OutputEntry
        {
            Id = session.NextOutputId++,
            Name = "eiviz-pgm",
            Transport = OutputTransport.Omt,
            SourceKind = OutputSourceKind.MuProgram,
            UnitId = 1,
            UseGpu = false,
            AudioUnitId = 1,
            Width = session.Settings.DefaultWidth,
            Height = session.Settings.DefaultHeight,
            FpsNum = session.Settings.MasterFpsNum,
            FpsDen = session.Settings.MasterFpsDen
        });
        return session;
    }

    public SceneEntry AddScene(string name, ulong? fullInput = null)
    {
        var scene = new SceneEntry
        {
            Id = NextSceneId++,
            Name = name,
            MonitorId = NextMonitorId++
        };
        if (fullInput is ulong input)
        {
            scene.Layers.Add(new SceneLayer
            {
                InputId = input,
                Width = 1,
                Height = 1,
                Opacity = 1,
                Z = 0
            });
        }
        Scenes.Add(scene);
        return scene;
    }

    /// Blue plate on the bars scene. Play walks it to the lower third, then back to the corner.
    private static void SeedPreviewAnimation(SceneEntry scene)
    {
        if (scene.Layers.Count == 0)
            return;
        scene.Layers[0].LayerId = 1;
        scene.Layers[0].Z = 0;
        scene.Layers.Add(new SceneLayer
        {
            InputId = MixerNative.Blue,
            X = 0.72f,
            Y = 0.06f,
            Width = 0.22f,
            Height = 0.16f,
            Opacity = 1,
            Z = 1,
            LayerId = 2
        });
        scene.States.Add(new SceneState
        {
            Id = 1,
            Name = "Lower third",
            Enter = new Motion { DurationFrames = 45, Easing = MixerNative.EasingOut },
            Layers = [PlateKey(0.06f, 0.72f, 0.55f, 0.2f)]
        });
        scene.States.Add(new SceneState
        {
            Id = 2,
            Name = "Bug",
            Enter = new Motion { DurationFrames = 30, Easing = MixerNative.EasingInOut },
            Layers = [PlateKey(0.72f, 0.06f, 0.22f, 0.16f)]
        });
        scene.Sequences.Add(new SceneSequence
        {
            Id = 1,
            Name = "Lower third",
            Steps =
            [
                new SequenceStep { StateId = 1, HoldFrames = 20 },
                new SequenceStep { StateId = 2, HoldFrames = 20 }
            ]
        });
    }

    private static LayerKey PlateKey(float x, float y, float width, float height) => new()
    {
        LayerId = 2,
        Geom = new SceneLayerGeom { X = x, Y = y, Width = width, Height = height, Opacity = 1, Z = 1 }
    };

    public MultiviewLayout AddMultiview(string? name = null, ulong? unitId = null)
    {
        var unit = unitId is > 0 ? unitId.Value : Settings.DefaultMultiviewUnitId;
        var layout = new MultiviewLayout
        {
            Id = NextMultiviewId++,
            Name = name ?? $"Multiview {NextMultiviewId - 1}",
            MonitorId = NextMonitorId++,
            PreviewUnitId = unit,
            ProgramUnitId = unit,
            LabelAnchor = Settings.MultiviewLabelAnchor,
            LabelSize = Settings.MultiviewLabelSize,
            LabelUnit = Settings.MultiviewLabelUnit,
            AlwaysOnTop = true
        };
        layout.EnsureTiles();
        layout.SeedDefaultBuses(unit);
        Multiviews.Add(layout);
        return layout;
    }

    public void MergeTagCatalogs()
    {
        var inputCatalog = TagCatalog.NormalizeList(InputTags);
        InputTags.Clear();
        InputTags.AddRange(inputCatalog);
        var sceneCatalog = TagCatalog.NormalizeList(SceneTags);
        SceneTags.Clear();
        SceneTags.AddRange(sceneCatalog);
        foreach (var input in Inputs)
        {
            TagCatalog.Replace(input.Tags, input.Tags);
            TagCatalog.MergeInto(InputTags, input.Tags);
        }
        foreach (var scene in Scenes)
        {
            TagCatalog.Replace(scene.Tags, scene.Tags);
            TagCatalog.MergeInto(SceneTags, scene.Tags);
        }
        var replayCatalog = TagCatalog.NormalizeList(ReplayTags);
        ReplayTags.Clear();
        ReplayTags.AddRange(replayCatalog);
        NormalizeReplayTags();
    }

    /// Normalizes every clip's tags in the replay document and folds them into the
    /// catalog, the same way input and scene tags are kept tidy.
    private void NormalizeReplayTags()
    {
        var root = ReplayModel.Parse(this);
        if (root?["playlists"] is not JsonArray playlists)
            return;
        var changed = false;
        foreach (var list in playlists)
        {
            if (list is not JsonObject playlist || playlist["clips"] is not JsonArray clips)
                continue;
            foreach (var item in clips)
            {
                if (item is not JsonObject clip)
                    continue;
                var normalized = TagCatalog.NormalizeList(
                    (clip["tags"] as JsonArray ?? []).Select(tag => tag?.GetValue<string>() ?? ""));
                var array = new JsonArray();
                foreach (var tag in normalized)
                    array.Add(tag);
                clip["tags"] = array;
                TagCatalog.MergeInto(ReplayTags, normalized);
                changed = true;
            }
        }
        if (changed)
            ReplayJson = ReplayModel.Serialize(root);
    }

}

