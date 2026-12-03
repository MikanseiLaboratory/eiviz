pub const OK: i32 = 0;
pub const ERR_ALREADY_CREATED: i32 = 1;
pub const ERR_NOT_CREATED: i32 = 2;
pub const ERR_INVALID_ARGUMENT: i32 = 3;

/// Decoder choice passed to `mixer_video_start_ex`.
pub const DECODE_PATH_AUTO: u32 = 0;
pub const DECODE_PATH_ACCELERATED: u32 = 1;
pub const DECODE_PATH_CPU: u32 = 2;
pub const DECODE_PATH_MEDIAFOUNDATION: u32 = 3;
pub const DECODE_PATH_VULKAN: u32 = 4;
pub const ERR_DEVICE: i32 = 4;
pub const ERR_IO: i32 = 5;
pub const ERR_BUFFER_TOO_SMALL: i32 = 6;
/// The linked plan does not include this feature or quota.
pub const ERR_NOT_SUPPORTED_PLAN: i32 = 7;

pub const BACKEND_AUTO: u32 = 0;
pub const BACKEND_DX12: u32 = 1;
pub const BACKEND_VULKAN: u32 = 2;
pub const BACKEND_METAL: u32 = 3;

pub const SRC_COLOR: u64 = 1;
pub const SRC_BARS: u64 = 2;
pub const SRC_BLACK: u64 = 3;
pub const SRC_BLUE: u64 = 4;

pub const INCOMING_PREVIEW: u64 = 0;
pub const INCOMING_PROGRAM: u64 = u64::MAX;

pub const FMT_UYVY: u32 = 0;
pub const FMT_BGRA: u32 = 1;
pub const FMT_UYVA: u32 = 2;
pub const FMT_RGBA: u32 = 3;

pub const TRANSITION_CUT: u32 = 0;
pub const TRANSITION_FADE: u32 = 1;
pub const TRANSITION_DIP: u32 = 2;
pub const TRANSITION_WIPE: u32 = 3;
pub const TRANSITION_SLIDE: u32 = 4;
pub const TRANSITION_PUSH: u32 = 5;
pub const TRANSITION_IRIS: u32 = 6;
pub const TRANSITION_BLINDS: u32 = 7;
pub const TRANSITION_ZOOM: u32 = 8;
pub const TRANSITION_ADDITIVE: u32 = 9;
pub const TRANSITION_CUBE: u32 = 10;
pub const TRANSITION_CROSS_ZOOM: u32 = 11;
pub const TRANSITION_FLY_ROTATE: u32 = 12;
pub const TRANSITION_BARN_DOOR: u32 = 13;
pub const TRANSITION_CLOCK: u32 = 14;
pub const TRANSITION_LOREZ: u32 = 15;
pub const TRANSITION_METAMIX: u32 = 16;
pub const TRANSITION_TILE: u32 = 17;
pub const TRANSITION_FLIP: u32 = 18;
pub const TRANSITION_GLITCH: u32 = 19;
pub const TRANSITION_SWIRL: u32 = 20;
pub const TRANSITION_LUMA_MORPH: u32 = 21;
pub const TRANSITION_PARTS: u32 = 22;
pub const TRANSITION_STATIC: u32 = 23;
pub const TRANSITION_SHIFT_RGB: u32 = 24;
pub const TRANSITION_DISPLACE: u32 = 25;
pub const TRANSITION_RIPPLE: u32 = 26;
pub const TRANSITION_GRID_DISSOLVE: u32 = 27;
pub const TRANSITION_CUBE_ZOOM: u32 = 28;
pub const TRANSITION_PAGE_CURL: u32 = 29;
pub const TRANSITION_KALEIDOSCOPE: u32 = 30;
pub const TRANSITION_POLAR: u32 = 31;
pub const TRANSITION_FILM_BURN: u32 = 32;
pub const TRANSITION_ZOOM_BLUR: u32 = 33;
pub const TRANSITION_MULTITASK: u32 = 34;
pub const TRANSITION_HEART: u32 = 35;
pub const TRANSITION_DIAMOND: u32 = 36;
pub const TRANSITION_STAR: u32 = 37;
pub const TRANSITION_ROLLER_DOOR: u32 = 38;
pub const TRANSITION_PIXEL_SORT: u32 = 39;
pub const TRANSITION_DATAMOSH: u32 = 40;
pub const TRANSITION_VISUAL_DISSOLVE: u32 = 41;
pub const TRANSITION_OPTICAL_FLOW: u32 = 42;
pub const TRANSITION_BLOOM: u32 = 43;
pub const TRANSITION_CUSTOM: u32 = 50;
pub const TRANSITION_STINGER: u32 = 100;

pub const TRANSITION_DIR_LEFT: u32 = 0;
pub const TRANSITION_DIR_RIGHT: u32 = 1;
pub const TRANSITION_DIR_UP: u32 = 2;
pub const TRANSITION_DIR_DOWN: u32 = 3;

pub const EASING_LINEAR: u32 = 0;
pub const EASING_IN: u32 = 1;
pub const EASING_OUT: u32 = 2;
pub const EASING_IN_OUT: u32 = 3;
pub const EASING_SMOOTHSTEP: u32 = 4;
pub const EASING_BEZIER: u32 = 5;
pub const EASING_HOLD: u32 = 6;

/// Cubic Bezier handles. `x1` and `x2` must lie in `[0, 1]`. `y` may overshoot.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct EivizCurve {
    pub kind: u32,
    pub x1: f32,
    pub y1: f32,
    pub x2: f32,
    pub y2: f32,
}

impl Default for EivizCurve {
    fn default() -> Self {
        Self {
            kind: EASING_LINEAR,
            x1: 0.0,
            y1: 0.0,
            x2: 1.0,
            y2: 1.0,
        }
    }
}

pub const DURATION_FRAMES: u32 = 0;
pub const DURATION_MS: u32 = 1;

pub const SCENE_SEQ_PLAY: u32 = 1;
pub const SCENE_SEQ_REVERSE: u32 = 2;
pub const SCENE_SEQ_STOP: u32 = 3;

pub const OUTPUT_PROGRAM: u32 = 0;
pub const OUTPUT_PREVIEW: u32 = 1;
/// Host/C ABI bus id for a Multiview surface (`EIVIZ_OUTPUT_MULTIVIEW`).
#[allow(dead_code)]
pub const OUTPUT_MULTIVIEW: u32 = 2;
/// `mixer_snapshot` kind: `unit_id` is an Input/source GPU id, not a Mixing Unit.
pub const OUTPUT_SOURCE: u32 = 3;

pub const SCENE_BASE: u64 = 0x0001_0000;
pub const MULTIVIEW_BASE: u64 = 0x0002_0000;
pub const LABEL_BASE: u64 = 0x0003_0000;
pub const AUDIO_BUS_PEAK_BASE: u64 = 0x0004_0000;
/// Peak id for the headphone bus. It is not `AUDIO_BUS_PEAK_BASE | unit_id`.
pub const AUDIO_HEADPHONE_PEAK: u64 = 0x0004_FFFF;
/// Replay ids are owned by the control crate so the session model and the mixer
/// cannot disagree about which bands Replay occupies.
pub const REPLAY_RECORD_BASE: u64 = eiviz_control::ids::REPLAY_RECORD_BASE;

pub const REPLAY_STATE_IDLE: u32 = 0;
pub const REPLAY_STATE_RECORDING: u32 = 1;
pub const REPLAY_STATE_STOPPED: u32 = 2;
pub const REPLAY_STOP_NONE: u32 = 0;
pub const REPLAY_STOP_USER: u32 = 1;
pub const REPLAY_STOP_STORAGE_FULL: u32 = 2;
pub const REPLAY_STOP_BUFFER_FULL: u32 = 3;
pub const REPLAY_STOP_IO_ERROR: u32 = 4;
pub const REPLAY_STOP_FPS_CHANGED: u32 = 5;
pub const REPLAY_ISSUE_CPU_ENCODE: u32 = 1 << 0;
pub const REPLAY_ISSUE_STORAGE_WRITE: u32 = 1 << 1;
pub const REPLAY_ISSUE_GPU_READBACK: u32 = 1 << 2;
pub const REPLAY_ISSUE_STORAGE_LOW: u32 = 1 << 3;
pub const REPLAY_ISSUE_STORAGE_FULL: u32 = 1 << 4;
pub const REPLAY_ISSUE_FRAMES_DROPPED: u32 = 1 << 5;
pub const REPLAY_ISSUE_STOPPED_BY_POLICY: u32 = 1 << 6;
pub const REPLAY_ISSUE_PRO_UNAVAILABLE: u32 = 1 << 7;
/// A GPU angle could not encode: the codec could not be built or the texture could not
/// be sampled. Distinct from a slow disk, which is the other reason frames go missing.
pub const REPLAY_ISSUE_ENCODER_UNAVAILABLE: u32 = 1 << 8;
pub const REPLAY_SEVERITY_OK: u32 = 0;
pub const REPLAY_SEVERITY_WARNING: u32 = 1;
pub const REPLAY_SEVERITY_CRITICAL: u32 = 2;
pub const MU_SOURCE_FLAG: u64 = 0x8000_0000_0000_0000;

pub const OUT_OMT: u32 = 0;
pub const OUT_NDI: u32 = 1;
pub const OUT_DECKLINK: u32 = 2;
pub const OUT_RTMP: u32 = 3;

/// `0` is denied and [`u32::MAX`] is unlimited. See `eiviz_pro_api::Quota`.
#[allow(dead_code)]
pub const QUOTA_UNLIMITED: u32 = u32::MAX;

/// Availability bits for [`MixerCapabilities`]. Bit `n` is ON when encoder
/// code `n` in `ProStreamConfig.encoder` can start a stream on this build:
/// `1 << 0` OpenH264, `1 << 1` VideoToolbox, `1 << 2` MediaFoundation.
pub const STREAM_ENCODER_BIT_OPENH264: u32 = 1;
pub const STREAM_ENCODER_BIT_VIDEOTOOLBOX: u32 = 1 << 1;
pub const STREAM_ENCODER_BIT_MEDIAFOUNDATION: u32 = 1 << 2;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerCapabilities {
    pub plan: u32,
    pub mixing_unit_limit: u32,
    pub decklink_input_limit: u32,
    pub decklink_output_limit: u32,
    pub rtmp_max_width: u32,
    pub rtmp_max_height: u32,
    pub rtmp_max_fps_num: u32,
    pub rtmp_max_fps_den: u32,
    pub recording: u32,
    pub srt: u32,
    pub hardware_encode: u32,
    pub decklink_linked: u32,
    pub rtmp_linked: u32,
    pub replay_angle_limit: u32,
    pub replay_channel_limit: u32,
    pub replay_linked: u32,
    /// Available stream encoder kinds. A mixer without the Pro streaming
    /// module reports nothing, and the host then offers only the encoder it
    /// knows anyway.
    pub stream_encoder_mask: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerReplayStats {
    pub state: u32,
    pub stop_reason: u32,
    pub severity: u32,
    pub issues: u32,
    pub recording_frame: u64,
    pub first_frame: u64,
    pub last_frame: u64,
    pub free_bytes: u64,
    pub reserve_bytes: u64,
    pub write_rate_bps: u64,
    pub write_rate_instant_bps: u64,
    pub estimate_rate_bps: u64,
    pub remaining_secs: u32,
    pub remaining_is_estimate: u32,
    pub frames_written: u64,
    pub frames_dropped: u64,
    pub frames_dropped_recent: u32,
    pub angle_count: u32,
    pub channel_count: u32,
    pub mark_in_frame: u64,
    pub mark_in_valid: u32,
    /// Frames the readback handed to the recorder. Compared with
    /// `recording_frame` it says whether picture is lost on the way in or later,
    /// at the encoder.
    pub frames_offered: u64,
    /// Frames handed to the readback. `frames_offered` should match it: the
    /// difference is picture the readback could not carry.
    pub frames_pushed: u64,
    /// Wall clock of the recording's frame 0, in milliseconds since the epoch. Zero
    /// when nothing has been recorded since the mixer started.
    pub started_unix_ms: u64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerReplayAngleStats {
    pub angle_id: u32,
    pub scene_gpu_id: u64,
    pub encode_ms_avg_milli: u32,
    pub encode_ms_max_milli: u32,
    pub encode_queue_len: u32,
    pub encode_queue_cap: u32,
    pub write_buffer_bytes: u64,
    pub write_buffer_cap: u64,
    pub write_latency_p95_ms: u32,
    pub frames_written: u64,
    pub dropped_readback: u64,
    pub dropped_encode: u64,
    pub dropped_write: u64,
    pub bytes_written: u64,
    pub segments: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerReplayChannelState {
    pub channel_index: u32,
    pub source_id: u64,
    pub playing: u32,
    pub speed_milli: i32,
    pub position_frame: u64,
    pub in_frame: u64,
    pub out_frame: u64,
    pub angle_id: u32,
    pub clip_uid_hash: u64,
    pub substituted_frames: u64,
    pub decode_ms_avg_milli: u32,
    pub decode_misses: u64,
}

#[repr(C)]
pub struct MixerReplayEstimateIn {
    pub width: u32,
    pub height: u32,
    pub fps_num: u32,
    pub fps_den: u32,
    pub profile: u32,
    pub angle_count: u32,
    pub path: *const u8,
    pub path_len: usize,
    pub reserve_bytes: u64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerReplayEstimateOut {
    pub free_bytes: u64,
    pub estimate_rate_bps: u64,
    pub remaining_secs: u32,
    pub path_writable: u32,
}

/// `state` matches [`eiviz_pro_api::LicenseCondition::abi`].
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct MixerLicenseStatus {
    pub state: u32,
    pub plan: u32,
    pub expires_at: i64,
}

pub const SRC_KIND_SCENE: u32 = 0;
pub const SRC_KIND_MU_PREVIEW: u32 = 1;
pub const SRC_KIND_MU_PROGRAM: u32 = 2;
pub const SRC_KIND_MU_MULTIVIEW: u32 = 3;
pub const SRC_KIND_INPUT: u32 = 4;

pub const GEN_SOLID: u32 = 0;
pub const GEN_BARS: u32 = 1;

pub const SAVE_ALWAYS_LOW: u32 = 0;
pub const SAVE_NOT_ON_PROGRAM: u32 = 1;
pub const SAVE_NOT_ON_PREVIEW_OR_PROGRAM: u32 = 2;
pub const SAVE_ALWAYS_FULL: u32 = 3;
pub const SAVE_FLAG_MULTIVIEW: u32 = 1;

// NDI receive-quality policy. Zero is the default so a host that has not learned
// the field keeps the documented `ProgramPreview` behaviour.
pub const NDI_QUALITY_PROGRAM_PREVIEW: u32 = 0;
pub const NDI_QUALITY_PROGRAM: u32 = 1;
pub const NDI_QUALITY_ALWAYS_FULL: u32 = 2;
pub const NDI_QUALITY_ALWAYS_REDUCED: u32 = 3;

pub const MV_SLOT_MAX: usize = 16;
pub const MU_BUS_PREVIEW: u64 = 0x1000_0000_0000_0000;
pub const MU_ID_MASK: u64 = 0x0FFF_FFFF_FFFF_FFFF;

pub const NATIVE_WIN32_HWND: u32 = 1;
pub const NATIVE_APPKIT_NSVIEW: u32 = 2;
/// A WinUI 3 `SwapChainPanel` (`IInspectable*`). DX12 only, because the panel wants a
/// composition swapchain (`CreateSwapChainForComposition` + `SetSwapChain`), which
/// Vulkan and Metal cannot create. wgpu increments the object's refcount and keeps the
/// panel alive for as long as the surface exists, so the host may release its own
/// reference once attach returns.
///
/// The creation side must run on the thread that owns the panel: `SetSwapChain` is a
/// UI-thread call. Only the first configure creates a swapchain; later resizes reuse
/// it, so the render thread stays free to resize.
pub const NATIVE_DX12_SWAPCHAIN_PANEL: u32 = 3;

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub(crate) struct NativeSurface {
    pub kind: u32,
    pub handle: isize,
}

impl NativeSurface {
    pub fn parse(kind: u32, handle: isize) -> Result<Self, i32> {
        if handle == 0 {
            return Err(ERR_INVALID_ARGUMENT);
        }
        // The Windows build always enables wgpu's `dx12` feature for the mixer, so the
        // panel target exists there. Every other OS rejects the kind at the door.
        let supported = match kind {
            NATIVE_WIN32_HWND => cfg!(windows),
            NATIVE_APPKIT_NSVIEW => cfg!(target_os = "macos"),
            NATIVE_DX12_SWAPCHAIN_PANEL => cfg!(windows),
            _ => false,
        };
        if !supported {
            return Err(ERR_INVALID_ARGUMENT);
        }
        Ok(Self { kind, handle })
    }

    /// A composition target presents through the XAML compositor instead of a window.
    pub fn is_composition(&self) -> bool {
        self.kind == NATIVE_DX12_SWAPCHAIN_PANEL
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerVideoInfo {
    pub playing: u32,
    pub is_file: u32,
    pub position_hns: i64,
    pub duration_hns: i64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerSourceStatus {
    pub connected: u32,
    pub has_video: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct VideoCaptureInfo {
    pub id: [u8; 512],
    pub name: [u8; 256],
}

impl Default for VideoCaptureInfo {
    fn default() -> Self {
        Self {
            id: [0; 512],
            name: [0; 256],
        }
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct VideoCaptureMode {
    pub width: u32,
    pub height: u32,
    pub fps_num: u32,
    pub fps_den: u32,
    pub format: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct MixerRebarInfo {
    pub available: u32,
    pub active: u32,
    pub uma: u32,
    pub gpu_upload_heaps: u32,
    pub bar_bytes: u64,
    pub vram_bytes: u64,
    pub adapter: [u8; 128],
}

impl Default for MixerRebarInfo {
    fn default() -> Self {
        Self {
            available: 0,
            active: 0,
            uma: 0,
            gpu_upload_heaps: 0,
            bar_bytes: 0,
            vram_bytes: 0,
            adapter: [0; 128],
        }
    }
}

/// The ABI intentionally consists of fixed-width plain data only.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Rect {
    pub x: f32,
    pub y: f32,
    pub width: f32,
    pub height: f32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct OverlayDesc {
    pub source_id: u64,
    pub rect: Rect,
    pub crop: Rect,
    pub opacity: f32,
    pub z: i32,
    pub audio_follow: u32,
    pub hidden: u32,
    pub label: *const std::ffi::c_char,
    pub layer_id: u64,
}

impl OverlayDesc {
    /// NaN and infinite geometry would reach GPU uniforms and clamp/range calls.
    pub fn is_finite(&self) -> bool {
        [
            self.rect.x,
            self.rect.y,
            self.rect.width,
            self.rect.height,
            self.crop.x,
            self.crop.y,
            self.crop.width,
            self.crop.height,
            self.opacity,
        ]
        .iter()
        .all(|value| value.is_finite())
    }
}

impl Default for OverlayDesc {
    fn default() -> Self {
        Self {
            source_id: 0,
            rect: Rect::default(),
            crop: Rect::default(),
            opacity: 0.0,
            z: 0,
            audio_follow: 0,
            hidden: 0,
            label: std::ptr::null(),
            layer_id: 0,
        }
    }
}

/// Host copies the UTF-8 string in `mixer_define_scene` and then nulls `label`.
/// Stored overlays never dereference this pointer.
unsafe impl Send for OverlayDesc {}
unsafe impl Sync for OverlayDesc {}

/// Arrival motion for a Scene state. Bezier handles are read only when `easing` is bezier.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct EivizMotion {
    pub duration_frames: u32,
    pub easing: u32,
    pub x1: f32,
    pub y1: f32,
    pub x2: f32,
    pub y2: f32,
    pub has_bezier: u32,
}

/// Scene camera. `x` and `y` are the center in scene coordinates, `zoom` is the magnification.
/// The identity view is `(0.5, 0.5, 1.0)`.
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct EivizSceneCamera {
    pub x: f32,
    pub y: f32,
    pub zoom: f32,
}

impl EivizSceneCamera {
    pub const IDENTITY: Self = Self {
        x: 0.5,
        y: 0.5,
        zoom: 1.0,
    };

    pub fn is_identity(self) -> bool {
        (self.x - 0.5).abs() < 1.0e-6
            && (self.y - 0.5).abs() < 1.0e-6
            && (self.zoom - 1.0).abs() < 1.0e-6
    }
}

impl Default for EivizSceneCamera {
    fn default() -> Self {
        Self::IDENTITY
    }
}

/// Rejects a camera the compositor would not draw. Values are never clamped.
pub fn validate_camera(camera: EivizSceneCamera) -> Result<(), &'static str> {
    let finite = camera.x.is_finite() && camera.y.is_finite() && camera.zoom.is_finite();
    if !finite {
        return Err("scene camera is not finite");
    }
    if !(1.0..=8.0).contains(&camera.zoom) {
        return Err("scene camera zoom is out of range");
    }
    let margin = 0.5 / camera.zoom;
    let inside =
        (margin..=1.0 - margin).contains(&camera.x) && (margin..=1.0 - margin).contains(&camera.y);
    if !inside {
        return Err("scene camera center is out of range");
    }
    Ok(())
}

/// One named Scene state. `layers` are full overlay descriptors keyed by `layer_id`.
/// `camera` is read only when `has_camera` is set.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct EivizSceneStateDesc {
    pub id: u64,
    pub layers: *const OverlayDesc,
    pub layer_count: u32,
    pub enter: EivizMotion,
    pub camera: EivizSceneCamera,
    pub has_camera: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct EivizSequenceStepDesc {
    pub state_id: u64,
    pub motion: EivizMotion,
    pub has_motion: u32,
    pub hold_frames: u32,
    /// Replay channel this step cues. Ignored when `replay_play_channel` is zero.
    pub replay_channel: u32,
    /// Non-zero when the step asks Replay to do something.
    pub replay_active: u32,
    /// Start playing as soon as the step is reached.
    pub replay_play: u32,
    /// Clip to cue; empty means the newest clip on the channel.
    pub replay_clip: *const u8,
    pub replay_clip_len: usize,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct EivizSceneSequenceDesc {
    pub id: u64,
    pub steps: *const EivizSequenceStepDesc,
    pub step_count: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct EivizReachedLayer {
    pub layer_id: u64,
    pub state_id: u64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct EivizActiveMove {
    pub move_id: u64,
    pub state_id: u64,
    pub sequence_id: u64,
    pub progress: f32,
    pub layer_count: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct EivizActiveSequence {
    pub sequence_id: u64,
    pub step_index: u32,
    pub reverse: u32,
    pub holding: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct UnitState {
    pub program_source: u64,
    pub preview_source: u64,
    pub mix: f32,
    pub transition_kind: u32,
    pub mv_slot_count: u32,
    pub mv_slots: [u64; MV_SLOT_MAX],
    pub transition_easing: u32,
    pub transition_direction: u32,
    pub keep_preview: u32,
    pub pad: u32,
    pub dip_r: f32,
    pub dip_g: f32,
    pub dip_b: f32,
    pub dip_a: f32,
    /// Report of the active mix incoming when it is not Preview. `0` means Preview.
    /// Auto/Cut arguments: `0` Preview, `u64::MAX` (`-1`) Program, otherwise a source id.
    pub incoming_source: u64,
    pub softness: f32,
    pub param: f32,
}

impl UnitState {
    pub fn mix_incoming(&self) -> u64 {
        if self.incoming_source != 0 {
            self.incoming_source
        } else {
            self.preview_source
        }
    }
}

#[derive(Clone, Debug)]
pub struct UnitSnap {
    pub id: u64,
    pub width: u32,
    pub height: u32,
    pub fps_num: u32,
    pub fps_den: u32,
    pub state: UnitState,
    pub mix_preview: u64,
    pub custom_wgsl: Option<String>,
    pub overlays: std::sync::Arc<[OverlayDesc]>,
}

impl UnitSnap {
    pub fn bare(id: u64, state: UnitState) -> Self {
        Self {
            id,
            width: 1920,
            height: 1080,
            fps_num: 60_000,
            fps_den: 1_001,
            state,
            mix_preview: 0,
            custom_wgsl: None,
            overlays: std::sync::Arc::from([]),
        }
    }
}

pub fn mixing_unit_source(unit_id: u64) -> u64 {
    MU_SOURCE_FLAG | (unit_id & MU_ID_MASK)
}

pub fn mixing_unit_preview(unit_id: u64) -> u64 {
    MU_SOURCE_FLAG | MU_BUS_PREVIEW | (unit_id & MU_ID_MASK)
}

pub fn mixing_unit_from_source(source_id: u64) -> Option<u64> {
    if source_id & MU_SOURCE_FLAG == 0 {
        None
    } else {
        Some(source_id & MU_ID_MASK)
    }
}

pub fn mixing_unit_bus(source_id: u64) -> u32 {
    if source_id & MU_BUS_PREVIEW != 0 {
        OUTPUT_PREVIEW
    } else {
        OUTPUT_PROGRAM
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct MixInputSpec {
    pub target_id: u64,
    pub source_kind: u32,
    pub delay: u32,
}

impl MixInputSpec {
    pub fn new(target_id: u64, source_kind: u32, delay: u32) -> Option<Self> {
        let source_kind = match source_kind {
            SRC_KIND_MU_PREVIEW | SRC_KIND_MU_PROGRAM | SRC_KIND_MU_MULTIVIEW => source_kind,
            _ => return None,
        };
        let target_id = resolve_output_source_id(source_kind, target_id);
        if target_id == 0 {
            return None;
        }
        Some(Self {
            target_id,
            source_kind,
            delay: delay.clamp(1, 8),
        })
    }

    /// Mixing Unit whose MU Bus this input plays. Session multiview has none.
    pub fn audio_unit(self) -> u64 {
        mixing_unit_from_source(self.target_id).unwrap_or(0)
    }

    pub fn is_session_multiview(self) -> bool {
        self.source_kind == SRC_KIND_MU_MULTIVIEW
    }

    pub fn unit_bus(self) -> Option<u32> {
        match self.source_kind {
            SRC_KIND_MU_PREVIEW => Some(OUTPUT_PREVIEW),
            SRC_KIND_MU_PROGRAM => Some(OUTPUT_PROGRAM),
            _ => None,
        }
    }
}

pub fn is_scene(source_id: u64) -> bool {
    source_id >= SCENE_BASE && source_id < MULTIVIEW_BASE
}

/// Scenes and multiview surfaces are both composed from layers into their own texture.
pub fn is_composed_surface(source_id: u64) -> bool {
    is_scene(source_id) || is_multiview(source_id)
}

pub fn is_multiview(source_id: u64) -> bool {
    source_id >= MULTIVIEW_BASE && source_id < LABEL_BASE
}

/// Hosts should pass GPU ids (`SCENE_BASE | id`, `MULTIVIEW_BASE | id`).
/// Older sessions sometimes stored the raw layout/scene number instead.
pub fn resolve_output_source_id(source_kind: u32, source_id: u64) -> u64 {
    if source_id == 0 {
        return 0;
    }
    match source_kind {
        SRC_KIND_MU_MULTIVIEW if source_id < MULTIVIEW_BASE => MULTIVIEW_BASE | source_id,
        SRC_KIND_SCENE if source_id < SCENE_BASE => SCENE_BASE | source_id,
        _ => source_id,
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct AudioPeak {
    pub source_id: u64,
    pub left: f32,
    pub right: f32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerStats {
    pub render_ms: f32,
    pub frame_budget_ms: f32,
    pub ram_bytes: u64,
    pub vram_bytes: u64,
    pub compose_vram_bytes: u64,
    pub delay_vram_bytes: u64,
    pub surface_lost: u64,
    /// Composed frames since start, and frames the present or the master tick
    /// dropped. Appended after the first layout: a host built against the smaller
    /// struct never reads them. The skip rate between two samples is what says
    /// "the show missed frames"; the raw render time can carry a vsync wait that
    /// every Fifo present pays even while things are healthy.
    pub frames_rendered: u64,
    pub frames_skipped: u64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SourceUsage {
    pub source_id: u64,
    pub width: u32,
    pub height: u32,
    pub ram_bytes: u64,
    pub vram_bytes: u64,
    pub gpu_pct: f32,
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::mem::{align_of, size_of};

    #[cfg(windows)]
    #[test]
    fn windows_accepts_both_window_and_composition_surfaces() {
        let hwnd = NativeSurface::parse(NATIVE_WIN32_HWND, 0x1234).expect("HWND surface");
        assert!(!hwnd.is_composition());

        let panel = NativeSurface::parse(NATIVE_DX12_SWAPCHAIN_PANEL, 0x5678)
            .expect("SwapChainPanel surface");
        assert!(panel.is_composition());
    }

    #[test]
    fn a_null_handle_is_rejected_for_every_surface_kind() {
        for kind in [
            NATIVE_WIN32_HWND,
            NATIVE_APPKIT_NSVIEW,
            NATIVE_DX12_SWAPCHAIN_PANEL,
        ] {
            assert_eq!(NativeSurface::parse(kind, 0), Err(ERR_INVALID_ARGUMENT));
        }
    }

    #[test]
    fn a_surface_kind_the_os_cannot_host_is_rejected() {
        // AppKit views are macOS-only and the composition panel is Windows-only, so at
        // least one of the two must be refused here whatever the build target is.
        let foreign = if cfg!(target_os = "macos") {
            NativeSurface::parse(NATIVE_DX12_SWAPCHAIN_PANEL, 0x1234)
        } else {
            NativeSurface::parse(NATIVE_APPKIT_NSVIEW, 0x1234)
        };
        assert_eq!(foreign, Err(ERR_INVALID_ARGUMENT));
        assert_eq!(NativeSurface::parse(999, 0x1234), Err(ERR_INVALID_ARGUMENT));
    }

    #[test]
    fn runtime_stats_are_fixed_width() {
        assert_eq!(size_of::<MixerRuntimeStats>(), 80);
        assert_eq!(align_of::<MixerRuntimeStats>(), 8);
        assert_eq!(size_of::<InputRuntimeStats>(), 24);
        assert_eq!(size_of::<OutputRuntimeStats>(), 32);
    }

    /// The hosts hand these structs over by fixed layout: Windows marshals the
    /// sequence step with explicit offsets and the macOS header declares it in C.
    /// Adding a field moves every offset after it, so this test is what tells the
    /// next change to update both hosts.
    #[test]
    fn the_animation_step_layout_the_hosts_use_is_pinned() {
        assert_eq!(size_of::<EivizMotion>(), 28);
        assert_eq!(size_of::<EivizSceneCamera>(), 12);
        assert_eq!(size_of::<EivizSceneStateDesc>(), 64);
        assert_eq!(size_of::<EivizSequenceStepDesc>(), 72);
        assert_eq!(align_of::<EivizSequenceStepDesc>(), 8);
        assert_eq!(std::mem::offset_of!(EivizSequenceStepDesc, state_id), 0);
        assert_eq!(std::mem::offset_of!(EivizSequenceStepDesc, motion), 8);
        assert_eq!(std::mem::offset_of!(EivizSequenceStepDesc, has_motion), 36);
        assert_eq!(std::mem::offset_of!(EivizSequenceStepDesc, hold_frames), 40);
        assert_eq!(
            std::mem::offset_of!(EivizSequenceStepDesc, replay_channel),
            44
        );
        assert_eq!(
            std::mem::offset_of!(EivizSequenceStepDesc, replay_active),
            48
        );
        assert_eq!(std::mem::offset_of!(EivizSequenceStepDesc, replay_play), 52);
        assert_eq!(std::mem::offset_of!(EivizSequenceStepDesc, replay_clip), 56);
        assert_eq!(
            std::mem::offset_of!(EivizSequenceStepDesc, replay_clip_len),
            64
        );
        assert_eq!(std::mem::offset_of!(EivizSceneStateDesc, has_camera), 60);
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct MixerRuntimeStats {
    pub uptime_ms: u64,
    pub render_skipped: u64,
    /// Frames composed since start. Its growth rate is the master frame rate.
    pub frames_rendered: u64,
    pub input_queue_dropped: u64,
    pub output_omt: u32,
    pub output_ndi: u32,
    pub output_decklink: u32,
    pub output_omt_subscribed: u32,
    pub output_ndi_connections: u32,
    /// 1 when a live RTMP send is behind the frame rate or the media clock.
    pub stream_slow: u32,
    pub stream_lag_ms: u32,
    /// Video frames written to the socket per second, times 1000.
    pub stream_fps_milli: u32,
    pub stream_target_fps_milli: u32,
    pub stream_dropped: u64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct InputRuntimeStats {
    pub source_id: u64,
    pub uptime_ms: u64,
    pub queue_dropped: u64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct OutputRuntimeStats {
    pub output_id: u64,
    pub transport: u32,
    pub uptime_ms: u64,
    pub connections: u32,
    pub enabled: u32,
}
