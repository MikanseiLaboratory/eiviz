using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Eiviz.Host.I18n;

namespace Eiviz.Host.Interop;

internal static partial class MixerNative
{
    private const string LibraryName = "eiviz_mixer";

    /// <summary>
    /// The mixer fills these structs whole, so a host struct that is smaller than the native
    /// one has its stack written past the end. That fails later in unrelated code (it is how
    /// the resource monitor started crashing), so the sizes are checked once, up front.
    /// Keep these in step with `crates/eiviz-mixer/src/abi.rs`.
    /// </summary>
    static MixerNative()
    {
        ExpectSize<MixerStats>(64);
        ExpectSize<MixerRuntimeStats>(80);
        ExpectSize<InputRuntimeStats>(24);
        ExpectSize<OutputRuntimeStats>(32);
        ExpectSize<SourceUsage>(40);
        ExpectSize<MixerRebarInfo>(160);
    }

    private static unsafe void ExpectSize<T>(int bytes) where T : unmanaged
    {
        var actual = sizeof(T);
        if (actual != bytes)
        {
            throw new TypeLoadException(
                $"{typeof(T).Name} is {actual} bytes; the mixer writes {bytes} bytes");
        }
    }

    internal const ulong Color = 1;
    internal const ulong Bars = 2;
    internal const ulong Black = 3;
    internal const ulong Blue = 4;
    internal const ulong IncomingPreview = 0;
    internal const ulong IncomingProgram = unchecked((ulong)-1);
    internal const ulong SceneBase = 0x0001_0000;
    internal const ulong MultiviewBase = 0x0002_0000;
    internal const ulong LabelBase = 0x0003_0000;
    internal const ulong AudioBusPeakBase = 0x0004_0000UL;
    internal const ulong AudioHeadphonePeak = 0x0004_FFFFUL;
    internal const uint ListenOff = 0;
    internal const uint ListenUnit = 1;
    internal const uint ListenInput = 2;
    internal const ulong HeadphoneBus = ulong.MaxValue;
    internal const uint OutputProgram = 0;
    internal const uint OutputPreview = 1;
    internal const uint OutputSource = 3;
    internal const uint TransitionCut = 0;
    internal const uint TransitionFade = 1;
    internal const uint TransitionDip = 2;
    internal const uint TransitionWipe = 3;
    internal const uint TransitionSlide = 4;
    internal const uint TransitionPush = 5;
    internal const uint TransitionIris = 6;
    internal const uint TransitionBlinds = 7;
    internal const uint TransitionZoom = 8;
    internal const uint TransitionAdditive = 9;
    internal const uint TransitionCube = 10;
    internal const uint TransitionCrossZoom = 11;
    internal const uint TransitionFlyRotate = 12;
    internal const uint TransitionBarnDoor = 13;
    internal const uint TransitionClock = 14;
    internal const uint TransitionLorez = 15;
    internal const uint TransitionMetamix = 16;
    internal const uint TransitionTile = 17;
    internal const uint TransitionFlip = 18;
    internal const uint TransitionGlitch = 19;
    internal const uint TransitionSwirl = 20;
    internal const uint TransitionLumaMorph = 21;
    internal const uint TransitionParts = 22;
    internal const uint TransitionStatic = 23;
    internal const uint TransitionShiftRgb = 24;
    internal const uint TransitionDisplace = 25;
    internal const uint TransitionRipple = 26;
    internal const uint TransitionGridDissolve = 27;
    internal const uint TransitionCubeZoom = 28;
    internal const uint TransitionPageCurl = 29;
    internal const uint TransitionKaleidoscope = 30;
    internal const uint TransitionPolar = 31;
    internal const uint TransitionFilmBurn = 32;
    internal const uint TransitionZoomBlur = 33;
    internal const uint TransitionMultitask = 34;
    internal const uint TransitionHeart = 35;
    internal const uint TransitionDiamond = 36;
    internal const uint TransitionStar = 37;
    internal const uint TransitionRollerDoor = 38;
    internal const uint TransitionPixelSort = 39;
    internal const uint TransitionDatamosh = 40;
    internal const uint TransitionVisualDissolve = 41;
    internal const uint TransitionOpticalFlow = 42;
    internal const uint TransitionBloom = 43;
    internal const uint TransitionCustom = 50;
    internal const uint TransitionStinger = 100;
    internal const uint DurationFrames = 0;
    internal const uint DurationMs = 1;
    internal const uint EasingLinear = 0;
    internal const uint EasingIn = 1;
    internal const uint EasingOut = 2;
    internal const uint EasingInOut = 3;
    internal const uint EasingSmoothstep = 4;
    internal const uint EasingBezier = 5;
    internal const uint EasingHold = 6;
    internal const uint SceneSeqPlay = 1;
    internal const uint SceneSeqReverse = 2;
    internal const uint SceneSeqStop = 3;

    internal static string TransitionLabel(uint kind) => TransitionCatalog.Label(kind);
    /// <summary>No recorded material is open: nothing has been recorded yet this run.</summary>
    internal const int ErrIo = 5;
    internal const int ErrBufferTooSmall = 6;
    internal const int ErrNotSupportedPlan = 7;
    internal const uint FormatUyvy = 0;
    internal const uint FormatBgra = 1;
    internal const uint FormatRgba = 3;
    /// <summary>How urgent the recording's health issues are, as the mixer reports them.</summary>
    internal const uint SeverityOk = 0;
    internal const uint SeverityWarning = 1;
    internal const uint SeverityCritical = 2;
    internal const uint OutOmt = 0;
    internal const uint OutNdi = 1;
    internal const uint OutDeckLink = 2;
    internal const uint OutRtmp = 3;
    internal const uint SrcKindScene = 0;
    internal const uint SrcKindMuPreview = 1;
    internal const uint SrcKindMuProgram = 2;
    internal const uint SrcKindMuMultiview = 3;
    internal const uint SrcKindInput = 4;
    internal const uint GenSolid = 0;
    internal const uint GenBars = 1;
    internal const uint SaveAlwaysLow = 0;
    internal const uint SaveNotOnProgram = 1;
    internal const uint SaveNotOnPreviewOrProgram = 2;
    internal const uint SaveAlwaysFull = 3;
    internal const uint SaveFlagMultiview = 1;
    internal const ulong MuSourceFlag = 0x8000_0000_0000_0000UL;
    internal const ulong MuBusPreview = 0x1000_0000_0000_0000UL;
    internal const ulong MuIdMask = 0x0FFF_FFFF_FFFF_FFFFUL;
    internal static uint VideoFormat = FormatUyvy;

    internal static float MixerGain(float gain) => gain < 0f ? 1f : gain;

    internal static ulong SceneGpuId(ulong sceneId) => SceneBase | sceneId;
    internal static ulong MultiviewGpuId(ulong layoutId) => MultiviewBase | layoutId;
    internal static ulong MuProgram(ulong unitId) => MuSourceFlag | (unitId & MuIdMask);
    internal static ulong MuPreview(ulong unitId) => MuSourceFlag | MuBusPreview | (unitId & MuIdMask);

    [LibraryImport(LibraryName, EntryPoint = "mixer_ping")]
    internal static partial uint Ping();

    [LibraryImport(LibraryName, EntryPoint = "mixer_pro_prepare", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ProPrepare(string? path);

    [LibraryImport(LibraryName, EntryPoint = "mixer_pro_copy_error")]
    internal static unsafe partial int ProCopyError(byte* buffer, nuint cap);

    internal static string QueryProError()
    {
        var buffer = new byte[1024];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                if (ProCopyError(ptr, (nuint)buffer.Length) != 0)
                    return "Pro module failed to load.";
            }
        }
        var end = Array.IndexOf(buffer, (byte)0);
        var text = System.Text.Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
        return string.IsNullOrWhiteSpace(text) ? "Pro module failed to load." : text;
    }

    [LibraryImport(LibraryName, EntryPoint = "mixer_create")]
    internal static partial int Create(ulong adapterLuid, uint fpsNumerator, uint fpsDenominator);

    [LibraryImport(LibraryName, EntryPoint = "mixer_create_with_backend")]
    internal static partial int CreateWithBackend(uint backend, ulong adapterLuid, uint fpsNumerator, uint fpsDenominator);

    [LibraryImport(LibraryName, EntryPoint = "mixer_backend")]
    internal static partial uint Backend();

    [LibraryImport(LibraryName, EntryPoint = "mixer_destroy")]
    internal static partial void Destroy();

    [LibraryImport(LibraryName, EntryPoint = "mixer_create_unit")]
    internal static partial int CreateUnit(ulong unitId, uint width, uint height);

    [LibraryImport(LibraryName, EntryPoint = "mixer_destroy_unit")]
    internal static partial int DestroyUnit(ulong unitId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_configure")]
    internal static partial int ConfigureUnit(ulong unitId, uint width, uint height, uint fpsNum, uint fpsDen);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_attach_output")]
    internal static partial int AttachOutput(ulong unitId, nint hwnd, uint width, uint height, uint kind);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_resize_output")]
    internal static partial int ResizeOutput(ulong unitId, uint kind, nint hwnd, uint width, uint height);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_detach_output")]
    internal static partial int DetachOutput(ulong unitId, uint kind, nint hwnd);

    [LibraryImport(LibraryName, EntryPoint = "mixer_attach_monitor")]
    internal static partial int AttachMonitor(ulong monitorId, ulong sourceId, nint hwnd, uint width, uint height);

    /// <summary>Win32 child HWND. The surface is a DXGI swapchain for that window.</summary>
    internal const uint NativeWin32Hwnd = 1;

    /// <summary>
    /// WinUI 3 SwapChainPanel (its <c>IInspectable*</c>). DX12 only, and attach must run on
    /// the UI thread because the first configure creates the composition swapchain.
    /// </summary>
    internal const uint NativeDx12SwapChainPanel = 3;

    // The OS-neutral entry points: the surface kind is a parameter, so the host has one
    // attach/resize/detach path for both backends instead of one pair per backend.
    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_attach_native")]
    internal static partial int AttachNative(ulong unitId, uint kind, uint nativeKind, nint handle, uint width, uint height);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_resize_native")]
    internal static partial int ResizeNative(ulong unitId, uint kind, uint nativeKind, nint handle, uint width, uint height);

    /// <summary>
    /// Detach is teardown, not work, so it returns 0 when the surface is gone: a surface
    /// the mixer never attached and a mixer that has already been destroyed both succeed.
    /// Teardown runs from window-close and view-unload handlers, where there is nowhere
    /// for an error to go; a surface kind this OS cannot use is still an argument error.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_detach_native")]
    internal static partial int DetachNative(ulong unitId, uint kind, uint nativeKind, nint handle);

    [LibraryImport(LibraryName, EntryPoint = "mixer_attach_monitor_native")]
    internal static partial int AttachMonitorNative(ulong monitorId, ulong sourceId, uint nativeKind, nint handle, uint width, uint height);

    [LibraryImport(LibraryName, EntryPoint = "mixer_resize_monitor")]
    internal static partial int ResizeMonitor(ulong monitorId, uint width, uint height);

    /// <summary>Same contract as <see cref="DetachNative"/>.</summary>
    [LibraryImport(LibraryName, EntryPoint = "mixer_detach_monitor")]
    internal static partial int DetachMonitor(ulong monitorId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_monitor_set_source")]
    internal static partial int SetMonitorSource(ulong monitorId, ulong sourceId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_set_state")]
    internal static unsafe partial int SetUnitState(ulong unitId, UnitState* state);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_set_overlays")]
    internal static unsafe partial int SetUnitOverlays(ulong unitId, OverlayDesc* overlays, uint count);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_get_state")]
    internal static unsafe partial int GetUnitState(ulong unitId, UnitState* state);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_cut")]
    internal static partial int Cut(ulong unitId, uint swap, ulong incomingSource);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_auto")]
    internal static unsafe partial int Auto(
        ulong unitId,
        uint kind,
        uint durationFrames,
        uint swap,
        uint keepPreview,
        EivizCurve* curve,
        uint direction,
        float dipR,
        float dipG,
        float dipB,
        float dipA,
        ulong incomingSource,
        float softness,
        float param);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_overlay_auto")]
    internal static unsafe partial int OverlayAuto(ulong unitId, uint targetEnabled, uint durationFrames, OverlayDesc* desc, EivizCurve* curve);

    [LibraryImport(LibraryName, EntryPoint = "mixer_scene_camera_define")]
    internal static partial int SceneCameraDefine(ulong sceneId, EivizSceneCamera camera);

    [LibraryImport(LibraryName, EntryPoint = "mixer_scene_show_pose")]
    internal static unsafe partial int SceneShowPose(
        ulong sceneId,
        uint count,
        OverlayDesc* layers,
        EivizSceneCamera camera,
        uint hasCamera,
        ulong stateId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_scene_states_define")]
    internal static unsafe partial int SceneStatesDefine(ulong sceneId, EivizSceneStateDesc* states, uint count);

    [LibraryImport(LibraryName, EntryPoint = "mixer_scene_sequences_define")]
    internal static unsafe partial int SceneSequencesDefine(ulong sceneId, EivizSceneSequenceDesc* sequences, uint count);

    [LibraryImport(LibraryName, EntryPoint = "mixer_scene_go_to")]
    internal static partial int SceneGoTo(ulong sceneId, ulong stateId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_scene_sequence")]
    internal static partial int SceneSequence(ulong sceneId, ulong sequenceId, uint op);

    [LibraryImport(LibraryName, EntryPoint = "mixer_scene_anim_state")]
    internal static unsafe partial int SceneAnimState(
        ulong sceneId,
        EivizReachedLayer* reached,
        uint reachedCap,
        uint* reachedCount,
        EivizActiveMove* moves,
        uint movesCap,
        uint* movesCount,
        EivizActiveSequence* sequences,
        uint sequencesCap,
        uint* sequencesCount,
        ulong* cameraState);

    [LibraryImport(LibraryName, EntryPoint = "mixer_unit_set_custom_wgsl", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SetCustomWgsl(ulong unitId, string? wgsl);

    [LibraryImport(LibraryName, EntryPoint = "mixer_validate_custom_wgsl", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ValidateCustomWgsl(string? wgsl);

    [LibraryImport(LibraryName, EntryPoint = "mixer_register_source")]
    internal static partial int RegisterSource(ulong id, uint width, uint height, uint format);

    [LibraryImport(LibraryName, EntryPoint = "mixer_source_status")]
    internal static unsafe partial int SourceStatus(ulong id, MixerSourceStatus* status);

    [LibraryImport(LibraryName, EntryPoint = "mixer_source_copy_error")]
    internal static unsafe partial int SourceCopyError(ulong id, byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_destroy_source")]
    internal static partial int DestroySource(ulong id);

    [LibraryImport(LibraryName, EntryPoint = "mixer_flush_audio")]
    internal static partial int FlushAudio(ulong id);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_unit_bus_set", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int AudioUnitBusSet(ulong unitId, uint deviceKind, string deviceId, int mapLeft, int mapRight);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_headphone_set", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int AudioHeadphoneSet(uint deviceKind, string deviceId, int mapLeft, int mapRight);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_set_input")]
    internal static unsafe partial int AudioSetInput(ulong id, ulong* units, uint count, float gain, uint mute);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_set_bus_gain")]
    internal static partial int AudioSetBusGain(ulong id, float gain, uint mute);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_set_unit_link")]
    internal static partial int AudioSetUnitLink(ulong unitId, uint mode);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_set_headphone_cue")]
    internal static partial int AudioSetHeadphoneCue(ulong unitId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_set_headphone_listen")]
    internal static partial int AudioSetHeadphoneListen(uint kind, ulong id);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_set_headphone_copy_monitor")]
    internal static partial int AudioSetHeadphoneCopyMonitor(uint enabled);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_enum_devices")]
    internal static unsafe partial int AudioEnumDevices(uint kind, MixerAudioDeviceInfo* devices, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_device_channels", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int AudioDeviceChannels(uint kind, string deviceId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_device_io_channels", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int AudioDeviceIoChannels(uint kind, string deviceId, out int inputs, out int outputs);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_process_list")]
    internal static unsafe partial int AudioProcessList(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_capture_start", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int AudioCaptureStart(
        ulong id,
        uint kind,
        string deviceId,
        uint mode,
        int mapLeft,
        int mapRight,
        string processExe,
        string processAumid);

    [LibraryImport(LibraryName, EntryPoint = "mixer_audio_capture_stop")]
    internal static partial int AudioCaptureStop(ulong id);

    [LibraryImport(LibraryName, EntryPoint = "mixer_bind_multiview")]
    internal static partial int BindMultiview(ulong sceneId, ulong previewUnit, ulong programUnit);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_follow_audio")]
    internal static unsafe partial int CopyFollowAudio(float* samples, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_monitor_audio")]
    internal static unsafe partial int CopyMonitorAudio(ulong id, float* samples, uint capacity, int* sampleRate, int* channels);

    [LibraryImport(LibraryName, EntryPoint = "mixer_push_frame")]
    internal static unsafe partial int PushFrame(ulong id, byte* ptr, uint stride, uint height, long pts);

    [LibraryImport(LibraryName, EntryPoint = "mixer_push_audio")]
    internal static unsafe partial int PushAudio(ulong id, int sampleRate, int channels, uint frames, long pts, float* planar);

    [LibraryImport(LibraryName, EntryPoint = "mixer_load_still", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int LoadStill(ulong id, string path);

    [LibraryImport(LibraryName, EntryPoint = "mixer_video_start", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int VideoStart(ulong id, string path, uint capture, uint format, uint width, uint height, uint fpsNum, uint fpsDen, uint frameBufferFrames);

    [LibraryImport(LibraryName, EntryPoint = "mixer_video_start_ex", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int VideoStartEx(ulong id, string path, uint capture, uint format, uint width, uint height, uint fpsNum, uint fpsDen, uint frameBufferFrames, uint decodePath);

    [LibraryImport(LibraryName, EntryPoint = "mixer_video_enum_captures")]
    internal static unsafe partial int VideoEnumCaptures(MixerVideoCaptureInfo* devices, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_video_enum_capture_modes", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int VideoEnumCaptureModes(string deviceId, MixerVideoCaptureMode* modes, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_video_set_playing")]
    internal static partial int VideoSetPlaying(ulong id, uint playing);

    [LibraryImport(LibraryName, EntryPoint = "mixer_video_set_loop")]
    internal static partial int VideoSetLoop(ulong id, uint looping);

    [LibraryImport(LibraryName, EntryPoint = "mixer_video_seek")]
    internal static partial int VideoSeek(ulong id, long hns);

    [LibraryImport(LibraryName, EntryPoint = "mixer_video_copy_info")]
    internal static unsafe partial int CopyVideoInfo(ulong id, MixerVideoInfo* info);

    [LibraryImport(LibraryName, EntryPoint = "mixer_desktop_enum_targets")]
    internal static unsafe partial int DesktopEnumTargets(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_desktop_start", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int DesktopStart(ulong id, string target, uint cursor, uint fpsNum, uint fpsDen, uint frameBufferFrames);

    [LibraryImport(LibraryName, EntryPoint = "mixer_omt_connect", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ConnectOmt(ulong id, string address, uint useGpu, uint frameBufferFrames, uint quality, uint decodeExact);

    [LibraryImport(LibraryName, EntryPoint = "mixer_omt_set_quality")]
    internal static partial int SetOmtQuality(ulong id, uint quality);

    [LibraryImport(LibraryName, EntryPoint = "mixer_ndi_connect", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ConnectNdi(ulong id, string address, uint frameBufferFrames, uint qualityPolicy);

    [LibraryImport(LibraryName, EntryPoint = "mixer_set_live_save")]
    internal static partial int SetLiveSave(ulong id, uint mode, uint flags);

    [LibraryImport(LibraryName, EntryPoint = "mixer_define_scene")]
    internal static unsafe partial int DefineScene(ulong sceneId, uint width, uint height, uint count, OverlayDesc* layers);

    [LibraryImport(LibraryName, EntryPoint = "mixer_destroy_scene")]
    internal static partial int DestroyScene(ulong sceneId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_define_generator")]
    internal static partial int DefineGenerator(ulong id, uint kind, float r, float g, float b, float a, uint scroll);

    [LibraryImport(LibraryName, EntryPoint = "mixer_define_mix_input")]
    internal static partial int DefineMixInput(ulong id, ulong targetId, uint sourceKind, uint delay);

    [LibraryImport(LibraryName, EntryPoint = "mixer_generator_set_tone")]
    internal static partial int GeneratorSetTone(ulong id, float hz, float levelDbfs);

    [LibraryImport(LibraryName, EntryPoint = "mixer_output_add", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int OutputAdd(ulong outputId, uint transport, string name, uint sourceKind, ulong sourceId, ulong unitId, uint useGpu, ulong audioBusId, uint skipIdleEncode, uint width, uint height, uint fpsNum, uint fpsDen);

    [LibraryImport(LibraryName, EntryPoint = "mixer_output_add_ex", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int OutputAddEx(ulong outputId, uint transport, string name, uint sourceKind, ulong sourceId, ulong unitId, uint useGpu, ulong audioBusId, uint skipIdleEncode, uint width, uint height, uint fpsNum, uint fpsDen, string configJson);

    [LibraryImport(LibraryName, EntryPoint = "mixer_capabilities")]
    internal static unsafe partial int Capabilities(MixerCapabilities* caps);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_copy_stats")]
    internal static unsafe partial int ReplayCopyStats(MixerReplayStats* stats, nint angles, uint cap);

    [LibraryImport(LibraryName, EntryPoint = "mixer_bench_capacity")]
    internal static unsafe partial int BenchCapacity(byte* path, nuint pathLen, uint width, uint height, byte* outBuffer, nuint cap, nuint* written);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_record")]
    internal static partial int ReplayRecord(uint on);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_mark_in")]
    internal static unsafe partial int ReplayMarkIn(ulong* frame);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_mark_out")]
    internal static unsafe partial int ReplayMarkOut(ulong* inFrame, ulong* outFrame, byte* uuid, nuint cap);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_configure", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ReplayConfigure(string json);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_channel_jump_to_now")]
    internal static partial int ReplayJumpToNow(uint channel);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_copy_recording_uuid")]
    internal static unsafe partial int ReplayCopyRecordingUuid(byte* buffer, nuint capacity);

    /// <summary>Wall clock of the recording's frame 0 (ms since the epoch); 0 when unknown.</summary>
    internal static unsafe ulong ReplayStartedUnixMs()
    {
        var stats = default(MixerReplayStats);
        return ReplayCopyStats(&stats, 0, 0) == 0 ? stats.StartedUnixMs : 0UL;
    }

    internal static string ReplayRecordingUuid()
    {
        var buffer = new byte[128];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = ReplayCopyRecordingUuid(ptr, (nuint)buffer.Length);
                return n <= 0 ? "" : Encoding.UTF8.GetString(buffer, 0, n);
            }
        }
    }

    /// <summary>Turns looping on or off for a channel's playlist.</summary>
    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_loop")]
    internal static partial int ReplayLoop(uint channel, uint on);

    /// <summary>
    /// Asks the mixer how much space a drive has and how long the current settings
    /// would record there. Replay Setup shows it per drive, because an operator
    /// choosing a drive needs to know what fits.
    /// </summary>
    [DllImport(LibraryName, EntryPoint = "mixer_replay_channel_step")]
    internal static extern int ReplayChannelStep(uint channel, int delta);

    [DllImport(LibraryName, EntryPoint = "mixer_replay_copy_channels")]
    internal static extern int ReplayCopyChannels([Out] MixerReplayChannelState[] channels, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_estimate", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ReplayEstimate(ref MixerReplayEstimateIn input, ref MixerReplayEstimateOut output);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_channel_cue", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ReplayCue(uint channel, uint angleId, ulong inFrame, ulong outFrame, string recordingUuid);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_chase")]
    internal static partial int ReplayChase(uint channel, uint on);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_hold_last")]
    internal static partial int ReplayHoldLast(uint channel, uint on);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_channel_transport")]
    internal static partial int ReplayTransport(uint channel, uint playing, int speedMilli, long seekFrame);

    /// <summary>Buckets per second the replay waveform is stored at.</summary>
    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_peak_rate")]
    internal static partial uint ReplayPeakRate();

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_peak_count_recording", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ReplayPeakCountRecording(string uuid, uint angleId, out uint dropped);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_copy_peaks_recording", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int ReplayCopyPeaksRecording(string uuid, uint angleId, uint from, float* minOut, float* maxOut, uint cap);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_peak_count")]
    internal static unsafe partial uint ReplayPeakCount(uint angleId, uint* dropped);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_copy_peaks")]
    internal static unsafe partial int ReplayCopyPeaks(uint angleId, uint from, float* minOut, float* maxOut, uint cap);

    /// <summary>Recorded frame range of one angle. Nonzero when it has frames.</summary>
    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_angle_range")]
    internal static unsafe partial int ReplayAngleRange(uint angleId, ulong* first, ulong* last);

    /// <summary>
    /// Jog proxy as UYVY. Zero when the recording has no proxy. The stride is the source's
    /// bytes per row, which a store may pad beyond width * 2.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_copy_proxy")]
    internal static unsafe partial int ReplayCopyProxy(
        uint angleId, ulong frame, byte* pixels, nuint cap, uint* width, uint* height, uint* stride);

    /// <summary>Starts an MP4 export. The JSON names the file and its segments.</summary>
    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_export_start", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ReplayExportStart(string json);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_export_progress")]
    internal static unsafe partial int ReplayExportProgress(byte* outBuffer, nuint cap, nuint* written);

    [LibraryImport(LibraryName, EntryPoint = "mixer_replay_export_cancel")]
    internal static partial int ReplayExportCancel();

    [LibraryImport(LibraryName, EntryPoint = "mixer_secret_set", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SecretSet(string name, string value);

    [LibraryImport(LibraryName, EntryPoint = "mixer_decklink_connect", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ConnectDeckLink(ulong id, string device, string mode, uint frameBufferFrames);

    [LibraryImport(LibraryName, EntryPoint = "mixer_decklink_enum_devices")]
    internal static unsafe partial int DeckLinkEnumDevices(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_decklink_enum_modes", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int DeckLinkEnumModes(string device, byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_license_install", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int LicenseInstall(string ticket);

    [LibraryImport(LibraryName, EntryPoint = "mixer_license_clear")]
    internal static partial int LicenseClear();

    [LibraryImport(LibraryName, EntryPoint = "mixer_license_status")]
    internal static unsafe partial int LicenseStatus(MixerLicenseStatus* status, byte* ticketId, nuint cap);

    [LibraryImport(LibraryName, EntryPoint = "mixer_license_email")]
    internal static unsafe partial int LicenseEmail(byte* buffer, nuint cap);

    [LibraryImport(LibraryName, EntryPoint = "mixer_machine_fingerprint")]
    internal static unsafe partial int MachineFingerprint(byte* buffer, nuint cap);

    internal static string QueryLicenseEmail()
    {
        var buffer = new byte[512];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                if (LicenseEmail(ptr, (nuint)buffer.Length) != 0)
                    return "";
            }
        }
        var end = Array.IndexOf(buffer, (byte)0);
        return System.Text.Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
    }

    internal static MixerLicenseStatus? QueryLicenseStatus(out string ticketId)
    {
        MixerLicenseStatus status = default;
        var buffer = new byte[256];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                if (LicenseStatus(&status, ptr, (nuint)buffer.Length) != 0)
                {
                    ticketId = "";
                    return null;
                }
            }
        }
        var end = Array.IndexOf(buffer, (byte)0);
        ticketId = System.Text.Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
        return status;
    }

    internal static string QueryFingerprint()
    {
        var buffer = new byte[4096];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                if (MachineFingerprint(ptr, (nuint)buffer.Length) != 0)
                    return "";
            }
        }
        var end = Array.IndexOf(buffer, (byte)0);
        return System.Text.Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
    }

    internal static bool TryQueryCapabilities(out MixerCapabilities caps)
    {
        MixerCapabilities value = default;
        unsafe
        {
            if (Capabilities(&value) != 0)
            {
                caps = default;
                return false;
            }
        }
        caps = value;
        return true;
    }

    internal static MixerCapabilities QueryCapabilities() =>
        TryQueryCapabilities(out var caps) ? caps : default;

    internal static List<DeckLinkDeviceInfo> QueryDeckLinkDevices(out string error)
    {
        var buffer = new byte[1 << 16];
        int n;
        unsafe
        {
            fixed (byte* ptr = buffer)
                n = DeckLinkEnumDevices(ptr, (nuint)buffer.Length);
        }
        return ReadDeckLinkJson<DeckLinkDeviceInfo>(buffer, n, out error);
    }

    /// <summary>The displays and windows the desktop capture can record, as JSON.</summary>
    internal static string DiscoverDesktopText()
    {
        var buffer = new byte[1 << 18];
        int n;
        unsafe
        {
            fixed (byte* ptr = buffer)
                n = DesktopEnumTargets(ptr, (nuint)buffer.Length);
        }
        // 0, a negative error, or the positive ERR_BUFFER_TOO_SMALL are not JSON.
        if (n < 2 || n > buffer.Length)
            return "[]";
        return System.Text.Encoding.UTF8.GetString(buffer, 0, n);
    }

    internal static List<DeckLinkModeInfo> QueryDeckLinkModes(string device, out string error)
    {
        var buffer = new byte[1 << 16];
        int n;
        unsafe
        {
            fixed (byte* ptr = buffer)
                n = DeckLinkEnumModes(device, ptr, (nuint)buffer.Length);
        }
        return ReadDeckLinkJson<DeckLinkModeInfo>(buffer, n, out error);
    }

    private static readonly JsonSerializerOptions DeckLinkJson = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static List<T> ReadDeckLinkJson<T>(byte[] buffer, int n, out string error)
    {
        error = "";
        if (n >= 2 && n <= buffer.Length)
        {
            try
            {
                var value = JsonSerializer.Deserialize<List<T>>(buffer.AsSpan(0, n), DeckLinkJson);
                if (value is not null)
                    return value;
            }
            catch (JsonException)
            {
            }
        }
        error = LastErrorText();
        if (string.IsNullOrWhiteSpace(error))
            error = "DeckLink enumerate failed";
        return [];
    }

    [LibraryImport(LibraryName, EntryPoint = "mixer_snapshot", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Snapshot(ulong unitId, uint kind, string path);

    [LibraryImport(LibraryName, EntryPoint = "mixer_stream_encoder_devices")]
    internal static unsafe partial int StreamEncoderDevicesRaw(
        uint encoderKind, byte* buffer, nuint capacity, nuint* needed);

    /// <summary>
    /// Encoder devices the mixer can build for one encoder kind: bit 1
    /// OpenH264, 2 VideoToolbox, 4 MediaFoundation. Kind 2 lists the Windows
    /// Media Foundation encoders (hardware first) for the operator to pick.
    /// A kind without devices answers an empty list.
    /// </summary>
    internal static unsafe List<StreamEncoderDeviceInfo> StreamEncoderDevices(uint encoderKind)
    {
        nuint needed = 0;
        var code = StreamEncoderDevicesRaw(encoderKind, null, 0, &needed);
        if (code != ErrBufferTooSmall || needed == 0)
            return [];
        var buffer = new byte[needed];
        fixed (byte* ptr = buffer)
        {
            code = StreamEncoderDevicesRaw(encoderKind, ptr, (nuint)buffer.Length, &needed);
        }
        if (code != 0)
            return [];
        var length = (int)Math.Min(needed, (nuint)buffer.Length);
        try
        {
            return JsonSerializer.Deserialize<List<StreamEncoderDeviceInfo>>(
                buffer.AsSpan(0, length), DeckLinkJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    [LibraryImport(LibraryName, EntryPoint = "mixer_output_remove")]
    internal static partial int OutputRemove(ulong outputId);

    [LibraryImport(LibraryName, EntryPoint = "mixer_omt_start_send", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int StartSend(ulong unitId, string name);

    [LibraryImport(LibraryName, EntryPoint = "mixer_omt_discover")]
    internal static unsafe partial int Discover(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_ndi_discover")]
    internal static unsafe partial int DiscoverNdi(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_audio_peaks")]
    internal static unsafe partial int CopyAudioPeaks(AudioPeak* peaks, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_stats")]
    internal static unsafe partial int CopyStats(MixerStats* stats);

    [LibraryImport(LibraryName, EntryPoint = "mixer_reset_metrics")]
    internal static partial int ResetMetrics();

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_runtime_stats")]
    internal static unsafe partial int CopyRuntimeStats(MixerRuntimeStats* stats);

    [LibraryImport(LibraryName, EntryPoint = "mixer_stream_destination_stats")]
    internal static unsafe partial int StreamDestinationStats(
        ulong encoderId,
        ulong destinationId,
        uint* connected,
        ulong* videoFrames,
        ulong* dropped,
        uint* bitrate,
        uint* encoderThreads,
        uint* mediaLagMs,
        uint* sentFpsMilli,
        byte* message,
        nuint messageCap);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_input_stats")]
    internal static unsafe partial int CopyInputStats(InputRuntimeStats* stats, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_output_stats")]
    internal static unsafe partial int CopyOutputStats(OutputRuntimeStats* stats, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_source_usage")]
    internal static unsafe partial int CopySourceUsage(SourceUsage* usage, uint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_rebar_info")]
    internal static unsafe partial int CopyRebarInfo(MixerRebarInfo* info);

    [LibraryImport(LibraryName, EntryPoint = "mixer_set_rebar_optimization")]
    internal static partial int SetRebarOptimization(uint enabled);

    [LibraryImport(LibraryName, EntryPoint = "mixer_set_ndi_gpu_upload")]
    internal static partial int SetNdiGpuUpload(uint enabled);

    [LibraryImport(LibraryName, EntryPoint = "mixer_set_bus_colors")]
    internal static partial int SetBusColors(
        byte prvR, byte prvG, byte prvB,
        byte pgmR, byte pgmG, byte pgmB,
        byte inR, byte inG, byte inB);

    [LibraryImport(LibraryName, EntryPoint = "mixer_set_mv_label")]
    internal static partial int SetMvLabel(ulong sceneId, float size, uint percent, uint top);

    [LibraryImport(LibraryName, EntryPoint = "mixer_set_frame_buffer")]
    internal static partial int SetFrameBuffer(uint frames);

    [LibraryImport(LibraryName, EntryPoint = "mixer_set_monitor_present_interval")]
    internal static partial int SetMonitorPresentInterval(ulong monitorId, uint frames);

    [LibraryImport(LibraryName, EntryPoint = "mixer_thumb_set")]
    internal static partial int ThumbSet(ulong sourceId, uint width, uint height, uint interval);

    [LibraryImport(LibraryName, EntryPoint = "mixer_thumb_read")]
    internal static unsafe partial int ThumbRead(ulong sourceId, byte* buf, nuint cap, uint* outW, uint* outH, uint* outStride);

    [LibraryImport(LibraryName, EntryPoint = "mixer_last_error")]
    internal static unsafe partial int LastError(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_take_fatal")]
    internal static unsafe partial int TakeFatal(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_load", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int SessionLoad(string path, byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_has_assets", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SessionHasAssets(string path);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_import", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int SessionImport(string exportPath, string sessionDest, string mediaDir, byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_current_path")]
    internal static unsafe partial int SessionCurrentPath(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_load_rev", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int SessionLoadRev(string path, uint index, byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_history", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int SessionHistory(string path, byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_clear_current")]
    internal static partial int SessionClearCurrent();

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_save", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int SessionSave(string path, byte* json, nuint length);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_export", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int SessionExport(string path, byte* json, nuint length);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_canonicalize")]
    internal static unsafe partial int SessionCanonicalize(byte* json, nuint length, byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_publish")]
    internal static unsafe partial int SessionPublish(byte* json, nuint length);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_replace")]
    internal static unsafe partial int SessionReplace(byte* json, nuint length, ulong expectedRevision);

    /// <summary>
    /// Applies one session mutation. The core applies it to the live document, so an
    /// edit another window made in the meantime is kept rather than replaced.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "mixer_session_mutate")]
    internal static unsafe partial int SessionMutate(byte* json, nuint length);

    [LibraryImport(LibraryName, EntryPoint = "mixer_session_register_input")]
    internal static unsafe partial int SessionRegisterInput(byte* json, nuint length);

    [LibraryImport(LibraryName, EntryPoint = "mixer_poll_events")]
    internal static unsafe partial int PollEvents(ulong after, byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_api_configure", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ApiConfigure(uint enabled, uint port, string user, string pass);

    [LibraryImport(LibraryName, EntryPoint = "mixer_api_listen_owner")]
    internal static unsafe partial int ApiListenOwner(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_tcp_configure")]
    internal static partial int TcpConfigure(uint enabled);

    [LibraryImport(LibraryName, EntryPoint = "mixer_tcp_listen_owner")]
    internal static unsafe partial int TcpListenOwner(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_ws_configure")]
    internal static partial int WsConfigure(uint enabled, uint port);

    [LibraryImport(LibraryName, EntryPoint = "mixer_ws_configure_bind", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int WsConfigureBind(uint enabled, string host, uint port);

    [LibraryImport(LibraryName, EntryPoint = "mixer_ws_configure_owned", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int WsConfigureOwned(uint enabled, string host, uint port, string token, string maxRole, string mediaDirectory);

    [LibraryImport(LibraryName, EntryPoint = "mixer_ws_listen_owner")]
    internal static unsafe partial int WsListenOwner(byte* buffer, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "mixer_copy_snapshot")]
    internal static unsafe partial int CopySnapshot(byte* buffer, nuint capacity);

    internal static string ApiListenOwnerText()
    {
        var buffer = new byte[256];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = ApiListenOwner(ptr, (nuint)buffer.Length);
                return n > 0 ? Encoding.UTF8.GetString(buffer, 0, n) : string.Empty;
            }
        }
    }

    internal static string TcpListenOwnerText()
    {
        var buffer = new byte[256];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = TcpListenOwner(ptr, (nuint)buffer.Length);
                return n > 0 ? Encoding.UTF8.GetString(buffer, 0, n) : string.Empty;
            }
        }
    }

    internal static string WsListenOwnerText()
    {
        var buffer = new byte[256];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = WsListenOwner(ptr, (nuint)buffer.Length);
                return n > 0 ? Encoding.UTF8.GetString(buffer, 0, n) : string.Empty;
            }
        }
    }

    internal static bool TrySourceStatus(ulong id, out MixerSourceStatus status)
    {
        unsafe
        {
            var local = stackalloc MixerSourceStatus[1];
            var code = SourceStatus(id, local);
            status = local[0];
            return code == 0;
        }
    }

    internal static string SourceErrorText(ulong id)
    {
        var buffer = new byte[1024];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = SourceCopyError(id, ptr, (nuint)buffer.Length);
                return n > 0 ? Encoding.UTF8.GetString(buffer, 0, n) : string.Empty;
            }
        }
    }

    internal static string LastErrorText()
    {
        var buffer = new byte[1024];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = LastError(ptr, (nuint)buffer.Length);
                return n > 0 ? Encoding.UTF8.GetString(buffer, 0, n) : string.Empty;
            }
        }
    }

    internal static string TakeFatalText()
    {
        var buffer = new byte[1024];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = TakeFatal(ptr, (nuint)buffer.Length);
                return n > 0 ? Encoding.UTF8.GetString(buffer, 0, n) : string.Empty;
            }
        }
    }

    internal static unsafe string SessionLoadText(string path) =>
        CopyUtf8((ptr, cap) => SessionLoad(path, ptr, cap));

    internal static unsafe string SessionImportText(string exportPath, string sessionDest, string mediaDir) =>
        CopyUtf8((ptr, cap) => SessionImport(exportPath, sessionDest, mediaDir, ptr, cap));

    internal static unsafe string SessionCurrentPathText() =>
        CopyUtf8((ptr, cap) => SessionCurrentPath(ptr, cap), 4096);

    internal static bool SessionFileHasAssets(string path)
    {
        var code = SessionHasAssets(path);
        if (code < 0)
            ThrowIfFailed(-code, "Load session");
        return code > 0;
    }

    internal static unsafe string SessionLoadRevText(string path, uint index) =>
        CopyUtf8((ptr, cap) => SessionLoadRev(path, index, ptr, cap));

    internal static unsafe string SessionHistoryText(string path) =>
        CopyUtf8((ptr, cap) => SessionHistory(path, ptr, cap));

    internal static void SessionSaveText(string path, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        unsafe
        {
            fixed (byte* ptr = bytes)
            {
                ThrowIfFailed(SessionSave(path, ptr, (nuint)bytes.Length), "Save session");
            }
        }
    }

    internal static void SessionExportText(string path, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        unsafe
        {
            fixed (byte* ptr = bytes)
            {
                ThrowIfFailed(SessionExport(path, ptr, (nuint)bytes.Length), "Export session");
            }
        }
    }

    internal static void SessionPublishText(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        unsafe
        {
            fixed (byte* ptr = bytes)
            {
                ThrowIfFailed(SessionPublish(ptr, (nuint)bytes.Length), "Publish session");
            }
        }
    }

    internal static void SessionReplaceText(string json, ulong expectedRevision = 0)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        unsafe
        {
            fixed (byte* ptr = bytes)
            {
                ThrowIfFailed(SessionReplace(ptr, (nuint)bytes.Length, expectedRevision), "Replace session");
            }
        }
    }

    /// <summary>
    /// Applies one mutation. The core refuses a mutation it cannot apply and says why,
    /// which reaches the host through <see cref="LastErrorText"/>.
    /// </summary>
    internal static void SessionMutateText(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        unsafe
        {
            fixed (byte* ptr = bytes)
            {
                ThrowIfFailed(SessionMutate(ptr, (nuint)bytes.Length), "Mutate session");
            }
        }
    }

    internal unsafe delegate int Utf8Copy(byte* buffer, nuint cap);

    internal static unsafe string CopyUtf8(Utf8Copy call, int startCap = 1 << 20)
    {
        var buffer = new byte[startCap];
        for (;;)
        {
            unsafe
            {
                fixed (byte* ptr = buffer)
                {
                    var n = call(ptr, (nuint)buffer.Length);
                    if (n >= 0)
                        return n == 0 ? string.Empty : Encoding.UTF8.GetString(buffer, 0, n);
                    var needed = -n;
                    if (buffer.Length < 16 << 20 && (needed == 1 || needed == ErrBufferTooSmall || needed > buffer.Length))
                    {
                        var next = needed > buffer.Length ? needed : buffer.Length * 2;
                        buffer = new byte[Math.Min(Math.Max(next, buffer.Length * 2), 16 << 20)];
                        continue;
                    }
                    ThrowIfFailed(needed, "Copy buffer");
                    return string.Empty;
                }
            }
        }
    }

    internal static unsafe string PollEventsText(ulong after) =>
        CopyUtf8((ptr, cap) => PollEvents(after, ptr, cap), 1 << 16);

    internal static unsafe string SnapshotText() =>
        CopyUtf8(CopySnapshot);

    internal static string DiscoverText()
    {
        var buffer = new byte[8192];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = Discover(ptr, (nuint)buffer.Length);
                if (n <= 0)
                    return string.Empty;
                return Encoding.UTF8.GetString(buffer, 0, n);
            }
        }
    }

    internal static string DiscoverNdiText()
    {
        var buffer = new byte[8192];
        unsafe
        {
            fixed (byte* ptr = buffer)
            {
                var n = DiscoverNdi(ptr, (nuint)buffer.Length);
                if (n <= 0)
                    return string.Empty;
                return Encoding.UTF8.GetString(buffer, 0, n);
            }
        }
    }

    internal static unsafe string AudioProcessListText() =>
        CopyUtf8(AudioProcessList, 1 << 16);

    internal static List<(string Name, string Id)> EnumVideoCaptures()
    {
        var list = new List<(string, string)>();
        var buffer = new MixerVideoCaptureInfo[64];
        unsafe
        {
            fixed (MixerVideoCaptureInfo* ptr = buffer)
            {
                var n = VideoEnumCaptures(ptr, (uint)buffer.Length);
                for (var i = 0; i < n && i < buffer.Length; i++)
                {
                    var current = ptr + i;
                    var id = ReadFixedUtf8(current->Id, 512);
                    var name = ReadFixedUtf8(current->Name, 256);
                    if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                        list.Add((name, id));
                }
            }
        }
        return list;
    }

    internal static List<MixerVideoCaptureMode> EnumVideoCaptureModes(string deviceId)
    {
        var list = new List<MixerVideoCaptureMode>();
        var buffer = new MixerVideoCaptureMode[64];
        unsafe
        {
            fixed (MixerVideoCaptureMode* ptr = buffer)
            {
                var n = VideoEnumCaptureModes(deviceId, ptr, (uint)buffer.Length);
                for (var i = 0; i < n && i < buffer.Length; i++)
                    list.Add(buffer[i]);
            }
        }
        return list;
    }

    private static unsafe string ReadFixedUtf8(byte* ptr, int cap)
    {
        var n = 0;
        while (n < cap && ptr[n] != 0)
            n++;
        return n == 0 ? "" : Encoding.UTF8.GetString(new ReadOnlySpan<byte>(ptr, n));
    }

    internal static bool TryCopyVideoInfo(ulong id, out MixerVideoInfo info)
    {
        unsafe
        {
            var local = stackalloc MixerVideoInfo[1];
            var code = CopyVideoInfo(id, local);
            info = local[0];
            return code == 0;
        }
    }

    internal static void ThrowIfFailed(int code, string action)
    {
        if (code == 0)
            return;
        var message = Loc.Error(action, code);
        var detail = LastErrorText();
        if (!string.IsNullOrEmpty(detail))
            message = $"{message} ({detail})";
        throw new InvalidOperationException(message);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerVideoInfo
{
    public uint Playing;
    public uint IsFile;
    public long PositionHns;
    public long DurationHns;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerSourceStatus
{
    public uint Connected;
    public uint HasVideo;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MixerVideoCaptureInfo
{
    public fixed byte Id[512];
    public fixed byte Name[256];
}

[StructLayout(LayoutKind.Sequential)]
internal struct Rect
{
    public float X;
    public float Y;
    public float Width;
    public float Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct OverlayDesc
{
    public ulong SourceId;
    public Rect Rect;
    public Rect Crop;
    public float Opacity;
    public int Z;
    public uint AudioFollow;
    public uint Hidden;
    public nint Label;
    public ulong LayerId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EivizCurve
{
    public uint Kind;
    public float X1;
    public float Y1;
    public float X2;
    public float Y2;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EivizMotion
{
    public uint DurationFrames;
    public uint Easing;
    public float X1;
    public float Y1;
    public float X2;
    public float Y2;
    public uint HasBezier;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EivizSceneCamera
{
    public float X;
    public float Y;
    public float Zoom;
}

[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct EivizSceneStateDesc
{
    [FieldOffset(0)] public ulong Id;
    [FieldOffset(8)] public nint Layers;
    [FieldOffset(16)] public uint LayerCount;
    [FieldOffset(20)] public EivizMotion Enter;
    [FieldOffset(48)] public EivizSceneCamera Camera;
    [FieldOffset(60)] public uint HasCamera;
}

[StructLayout(LayoutKind.Explicit, Size = 72)]
internal struct EivizSequenceStepDesc
{
    [FieldOffset(0)] public ulong StateId;
    [FieldOffset(8)] public EivizMotion Motion;
    [FieldOffset(36)] public uint HasMotion;
    [FieldOffset(40)] public uint HoldFrames;
    /// <summary>Replay channel this step cues. Ignored unless <see cref="ReplayActive"/>.</summary>
    [FieldOffset(44)] public uint ReplayChannel;
    [FieldOffset(48)] public uint ReplayActive;
    [FieldOffset(52)] public uint ReplayPlay;
    /// <summary>Clip to cue; empty means the newest clip on the channel.</summary>
    [FieldOffset(56)] public nint ReplayClip;
    [FieldOffset(64)] public nuint ReplayClipLen;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct EivizSceneSequenceDesc
{
    [FieldOffset(0)] public ulong Id;
    [FieldOffset(8)] public nint Steps;
    [FieldOffset(16)] public uint StepCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EivizReachedLayer
{
    public ulong LayerId;
    public ulong StateId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EivizActiveMove
{
    public ulong MoveId;
    public ulong StateId;
    public ulong SequenceId;
    public float Progress;
    public uint LayerCount;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct EivizActiveSequence
{
    [FieldOffset(0)] public ulong SequenceId;
    [FieldOffset(8)] public uint StepIndex;
    [FieldOffset(12)] public uint Reverse;
    [FieldOffset(16)] public uint Holding;
}

internal sealed class StreamEncoderDeviceInfo
{
    public string Name { get; set; } = "";
    public bool Hardware { get; set; }
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerCapabilities
{
    public uint Plan;
    public uint MixingUnitLimit;
    public uint DecklinkInputLimit;
    public uint DecklinkOutputLimit;
    public uint RtmpMaxWidth;
    public uint RtmpMaxHeight;
    public uint RtmpMaxFpsNum;
    public uint RtmpMaxFpsDen;
    public uint Recording;
    public uint Srt;
    public uint HardwareEncode;
    public uint DecklinkLinked;
    public uint RtmpLinked;
    public uint ReplayAngleLimit;
    public uint ReplayChannelLimit;
    public uint ReplayLinked;
    // Bit n is ON when stream encoder code n can start: 1 OpenH264,
    // 2 VideoToolbox, 4 MediaFoundation.
    public uint StreamEncoderMask;
}

/// <summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MixerReplayAngleStats
{
    public uint AngleId;
    public ulong SceneGpuId;
    public uint EncodeMsAvgMilli;
    public uint EncodeMsMaxMilli;
    public uint EncodeQueueLen;
    public uint EncodeQueueCap;
    public ulong WriteBufferBytes;
    public ulong WriteBufferCap;
    public uint WriteLatencyP95Ms;
    public ulong FramesWritten;
    public ulong DroppedReadback;
    public ulong DroppedEncode;
    public ulong DroppedWrite;
    public ulong BytesWritten;
    public uint Segments;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerReplayStats
{
    public uint State;
    public uint StopReason;
    public uint Severity;
    public uint Issues;
    public ulong RecordingFrame;
    public ulong FirstFrame;
    public ulong LastFrame;
    public ulong FreeBytes;
    public ulong ReserveBytes;
    public ulong WriteRateBps;
    public ulong WriteRateInstantBps;
    public ulong EstimateRateBps;
    public uint RemainingSecs;
    public uint RemainingIsEstimate;
    public ulong FramesWritten;
    public ulong FramesDropped;
    public uint FramesDroppedRecent;
    public uint AngleCount;
    public uint ChannelCount;
    public ulong MarkInFrame;
    public uint MarkInValid;
    public ulong FramesOffered;
    public ulong FramesPushed;
    /// <summary>Wall clock of the recording's frame 0 (ms since the epoch); 0 when unknown.</summary>
    public ulong StartedUnixMs;
}

/// <summary>What a replay channel is showing, and where in its clip it is.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MixerReplayChannelState
{
    public uint ChannelIndex;
    public ulong SourceId;
    public uint Playing;
    public int SpeedMilli;
    /// <summary>Source frame the channel is on, in the recording's own numbering.</summary>
    public ulong PositionFrame;
    public ulong InFrame;
    public ulong OutFrame;
    public uint AngleId;
    public ulong ClipUidHash;
    public ulong SubstitutedFrames;
    public uint DecodeMsAvgMilli;
    public ulong DecodeMisses;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerReplayEstimateIn
{
    public uint Width;
    public uint Height;
    public uint FpsNum;
    public uint FpsDen;
    /// <summary>0 = HQ, 1 = SQ, 2 = LQ, matching the Pro API.</summary>
    public uint Profile;
    public uint AngleCount;
    public IntPtr Path;
    public nuint PathLen;
    public ulong ReserveBytes;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerReplayEstimateOut
{
    public ulong FreeBytes;
    public ulong EstimateRateBps;
    public uint RemainingSecs;
    public uint PathWritable;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerLicenseStatus
{
    public uint State;
    public uint Plan;
    public long ExpiresAt;
}

[StructLayout(LayoutKind.Sequential)]
internal struct AudioPeak
{
    public ulong SourceId;
    public float Left;
    public float Right;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerStats
{
    public float RenderMs;
    public float FrameBudgetMs;
    public ulong RamBytes;
    public ulong VramBytes;
    public ulong ComposeVramBytes;
    public ulong DelayVramBytes;
    public ulong SurfaceLost;
    /// <summary>
    /// Appended after the first layout. The native side writes the whole struct, so these
    /// must be present even when the host never reads them: leaving them out made
    /// mixer_copy_stats write 16 bytes past the caller's struct, which corrupted the stack
    /// of whatever ran next (the resource monitor crashed on an unrelated line).
    /// </summary>
    public ulong FramesRendered;
    public ulong FramesSkipped;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerRuntimeStats
{
    public ulong UptimeMs;
    public ulong RenderSkipped;
    /// <summary>Frames composed since start. Its growth rate is the master frame rate.</summary>
    public ulong FramesRendered;
    public ulong InputQueueDropped;
    public uint OutputOmt;
    public uint OutputNdi;
    public uint OutputDeckLink;
    public uint OutputOmtSubscribed;
    public uint OutputNdiConnections;
    public uint StreamSlow;
    public uint StreamLagMs;
    public uint StreamFpsMilli;
    public uint StreamTargetFpsMilli;
    public ulong StreamDropped;
}

[StructLayout(LayoutKind.Sequential)]
internal struct InputRuntimeStats
{
    public ulong SourceId;
    public ulong UptimeMs;
    public ulong QueueDropped;
}

[StructLayout(LayoutKind.Sequential)]
internal struct OutputRuntimeStats
{
    public ulong OutputId;
    public uint Transport;
    public ulong UptimeMs;
    public uint Connections;
    public uint Enabled;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MixerRebarInfo
{
    public uint Available;
    public uint Active;
    public uint Uma;
    public uint GpuUploadHeaps;
    public ulong BarBytes;
    public ulong VramBytes;
    public fixed byte Adapter[128];

    public string AdapterName()
    {
        unsafe
        {
            fixed (byte* ptr = Adapter)
            {
                var n = 0;
                while (n < 128 && ptr[n] != 0)
                    n++;
                return n == 0 ? "" : System.Text.Encoding.UTF8.GetString(ptr, n);
            }
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct SourceUsage
{
    public ulong SourceId;
    public uint Width;
    public uint Height;
    public ulong RamBytes;
    public ulong VramBytes;
    public float GpuPct;
}

[StructLayout(LayoutKind.Sequential)]
internal struct UnitState
{
    public ulong ProgramSource;
    public ulong PreviewSource;
    public float Mix;
    public uint TransitionKind;
    public uint MvSlotCount;
    public ulong Mv0;
    public ulong Mv1;
    public ulong Mv2;
    public ulong Mv3;
    public ulong Mv4;
    public ulong Mv5;
    public ulong Mv6;
    public ulong Mv7;
    public ulong Mv8;
    public ulong Mv9;
    public ulong Mv10;
    public ulong Mv11;
    public ulong Mv12;
    public ulong Mv13;
    public ulong Mv14;
    public ulong Mv15;
    public uint TransitionEasing;
    public uint TransitionDirection;
    public uint KeepPreview;
    public uint Pad;
    public float DipR;
    public float DipG;
    public float DipB;
    public float DipA;
    public ulong IncomingSource;
    public float Softness;
    public float Param;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MixerVideoCaptureMode
{
    public uint Width;
    public uint Height;
    public uint FpsNum;
    public uint FpsDen;
    public uint Format;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MixerAudioBusInfo
{
    public ulong Id;
    public uint DeviceKind;
    public int MapLeft;
    public int MapRight;
    public float Gain;
    public uint Mute;
    public fixed byte DeviceId[256];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MixerAudioDeviceInfo
{
    public uint Kind;
    public uint Channels;
    public fixed byte Id[256];
    public fixed byte Name[256];
    public uint Direction;
    public uint Caps;
}

internal sealed class DeckLinkDeviceInfo
{
    public string Id { get; set; } = "";
    public string Model { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Capture { get; set; }
    public bool Playback { get; set; }

    public string Label =>
        !string.IsNullOrWhiteSpace(Name) ? Name
        : !string.IsNullOrWhiteSpace(Model) ? Model
        : Id;
}

internal sealed class DeckLinkModeInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public uint Width { get; set; }
    public uint Height { get; set; }
    public uint FpsNum { get; set; }
    public uint FpsDen { get; set; }

    public string Label => !string.IsNullOrWhiteSpace(Name) ? Name : $"{Width}x{Height}";
}

/// <summary>One display or window the desktop capture can record.</summary>
internal sealed class DesktopTargetInfo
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





