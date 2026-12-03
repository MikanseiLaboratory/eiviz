//! Canonical session document shared by every host.
//! JSON shape matches `host/SessionStore.cs` (camelCase, string enums, version 2).
//! On-disk files use the `eivz` Protobuf envelope in `file`.

pub mod default;
pub mod edit;
pub mod file;
pub mod migration;
pub mod mutate;
pub mod reconcile;
pub mod relink;
pub mod store;
#[macro_use]
mod string_enum;
pub mod replay;
pub mod validate;

pub use default::{dated_session_filename, dated_session_filename_now, default_document};
pub use file::{
    CONTAINER_VERSION, FORMAT_VERSION, HISTORY_LIMIT, HistoryMeta, MAGIC, atomic_write,
    decode_file, encode_file, export_document, extract_history, has_embedded_assets,
    import_exported_session, read_document, read_history, write_document, write_document_rev,
};
pub use relink::{media_file_missing, missing_media_message, relink_missing_media};
pub use validate::{ValidationError, validate, validate_for_apply};

use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Document {
    #[serde(default = "version_two")]
    pub version: i32,
    #[serde(default)]
    pub scene_presets: Vec<SceneLayoutPreset>,
    #[serde(default)]
    pub input_tags: Vec<String>,
    #[serde(default)]
    pub scene_tags: Vec<String>,
    /// Tag suggestions for replay clips, the same way inputs and scenes have
    /// their own catalog.
    #[serde(default)]
    pub replay_tags: Vec<String>,
    #[serde(default)]
    pub settings: SessionSettings,
    #[serde(default)]
    pub inputs: Vec<InputDto>,
    #[serde(default)]
    pub scenes: Vec<SceneDto>,
    #[serde(default)]
    pub units: Vec<UnitDto>,
    #[serde(default)]
    pub transitions: Vec<TransitionPreset>,
    #[serde(default)]
    pub overlays: Vec<OverlaySlot>,
    #[serde(default)]
    pub next_overlay_id: u64,
    #[serde(default)]
    pub stream_encoders: Vec<StreamEncoderDto>,
    #[serde(default)]
    pub outputs: Vec<OutputDto>,
    #[serde(default)]
    pub multiviews: Vec<MultiviewDto>,
    #[serde(default)]
    pub next_input_id: u64,
    #[serde(default)]
    pub next_scene_id: u64,
    #[serde(default)]
    pub next_unit_id: u64,
    #[serde(default)]
    pub next_output_id: u64,
    #[serde(default)]
    pub next_stream_encoder_id: u64,
    #[serde(default)]
    pub next_multiview_id: u64,
    #[serde(default)]
    pub selected_unit_id: u64,
    #[serde(default)]
    pub headphone: HeadphoneDto,
    #[serde(default)]
    pub headphone_copy_monitor: bool,
    /// 0 = off, 1 = Mixing Unit, 2 = Input.
    #[serde(default)]
    pub headphone_listen_kind: u32,
    #[serde(default)]
    pub headphone_listen_id: u64,
    /// Replay is opt-in: it is created only when the user adds a Replay input.
    #[serde(default)]
    pub replay: Option<replay::ReplayDto>,
}

fn version_two() -> i32 {
    2
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SessionSettings {
    #[serde(default = "fps_num")]
    pub master_fps_num: u32,
    #[serde(default = "fps_den")]
    pub master_fps_den: u32,
    #[serde(default = "width_1080")]
    pub default_width: u32,
    #[serde(default = "height_1080")]
    pub default_height: u32,
    #[serde(default = "theme_charcoal")]
    pub theme: String,
    #[serde(default = "one")]
    pub default_multiview_unit_id: u64,
    #[serde(default = "three")]
    pub frame_buffer_frames: u32,
    #[serde(default = "two")]
    pub default_present_interval: u32,
    /// Presentation interval for the replay deck's monitors. Zero follows
    /// `default_present_interval`.
    #[serde(default)]
    pub replay_present_interval: u32,
    #[serde(default)]
    pub flip_swapchain_limit: u32,
    #[serde(default)]
    pub internal_color_format: InternalColorFormat,
    #[serde(default = "default_true", deserialize_with = "de_bool_null_true")]
    pub rebar_optimization: bool,
    #[serde(default)]
    pub rebar_direct_sample: bool,
    #[serde(default)]
    pub renderer: Renderer,
    #[serde(default = "default_true", deserialize_with = "de_bool_null_true")]
    pub ndi_gpu_upload: bool,
    #[serde(default = "preview_color", deserialize_with = "de_preview_color")]
    pub preview_color: RgbColor,
    #[serde(default = "program_color", deserialize_with = "de_program_color")]
    pub program_color: RgbColor,
    #[serde(default = "inactive_color", deserialize_with = "de_inactive_color")]
    pub inactive_color: RgbColor,
    #[serde(default = "mv_label_size")]
    pub multiview_label_size: f32,
    #[serde(default)]
    pub multiview_label_unit: MvLabelUnit,
    #[serde(default)]
    pub multiview_label_anchor: MvLabelAnchor,
    #[serde(default)]
    pub last_session_path: Option<String>,
    #[serde(default = "default_true", deserialize_with = "de_bool_null_true")]
    pub vmix_api_enabled: bool,
    #[serde(default = "api_port")]
    pub vmix_api_port: u32,
    #[serde(default)]
    pub vmix_api_user: String,
    #[serde(default)]
    pub vmix_api_password: String,
    #[serde(default = "default_true", deserialize_with = "de_bool_null_true")]
    pub vmix_tcp_enabled: bool,
    #[serde(default = "default_true", deserialize_with = "de_bool_null_true")]
    pub native_api_enabled: bool,
    #[serde(default = "native_api_port")]
    pub native_api_port: u32,
}

impl Default for SessionSettings {
    fn default() -> Self {
        Self {
            master_fps_num: fps_num(),
            master_fps_den: fps_den(),
            default_width: width_1080(),
            default_height: height_1080(),
            theme: theme_charcoal(),
            default_multiview_unit_id: 1,
            frame_buffer_frames: 3,
            default_present_interval: 2,
            replay_present_interval: 0,
            flip_swapchain_limit: 0,
            internal_color_format: InternalColorFormat::Uyvy,
            renderer: Renderer::Auto,
            rebar_optimization: true,
            rebar_direct_sample: false,
            ndi_gpu_upload: true,
            preview_color: preview_color(),
            program_color: program_color(),
            inactive_color: inactive_color(),
            multiview_label_size: mv_label_size(),
            multiview_label_unit: MvLabelUnit::Px,
            multiview_label_anchor: MvLabelAnchor::Bottom,
            last_session_path: None,
            vmix_api_enabled: true,
            vmix_api_port: api_port(),
            vmix_api_user: String::new(),
            vmix_api_password: String::new(),
            vmix_tcp_enabled: true,
            native_api_enabled: true,
            native_api_port: native_api_port(),
        }
    }
}

#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
pub struct RgbColor {
    #[serde(default)]
    pub r: u8,
    #[serde(default)]
    pub g: u8,
    #[serde(default)]
    pub b: u8,
}

fn preview_color() -> RgbColor {
    RgbColor { r: 0, g: 255, b: 0 }
}

fn program_color() -> RgbColor {
    RgbColor { r: 255, g: 0, b: 0 }
}

fn de_preview_color<'de, D: serde::Deserializer<'de>>(
    deserializer: D,
) -> Result<RgbColor, D::Error> {
    Ok(Option::<RgbColor>::deserialize(deserializer)?.unwrap_or_else(preview_color))
}

fn de_program_color<'de, D: serde::Deserializer<'de>>(
    deserializer: D,
) -> Result<RgbColor, D::Error> {
    Ok(Option::<RgbColor>::deserialize(deserializer)?.unwrap_or_else(program_color))
}

fn inactive_color() -> RgbColor {
    RgbColor {
        r: 64,
        g: 64,
        b: 64,
    }
}

fn de_inactive_color<'de, D: serde::Deserializer<'de>>(
    deserializer: D,
) -> Result<RgbColor, D::Error> {
    Ok(Option::<RgbColor>::deserialize(deserializer)?.unwrap_or_else(inactive_color))
}

fn mv_label_size() -> f32 {
    18.0
}

session_string_enum! {
    #[derive(Default)]
    pub enum MvLabelUnit {
        #[default]
        Px,
        Percent,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum MvLabelAnchor {
        Top,
        #[default]
        Bottom,
    }
}

fn fps_num() -> u32 {
    60_000
}
fn fps_den() -> u32 {
    1_001
}
fn width_1080() -> u32 {
    1920
}
fn height_1080() -> u32 {
    1080
}
fn theme_charcoal() -> String {
    "Charcoal".into()
}
fn one() -> u64 {
    1
}
fn default_openh264() -> String {
    "OpenH264".into()
}
fn default_true() -> bool {
    true
}

fn de_bool_null_true<'de, D: serde::Deserializer<'de>>(deserializer: D) -> Result<bool, D::Error> {
    Ok(Option::<bool>::deserialize(deserializer)?.unwrap_or(true))
}

fn three() -> u32 {
    3
}

fn two() -> u32 {
    2
}

fn api_port() -> u32 {
    8088
}

fn native_api_port() -> u32 {
    9400
}

/// `unit` 0 is master frames. `unit` 1 is milliseconds, converted with the master rate.
pub fn duration_to_frames(value: u32, unit: u32, fps_num: u32, fps_den: u32) -> u32 {
    let value = value.max(1);
    if unit == 1 {
        let fps = if fps_den == 0 {
            60.0
        } else {
            f64::from(fps_num) / f64::from(fps_den)
        };
        let fps = if fps <= 0.0 { 60.0 } else { fps };
        ((f64::from(value) * fps) / 1000.0).round().max(1.0) as u32
    } else {
        value
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct BezierHandles {
    pub x1: f32,
    pub y1: f32,
    pub x2: f32,
    pub y2: f32,
}

impl BezierHandles {
    pub fn as_array(self) -> [f32; 4] {
        [self.x1, self.y1, self.x2, self.y2]
    }

    pub fn x_in_range(self) -> bool {
        (0.0..=1.0).contains(&self.x1) && (0.0..=1.0).contains(&self.x2)
    }
}

pub(crate) fn clamp_size(size: f32) -> f32 {
    if !size.is_finite() {
        return 18.0;
    }
    size.clamp(1.0, 200.0)
}

session_string_enum! {
    #[derive(Default)]
    pub enum Renderer {
        #[default]
        Auto,
        Dx12,
        Vulkan,
        Metal,
    }
}

impl Renderer {
    pub fn to_abi(self) -> u32 {
        match self {
            Self::Auto => 0,
            Self::Dx12 => 1,
            Self::Vulkan => 2,
            Self::Metal => 3,
        }
    }

    /// ABI for `mixer_create_with_backend` on this OS.
    pub fn create_abi(self) -> u32 {
        if !self.os_supported() {
            return 0;
        }
        self.to_abi()
    }

    pub fn parse_name(raw: &str) -> Option<Self> {
        match normalize_renderer_name(raw).as_str() {
            "auto" => Some(Self::Auto),
            "dx12" | "d3d12" | "direct3d12" => Some(Self::Dx12),
            "vulkan" => Some(Self::Vulkan),
            "metal" => Some(Self::Metal),
            _ => Self::from_str_loose(raw),
        }
    }

    pub fn os_supported(self) -> bool {
        #[cfg(windows)]
        {
            !matches!(self, Self::Metal)
        }
        #[cfg(target_os = "macos")]
        {
            matches!(self, Self::Auto | Self::Metal)
        }
        #[cfg(target_os = "linux")]
        {
            matches!(self, Self::Auto | Self::Vulkan)
        }
        #[cfg(not(any(windows, target_os = "macos", target_os = "linux")))]
        {
            matches!(self, Self::Auto)
        }
    }

    pub fn unsupported_os_message(self) -> Option<String> {
        if self.os_supported() {
            return None;
        }
        Some(format!(
            "renderer {} is not available on this OS",
            self.as_str()
        ))
    }
}

fn normalize_renderer_name(raw: &str) -> String {
    raw.trim().replace(['-', '_'], "").to_ascii_lowercase()
}

session_string_enum! {
    #[derive(Default)]
    pub enum InternalColorFormat {
        #[default]
        Uyvy,
        Bgra,
    }
}

session_string_enum! {
    pub enum InputKind {
        Color,
        Bars,
        Black,
        Still,
        Video,
        OMT,
        NDI,
        UVC,
        Desktop,
        Mix,
        Audio,
        DeckLink,
        Replay,
    }
}

impl InputKind {
    pub fn has_video(self) -> bool {
        !matches!(self, InputKind::Audio)
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum MixSource {
        MuPreview,
        #[default]
        MuProgram,
        SessionMultiview,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum BandwidthSave {
        AlwaysLow,
        NotOnProgram,
        #[default]
        NotOnPreviewOrProgram,
        AlwaysFull,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum OmtQuality {
        #[default]
        Default,
        Low,
        Medium,
        High,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum NdiQualityPolicy {
        Program,            // full only on PGM
        #[default]
        ProgramPreview,     // full on PGM or PVW (default)
        AlwaysFull,
        AlwaysReduced,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum OutputTransport {
        #[default]
        Omt,
        Ndi,
        DeckLink,
        Rtmp,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum OutputSourceKind {
        Scene,
        MuPreview,
        #[default]
        MuProgram,
        Multiview,
        Input,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum MvSlotKind {
        #[default]
        None,
        Input,
        Scene,
        MuPreview,
        MuProgram,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum MultiviewTemplate {
        #[default]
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
        Grid4x4,
    }
}

impl MultiviewTemplate {
    pub fn tile_count(self) -> usize {
        match self {
            Self::PreviewProgram2 | Self::Grid2x2 => 4,
            Self::Quad4TopLeft
            | Self::Quad4TopRight
            | Self::Quad4BottomLeft
            | Self::Quad4BottomRight => 7,
            Self::Large5TopLeft
            | Self::Large5TopRight
            | Self::Large5BottomLeft
            | Self::Large5BottomRight => 6,
            Self::Grid3x3 => 9,
            Self::Grid4x4 => 16,
            _ => 10,
        }
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum AudioDeviceKind {
        #[default]
        None,
        Wasapi,
        Asio,
        CoreAudio,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum AudioLinkMode {
        #[default]
        Follow,
        Independent,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum AudioCaptureMode {
        #[default]
        Mic,
        EndpointLoopback,
        ProcessLoopback,
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct InputDto {
    pub id: u64,
    #[serde(default)]
    pub guid: String,
    #[serde(default)]
    pub name: String,
    pub kind: InputKind,
    pub path_or_address: Option<String>,
    #[serde(default)]
    pub color_r: f32,
    #[serde(default)]
    pub color_g: f32,
    #[serde(default)]
    pub color_b: f32,
    #[serde(default)]
    pub scroll: bool,
    #[serde(default)]
    pub tone_hz: f32,
    #[serde(default = "tone_level")]
    pub tone_level_dbfs: f32,
    #[serde(default)]
    pub audio_units: Vec<u64>,
    #[serde(default = "one_f32")]
    pub gain: f32,
    #[serde(default)]
    pub mute: bool,
    #[serde(default)]
    pub use_gpu: bool,
    #[serde(default = "one_u32")]
    pub frame_buffer_frames: u32,
    #[serde(default)]
    pub bandwidth_save: BandwidthSave,
    #[serde(default)]
    pub keep_full_on_multiview: bool,
    #[serde(default)]
    pub omt_quality: OmtQuality,
    /// Decode OMT video on the GPU bit-identically to the CPU decoder.
    ///
    /// Only meaningful with [`Self::use_gpu`]. The default fast GPU path drops
    /// high-frequency coefficients; this trades a larger upload for pixels that
    /// match the CPU decoder byte for byte.
    #[serde(default)]
    pub omt_decode_exact: bool,
    #[serde(default)]
    pub ndi_quality_policy: NdiQualityPolicy,
    #[serde(default = "default_true")]
    pub video_loop: bool,
    #[serde(default)]
    pub video_play_when: VideoPlayWhen,
    #[serde(default)]
    pub video_restart_when: VideoTriggerWhen,
    #[serde(default)]
    pub video_pause_when: VideoTriggerWhen,
    #[serde(default)]
    pub capture_width: u32,
    #[serde(default)]
    pub capture_height: u32,
    #[serde(default)]
    pub capture_fps_num: u32,
    #[serde(default)]
    pub capture_fps_den: u32,
    /// Draw the OS cursor in a desktop capture. Ignored by other kinds.
    #[serde(default = "default_true")]
    pub desktop_cursor: bool,
    #[serde(default)]
    pub tags: Vec<String>,
    #[serde(default)]
    pub mix_source: MixSource,
    #[serde(default)]
    pub mix_target_id: u64,
    #[serde(default)]
    pub audio_capture_mode: AudioCaptureMode,
    #[serde(default)]
    pub audio_device_kind: AudioDeviceKind,
    #[serde(default)]
    pub audio_device_id: String,
    #[serde(default)]
    pub audio_map_left: i32,
    #[serde(default = "audio_map_right")]
    pub audio_map_right: i32,
    #[serde(default)]
    pub audio_process_exe: String,
    #[serde(default)]
    pub audio_process_aumid: String,
    /// DeckLink display mode id. The device id is `path_or_address`.
    #[serde(default)]
    pub decklink_mode: String,
    /// Decoder choice for video files and UVC cameras. Ignored by other kinds.
    #[serde(default)]
    pub decode_path: DecodePath,
}

// Which decoder an input may use for video files and cameras. `Auto` keeps the best
// path the OS offers; `Accelerated` requires the GPU path (VideoToolbox on macOS,
// Media Foundation on Windows); `Cpu` keeps the frames on the CPU; the Windows-only
// kinds name a path explicitly and behave like `Accelerated` on macOS.
session_string_enum! {
    #[derive(Default)]
    pub enum DecodePath {
        #[default]
        Auto,
        Accelerated,
        Cpu,
        MediaFoundation,
        VulkanVideo,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum VideoPlayWhen {
        #[default]
        Never,
        OnActive,
        OnPreview,
        Always,
    }
}

session_string_enum! {
    #[derive(Default)]
    pub enum VideoTriggerWhen {
        #[default]
        Never,
        OnActive,
        OnDeactivated,
        OnPreview,
    }
}

fn one_u32() -> u32 {
    1
}
fn one_f32() -> f32 {
    1.0
}
fn half_f32() -> f32 {
    0.5
}
fn tone_level() -> f32 {
    -20.0
}
fn audio_map_right() -> i32 {
    1
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SceneLayer {
    pub input_id: u64,
    #[serde(default)]
    pub x: f32,
    #[serde(default)]
    pub y: f32,
    #[serde(default = "one_f32")]
    pub width: f32,
    #[serde(default = "one_f32")]
    pub height: f32,
    #[serde(default = "one_f32")]
    pub opacity: f32,
    #[serde(default)]
    pub z: i32,
    #[serde(default = "true_bool")]
    pub audio_follow: bool,
    #[serde(default)]
    pub locked: bool,
    #[serde(default = "true_bool")]
    pub size_linked: bool,
    #[serde(default)]
    pub crop_x: f32,
    #[serde(default)]
    pub crop_y: f32,
    #[serde(default = "one_f32")]
    pub crop_width: f32,
    #[serde(default = "one_f32")]
    pub crop_height: f32,
    #[serde(default)]
    pub hidden: bool,
    /// Stable within one Scene. `0` is assigned by [`Document::canonicalize`].
    #[serde(default)]
    pub layer_id: u64,
}

fn true_bool() -> bool {
    true
}

/// Scene camera. `x` and `y` are the center in scene coordinates and `zoom` is the magnification.
#[derive(Debug, Clone, Copy, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SceneCamera {
    #[serde(default = "half_f32")]
    pub x: f32,
    #[serde(default = "half_f32")]
    pub y: f32,
    #[serde(default = "one_f32")]
    pub zoom: f32,
}

impl Default for SceneCamera {
    fn default() -> Self {
        Self {
            x: 0.5,
            y: 0.5,
            zoom: 1.0,
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SceneState {
    #[serde(default)]
    pub id: u64,
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub layers: Vec<LayerKey>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub camera: Option<SceneCamera>,
    #[serde(default = "default_motion")]
    pub enter: Motion,
}

#[derive(Debug, Clone, Copy, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Motion {
    #[serde(default = "fifteen")]
    pub duration_frames: u32,
    #[serde(default)]
    pub easing: u32,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub bezier: Option<BezierHandles>,
}

fn default_motion() -> Motion {
    Motion {
        duration_frames: fifteen(),
        easing: 0,
        bezier: None,
    }
}

impl Default for Motion {
    fn default() -> Self {
        default_motion()
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct LayerKey {
    #[serde(default)]
    pub layer_id: u64,
    #[serde(default = "default_geom")]
    pub geom: SceneLayerGeom,
}

fn default_geom() -> SceneLayerGeom {
    SceneLayerGeom {
        x: 0.0,
        y: 0.0,
        width: 1.0,
        height: 1.0,
        opacity: 1.0,
        z: 0,
        crop_x: 0.0,
        crop_y: 0.0,
        crop_width: 1.0,
        crop_height: 1.0,
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SceneSequence {
    #[serde(default)]
    pub id: u64,
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub steps: Vec<SequenceStep>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SequenceStep {
    #[serde(default)]
    pub state_id: u64,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub motion: Option<Motion>,
    #[serde(default)]
    pub hold_frames: u32,
    /// Replay action fired when this step is reached, so an animation can cue a
    /// clip on its own timecode.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub replay: Option<SequenceReplayAction>,
}

/// What an animation step does to Replay.
#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SequenceReplayAction {
    /// Replay channel to cue.
    pub channel: u32,
    /// Clip to cue. Empty means the newest clip on the channel's playlist.
    #[serde(default, skip_serializing_if = "String::is_empty")]
    pub clip_uid: String,
    /// Start playing as soon as the step is reached.
    #[serde(default)]
    pub play: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SceneDto {
    pub id: u64,
    #[serde(default)]
    pub guid: String,
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub layers: Vec<SceneLayer>,
    #[serde(default)]
    pub tags: Vec<String>,
    #[serde(default)]
    pub preview_collapsed: bool,
    #[serde(default)]
    pub camera: SceneCamera,
    #[serde(default)]
    pub states: Vec<SceneState>,
    #[serde(default)]
    pub sequences: Vec<SceneSequence>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SceneLayoutPreset {
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub layers: Vec<SceneLayerGeom>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SceneLayerGeom {
    #[serde(default)]
    pub x: f32,
    #[serde(default)]
    pub y: f32,
    #[serde(default = "one_f32")]
    pub width: f32,
    #[serde(default = "one_f32")]
    pub height: f32,
    #[serde(default = "one_f32")]
    pub opacity: f32,
    #[serde(default)]
    pub z: i32,
    #[serde(default)]
    pub crop_x: f32,
    #[serde(default)]
    pub crop_y: f32,
    #[serde(default = "one_f32")]
    pub crop_width: f32,
    #[serde(default = "one_f32")]
    pub crop_height: f32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct TransitionPreset {
    #[serde(default = "fade")]
    pub kind: u32,
    #[serde(default = "thirty")]
    pub duration_value: u32,
    #[serde(default)]
    pub duration_unit: u32,
    #[serde(default = "true_bool")]
    pub swap: bool,
    #[serde(default = "true_bool")]
    pub keep_preview: bool,
    #[serde(default)]
    pub easing: u32,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub bezier: Option<BezierHandles>,
    #[serde(default)]
    pub direction: u32,
    #[serde(default)]
    pub dip_r: f32,
    #[serde(default)]
    pub dip_g: f32,
    #[serde(default)]
    pub dip_b: f32,
    #[serde(default = "one_f32")]
    pub dip_a: f32,
    #[serde(default = "softness_default")]
    pub softness: f32,
    #[serde(default)]
    pub param: f32,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub custom_wgsl: Option<String>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub label: Option<String>,
}

fn fade() -> u32 {
    1
}
fn thirty() -> u32 {
    30
}
fn softness_default() -> f32 {
    0.02
}

pub fn transition_label(kind: u32) -> &'static str {
    match kind {
        0 => "Cut",
        2 => "Dip",
        3 => "Wipe",
        4 => "Slide",
        5 => "Push",
        6 => "Iris",
        7 => "Blinds",
        8 => "Zoom",
        9 => "Additive",
        10 => "Cube",
        11 => "CrossZoom",
        12 => "FlyRotate",
        13 => "BarnDoor",
        14 => "Clock",
        15 => "LoRez",
        16 => "MetaMix",
        17 => "Tile",
        18 => "Flip",
        19 => "Glitch",
        20 => "Swirl",
        21 => "LumaMorph",
        22 => "Parts",
        23 => "Static",
        24 => "Shift RGB",
        25 => "Displace",
        26 => "Ripple",
        27 => "GridDissolve",
        28 => "CubeZoom",
        29 => "PageCurl",
        30 => "Kaleidoscope",
        31 => "Polar",
        32 => "FilmBurn",
        33 => "ZoomBlur",
        34 => "MultiTask",
        35 => "Heart",
        36 => "Diamond",
        37 => "Star",
        38 => "RollerDoor",
        39 => "PixelSort",
        40 => "Datamosh",
        41 => "VisualDissolve",
        42 => "OpticalFlow",
        43 => "Bloom",
        50 => "Custom",
        100 => "Stinger",
        _ => "Fade",
    }
}

impl Default for TransitionPreset {
    fn default() -> Self {
        Self {
            kind: 1,
            duration_value: 30,
            duration_unit: 0,
            swap: true,
            keep_preview: true,
            easing: 0,
            bezier: None,
            direction: 0,
            dip_r: 0.0,
            dip_g: 0.0,
            dip_b: 0.0,
            dip_a: 1.0,
            softness: 0.02,
            param: 0.0,
            custom_wgsl: None,
            label: None,
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct OverlaySlot {
    #[serde(default)]
    pub id: u64,
    #[serde(default)]
    pub scene_gpu_id: u64,
    #[serde(default = "overlay_x")]
    pub x: f32,
    #[serde(default = "overlay_y")]
    pub y: f32,
    #[serde(default = "overlay_w")]
    pub width: f32,
    #[serde(default = "overlay_h")]
    pub height: f32,
    #[serde(default = "one_f32")]
    pub opacity: f32,
    #[serde(default)]
    pub z: i32,
    #[serde(default = "fade")]
    pub transition_kind: u32,
    #[serde(default = "fifteen")]
    pub duration_value: u32,
    #[serde(default)]
    pub duration_unit: u32,
    #[serde(default)]
    pub easing: u32,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub bezier: Option<BezierHandles>,
    #[serde(default = "true_bool")]
    pub audio_follow: bool,
    #[serde(default)]
    pub source_kind: u32,
    #[serde(default)]
    pub locked: bool,
    #[serde(default)]
    pub hidden: bool,
    #[serde(default = "true_bool")]
    pub size_linked: bool,
    #[serde(default)]
    pub crop_x: f32,
    #[serde(default)]
    pub crop_y: f32,
    #[serde(default = "one_f32")]
    pub crop_width: f32,
    #[serde(default = "one_f32")]
    pub crop_height: f32,
}

impl Default for OverlaySlot {
    fn default() -> Self {
        Self {
            id: 0,
            scene_gpu_id: 0,
            x: overlay_x(),
            y: overlay_y(),
            width: overlay_w(),
            height: overlay_h(),
            opacity: 1.0,
            z: 0,
            transition_kind: fade(),
            duration_value: fifteen(),
            duration_unit: 0,
            easing: 0,
            bezier: None,
            audio_follow: true,
            source_kind: 0,
            locked: false,
            hidden: false,
            size_linked: true,
            crop_x: 0.0,
            crop_y: 0.0,
            crop_width: 1.0,
            crop_height: 1.0,
        }
    }
}

fn fifteen() -> u32 {
    15
}

fn assign_layer_ids(scene: &mut SceneDto) {
    let mut next = scene
        .layers
        .iter()
        .map(|layer| layer.layer_id)
        .max()
        .unwrap_or(0);
    let mut seen = std::collections::HashSet::new();
    for layer in &mut scene.layers {
        if layer.crop_width <= 0.0 {
            layer.crop_width = 1.0;
        }
        if layer.crop_height <= 0.0 {
            layer.crop_height = 1.0;
        }
        if layer.layer_id == 0 || !seen.insert(layer.layer_id) {
            next += 1;
            layer.layer_id = next;
            seen.insert(layer.layer_id);
        }
    }
}

fn overlay_x() -> f32 {
    0.62
}
fn overlay_y() -> f32 {
    0.08
}
fn overlay_w() -> f32 {
    0.32
}
fn overlay_h() -> f32 {
    0.32
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct MvSlot {
    #[serde(default)]
    pub kind: MvSlotKind,
    #[serde(default)]
    pub source_id: u64,
    #[serde(default = "default_true")]
    pub label_follow: bool,
    #[serde(default)]
    pub label: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct UnitDto {
    pub id: u64,
    #[serde(default)]
    pub name: String,
    #[serde(default = "width_1080")]
    pub width: u32,
    #[serde(default = "height_1080")]
    pub height: u32,
    #[serde(default = "fps_num")]
    pub fps_num: u32,
    #[serde(default = "fps_den")]
    pub fps_den: u32,
    #[serde(default)]
    pub overlays_on_air: Vec<u64>,
    #[serde(default)]
    pub audio: MuBusDto,
    #[serde(default)]
    pub audio_link: AudioLinkMode,
    #[serde(default)]
    pub switcher_scene_filter: SwitcherSceneFilter,
    #[serde(default)]
    pub switcher_scene_ids: Vec<u64>,
    #[serde(default)]
    pub always_on_top: bool,
    #[serde(default)]
    pub preview_scene_id: u64,
    #[serde(default)]
    pub program_scene_id: u64,
}

session_string_enum! {
    #[derive(Default)]
    pub enum SwitcherSceneFilter {
        #[default]
        All,
        Include,
        Exclude,
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct OutputDto {
    pub id: u64,
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub transport: OutputTransport,
    #[serde(default)]
    pub source_kind: OutputSourceKind,
    #[serde(default)]
    pub source_id: u64,
    #[serde(default = "one")]
    pub unit_id: u64,
    #[serde(default)]
    pub use_gpu: bool,
    #[serde(default = "default_true")]
    pub enabled: bool,
    #[serde(default)]
    pub audio_unit_id: u64,
    #[serde(default = "default_true")]
    pub skip_encode_when_no_receivers: bool,
    /// 0 follows the Mixing Unit (or session master) width.
    #[serde(default)]
    pub width: u32,
    /// 0 follows the Mixing Unit (or session master) height.
    #[serde(default)]
    pub height: u32,
    /// 0 follows the Mixing Unit (or session master) frame rate.
    #[serde(default)]
    pub fps_num: u32,
    #[serde(default)]
    pub fps_den: u32,
    #[serde(default)]
    pub decklink_device: String,
    #[serde(default)]
    pub decklink_mode: String,
    #[serde(default)]
    pub decklink_external_key: bool,
    #[serde(default)]
    pub rtmp_url: String,
    /// Name in the process secret table. The stream key itself is not stored.
    #[serde(default)]
    pub rtmp_secret_ref: String,
    /// Encode profile shared by this destination. `0` when the row is not RTMP.
    #[serde(default)]
    pub stream_encoder_id: u64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct StreamEncoderDto {
    pub id: u64,
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub source_kind: OutputSourceKind,
    #[serde(default)]
    pub source_id: u64,
    #[serde(default = "one")]
    pub unit_id: u64,
    #[serde(default)]
    pub audio_unit_id: u64,
    #[serde(default)]
    pub width: u32,
    #[serde(default)]
    pub height: u32,
    #[serde(default)]
    pub fps_num: u32,
    #[serde(default)]
    pub fps_den: u32,
    #[serde(default)]
    pub video_bitrate: u32,
    #[serde(default)]
    pub audio_bitrate: u32,
    #[serde(default)]
    pub keyint: u32,
    #[serde(default)]
    pub video_only: bool,
    /// `0` asks the encoder to pick a thread count from the CPU.
    #[serde(default)]
    pub encoder_threads: u32,
    /// `0` sends each packet immediately. Otherwise the sender holds this many
    /// milliseconds of encoded media, then releases it at 1x.
    #[serde(default)]
    pub buffer_ms: u32,
    /// `OpenH264` is linked everywhere; `VideoToolbox` on the macOS module;
    /// `MediaFoundation` on the Windows module. Empty is the same encoder as
    /// `OpenH264`.
    #[serde(default = "default_openh264")]
    pub encoder: String,
    /// Encoder device the operator picked, by the name the mixer reports.
    /// Empty uses the module's own order.
    #[serde(default)]
    pub encoder_device: String,
    /// `0` low, `1` medium, `2` high.
    #[serde(default)]
    pub complexity: u32,
    #[serde(default = "one_u32")]
    pub ref_frames: u32,
    #[serde(default)]
    pub cabac: bool,
    #[serde(default = "default_true")]
    pub deblock: bool,
    /// Still regions are skipped. On is usually cheaper than encoding them.
    #[serde(default = "default_true")]
    pub background_detection: bool,
    #[serde(default)]
    pub adaptive_quant: bool,
    #[serde(default)]
    pub scene_change: bool,
    /// Added on top of the measured video encode time.
    #[serde(default)]
    pub audio_delay_ms: u32,
    /// Folded in Settings > Streaming. Only the hosts read it.
    #[serde(default)]
    pub collapsed: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct MultiviewDto {
    pub id: u64,
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub preview_unit_id: u64,
    #[serde(default)]
    pub program_unit_id: u64,
    #[serde(default)]
    pub present_interval: u32,
    #[serde(default)]
    pub tiles: Vec<MvSlot>,
    #[serde(default)]
    pub template: MultiviewTemplate,
    #[serde(default = "default_true")]
    pub preview_label_follow: bool,
    #[serde(default)]
    pub preview_label: String,
    #[serde(default = "default_true")]
    pub program_label_follow: bool,
    #[serde(default)]
    pub program_label: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub label_anchor: Option<MvLabelAnchor>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub label_size: Option<f32>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub label_unit: Option<MvLabelUnit>,
    #[serde(default)]
    pub always_on_top: bool,
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct MuBusDto {
    #[serde(default)]
    pub device_kind: AudioDeviceKind,
    #[serde(default)]
    pub device_id: String,
    #[serde(default)]
    pub map_left: i32,
    #[serde(default = "one_i32")]
    pub map_right: i32,
    #[serde(default = "one_f32")]
    pub gain: f32,
    #[serde(default)]
    pub mute: bool,
}

impl Default for MuBusDto {
    fn default() -> Self {
        Self {
            device_kind: AudioDeviceKind::None,
            device_id: String::new(),
            map_left: 0,
            map_right: 1,
            gain: 1.0,
            mute: false,
        }
    }
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct HeadphoneDto {
    #[serde(default)]
    pub device_kind: AudioDeviceKind,
    #[serde(default)]
    pub device_id: String,
    #[serde(default)]
    pub map_left: i32,
    #[serde(default = "one_i32")]
    pub map_right: i32,
}

impl Default for HeadphoneDto {
    fn default() -> Self {
        Self {
            device_kind: AudioDeviceKind::None,
            device_id: String::new(),
            map_left: 0,
            map_right: 1,
        }
    }
}

fn one_i32() -> i32 {
    1
}

impl Document {
    pub fn canonicalize(self) -> Self {
        let mut doc = self;
        doc.version = 2;
        doc.settings.frame_buffer_frames = doc.settings.frame_buffer_frames.clamp(1, 8);
        if doc.settings.frame_buffer_frames == 0 {
            doc.settings.frame_buffer_frames = 3;
        }
        doc.settings.default_present_interval = doc.settings.default_present_interval.clamp(1, 8);
        // Zero follows the project interval. Any other value is a frame count.
        doc.settings.replay_present_interval = match doc.settings.replay_present_interval {
            0 => 0,
            frames => frames.clamp(1, 8),
        };
        doc.settings.flip_swapchain_limit = match doc.settings.flip_swapchain_limit {
            0 | 4 | 6 | 8 | 10 | 12 | 16 => doc.settings.flip_swapchain_limit,
            _ => 0,
        };
        if doc.settings.master_fps_num == 0 {
            doc.settings.master_fps_num = fps_num();
        }
        if doc.settings.master_fps_den == 0 {
            doc.settings.master_fps_den = fps_den();
        }
        if doc.settings.default_width == 0 {
            doc.settings.default_width = width_1080();
        }
        if doc.settings.default_height == 0 {
            doc.settings.default_height = height_1080();
        }
        if doc.settings.theme.is_empty() {
            doc.settings.theme = theme_charcoal();
        }
        if doc.settings.vmix_api_port == 0 || doc.settings.vmix_api_port > 65535 {
            doc.settings.vmix_api_port = api_port();
        }
        doc.settings.multiview_label_size = clamp_size(doc.settings.multiview_label_size);
        let listen_ok = match doc.headphone_listen_kind {
            1 => doc
                .units
                .iter()
                .any(|unit| unit.id == doc.headphone_listen_id),
            2 => doc
                .inputs
                .iter()
                .any(|input| input.id == doc.headphone_listen_id),
            _ => false,
        };
        if !listen_ok {
            doc.headphone_listen_kind = 0;
            doc.headphone_listen_id = 0;
        }
        // Replay counters are repaired from the ids the document already holds.
        // A host that wrote its own Replay JSON without the counters would otherwise
        // reuse id 1 for the next event.
        if let Some(replay) = doc.replay.as_mut() {
            replay.normalize();
        }
        for input in &mut doc.inputs {
            if input.kind == InputKind::Mix {
                input.audio_units.clear();
            }
            input.audio_units.sort_unstable();
            input.audio_units.dedup();
            if input.frame_buffer_frames == 0 {
                input.frame_buffer_frames = 1;
            }
            input.frame_buffer_frames = input.frame_buffer_frames.clamp(1, 8);
            if input.gain < 0.0 {
                input.gain = 1.0;
            }
            if input.kind != InputKind::Mix {
                input.mix_source = MixSource::MuProgram;
                input.mix_target_id = 0;
            }
        }
        for scene in &mut doc.scenes {
            assign_layer_ids(scene);
            let layer_ids: std::collections::HashSet<u64> =
                scene.layers.iter().map(|layer| layer.layer_id).collect();
            let mut next_state = scene.states.iter().map(|state| state.id).max().unwrap_or(0);
            let mut seen_states = std::collections::HashSet::new();
            for state in &mut scene.states {
                if state.id == 0 || !seen_states.insert(state.id) {
                    next_state += 1;
                    state.id = next_state;
                    seen_states.insert(state.id);
                }
                state.layers.retain(|key| layer_ids.contains(&key.layer_id));
                if state.enter.easing != 5 {
                    state.enter.bezier = None;
                }
                if state.enter.duration_frames == 0 {
                    state.enter.duration_frames = 1;
                }
            }
            let state_ids: std::collections::HashSet<u64> =
                scene.states.iter().map(|state| state.id).collect();
            let mut next_seq = scene.sequences.iter().map(|seq| seq.id).max().unwrap_or(0);
            let mut seen_seq = std::collections::HashSet::new();
            for seq in &mut scene.sequences {
                if seq.id == 0 || !seen_seq.insert(seq.id) {
                    next_seq += 1;
                    seq.id = next_seq;
                    seen_seq.insert(seq.id);
                }
                seq.steps.retain(|step| state_ids.contains(&step.state_id));
                for step in &mut seq.steps {
                    if let Some(motion) = step.motion.as_mut() {
                        if motion.easing != 5 {
                            motion.bezier = None;
                        }
                        if motion.duration_frames == 0 {
                            motion.duration_frames = 1;
                        }
                    }
                }
            }
        }
        if doc.transitions.is_empty() {
            doc.transitions = vec![
                TransitionPreset {
                    kind: 0,
                    duration_value: 1,
                    label: Some("Cut".into()),
                    ..TransitionPreset::default()
                },
                TransitionPreset {
                    kind: 1,
                    duration_value: 30,
                    label: Some("Fade".into()),
                    ..TransitionPreset::default()
                },
            ];
        } else {
            for preset in &mut doc.transitions {
                preset.label = Some(transition_label(preset.kind).into());
                if preset.duration_value == 0 {
                    preset.duration_value = 1;
                }
                if preset.easing != 5 {
                    preset.bezier = None;
                }
            }
        }
        let mut next_overlay = doc
            .overlays
            .iter()
            .map(|slot| slot.id)
            .max()
            .unwrap_or(0)
            .saturating_add(1)
            .max(doc.next_overlay_id.max(1));
        for overlay in &mut doc.overlays {
            if overlay.id == 0 {
                overlay.id = next_overlay;
                next_overlay += 1;
            }
            if overlay.crop_width <= 0.0 {
                overlay.crop_width = 1.0;
            }
            if overlay.crop_height <= 0.0 {
                overlay.crop_height = 1.0;
            }
            if overlay.easing != 5 {
                overlay.bezier = None;
            }
        }
        doc.next_overlay_id = next_overlay;
        let overlay_ids: std::collections::HashSet<u64> =
            doc.overlays.iter().map(|slot| slot.id).collect();
        for unit in &mut doc.units {
            if unit.width == 0 {
                unit.width = width_1080();
            }
            if unit.height == 0 {
                unit.height = height_1080();
            }
            if unit.fps_num == 0 {
                unit.fps_num = fps_num();
            }
            if unit.fps_den == 0 {
                unit.fps_den = fps_den();
            }
            if unit.audio.gain < 0.0 {
                unit.audio.gain = 1.0;
            }
            unit.overlays_on_air.retain(|id| overlay_ids.contains(id));
        }
        for output in &mut doc.outputs {
            if output.source_kind == OutputSourceKind::Multiview {
                output.audio_unit_id = 0;
            }
        }
        for layout in &mut doc.multiviews {
            if layout.present_interval > 0 {
                layout.present_interval = layout.present_interval.clamp(1, 8);
            }
            if let Some(size) = layout.label_size {
                layout.label_size = Some(clamp_size(size));
            }
            absorb_fixed_bus_panes(layout);
            let want = layout.template.tile_count();
            while layout.tiles.len() < want {
                layout.tiles.push(MvSlot {
                    kind: MvSlotKind::None,
                    source_id: 0,
                    label_follow: true,
                    label: String::new(),
                });
            }
            layout.tiles.truncate(want);
        }
        if doc.next_input_id == 0 {
            doc.next_input_id = doc.inputs.iter().map(|item| item.id).max().unwrap_or(9) + 1;
        }
        if doc.next_scene_id == 0 {
            doc.next_scene_id = doc.scenes.iter().map(|item| item.id).max().unwrap_or(0) + 1;
        }
        if doc.next_unit_id == 0 {
            doc.next_unit_id = doc.units.iter().map(|item| item.id).max().unwrap_or(0) + 1;
        }
        if doc.next_output_id == 0 {
            doc.next_output_id = doc.outputs.iter().map(|item| item.id).max().unwrap_or(99) + 1;
        }
        if doc.next_multiview_id == 0 {
            doc.next_multiview_id =
                doc.multiviews.iter().map(|item| item.id).max().unwrap_or(0) + 1;
        }
        if doc.selected_unit_id == 0 {
            doc.selected_unit_id = doc.units.first().map(|unit| unit.id).unwrap_or(1);
        }
        doc
    }
}

pub fn parse(bytes: &[u8]) -> Result<Document, String> {
    let text = std::str::from_utf8(bytes).map_err(|error| error.to_string())?;
    let doc: Document = serde_json::from_str(text).map_err(|error| error.to_string())?;
    if doc.version > 2 {
        return Err(format!("unsupported session version {}", doc.version));
    }
    Ok(doc.canonicalize())
}

pub fn to_vec(doc: &Document) -> Result<Vec<u8>, String> {
    let text = serde_json::to_string_pretty(doc).map_err(|error| error.to_string())?;
    Ok(text.into_bytes())
}

fn absorb_fixed_bus_panes(layout: &mut MultiviewDto) {
    let prv = layout.preview_unit_id.max(1);
    let pgm = layout.program_unit_id.max(1);
    let buses = [
        MvSlot {
            kind: MvSlotKind::MuPreview,
            source_id: prv,
            label_follow: layout.preview_label_follow,
            label: layout.preview_label.clone(),
        },
        MvSlot {
            kind: MvSlotKind::MuProgram,
            source_id: pgm,
            label_follow: layout.program_label_follow,
            label: layout.program_label.clone(),
        },
    ];
    match layout.template {
        MultiviewTemplate::PreviewProgram2 if layout.tiles.len() == 2 => {
            layout.tiles.splice(0..0, buses);
        }
        MultiviewTemplate::PreviewProgram8 | MultiviewTemplate::PreviewProgram8Left
            if layout.tiles.len() == 8 =>
        {
            layout.tiles.splice(0..0, buses);
        }
        MultiviewTemplate::PreviewProgram8Bottom | MultiviewTemplate::PreviewProgram8Right
            if layout.tiles.len() == 8 =>
        {
            layout.tiles.extend(buses);
        }
        _ => {}
    }
}

pub fn canonicalize_bytes(bytes: &[u8]) -> Result<Vec<u8>, String> {
    to_vec(&parse(bytes)?)
}

pub fn save_file(path: &str, bytes: &[u8]) -> Result<(), String> {
    write_document(path, &parse(bytes)?).map(|_| ())
}

pub fn export_file(path: &str, bytes: &[u8]) -> Result<(), String> {
    export_document(path, &parse(bytes)?)
}

pub fn stamp_live_scene_buses(doc: &mut Document, live: &crate::live::LiveState) {
    let stamps: Vec<(u64, u64, u64)> = doc
        .units
        .iter()
        .filter_map(|unit| {
            let state = live.units.get(&unit.id)?;
            Some((
                unit.id,
                scene_id_from_source(doc, state.preview_source),
                scene_id_from_source(doc, state.program_source),
            ))
        })
        .collect();
    for (id, preview, program) in stamps {
        if let Some(unit) = doc.units.iter_mut().find(|unit| unit.id == id) {
            if preview != 0 {
                unit.preview_scene_id = preview;
            }
            if program != 0 {
                unit.program_scene_id = program;
            }
        }
    }
}

fn scene_id_from_source(doc: &Document, source: u64) -> u64 {
    if source & crate::ids::SCENE_BASE != crate::ids::SCENE_BASE {
        return 0;
    }
    let id = source - crate::ids::SCENE_BASE;
    if doc.scenes.iter().any(|scene| scene.id == id) {
        id
    } else {
        0
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn null_replay_is_the_default() {
        let src = r#"{
  "version": 2,
  "settings": { "masterFpsNum": 60, "masterFpsDen": 1 },
  "inputs": [{ "id": 2, "name": "SMPTE Bars", "kind": "Bars" }],
  "scenes": [{ "id": 1, "name": "Scene 1", "layers": [] }],
  "units": [{ "id": 1, "name": "Mixing Unit 1" }],
  "replay": null
}"#;
        let doc = parse(src.as_bytes()).expect("null replay");
        assert!(doc.replay.is_none());
    }

    #[test]
    fn windows_shaped_json_is_stable() {
        let src = r#"{
  "version": 2,
  "settings": { "masterFpsNum": 60000, "masterFpsDen": 1001 },
  "inputs": [{ "id": 2, "name": "SMPTE Bars", "kind": "Bars" }],
  "scenes": [{ "id": 1, "name": "Scene 1", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] }],
  "units": [{ "id": 1, "name": "Mixing Unit 1", "audioLink": "Follow", "audio": { "deviceKind": "Wasapi", "mapRight": 1 } }],
  "outputs": [{ "id": 100, "name": "eiviz-pgm", "transport": "Omt", "sourceKind": "MuProgram", "useGpu": true, "audioUnitId": 1 }],
  "nextInputId": 10,
  "nextSceneId": 2,
  "nextUnitId": 2,
  "nextOutputId": 101,
  "selectedUnitId": 1
}"#;
        let a = canonicalize_bytes(src.as_bytes()).expect("parse");
        let b = canonicalize_bytes(&a).expect("again");
        assert_eq!(a, b);
        let doc = parse(src.as_bytes()).unwrap();
        assert!(doc.replay.is_none());
        assert_eq!(doc.inputs[0].kind, InputKind::Bars);
        assert_eq!(doc.outputs[0].audio_unit_id, 1);
        assert!(doc.outputs[0].skip_encode_when_no_receivers);
        assert_eq!(doc.units[0].audio.device_kind, AudioDeviceKind::Wasapi);
        assert_eq!(doc.transitions.len(), 2);
        assert!(doc.settings.rebar_optimization);
        assert_eq!(doc.settings.renderer, Renderer::Auto);
        assert!(!doc.settings.rebar_direct_sample);
        assert!(doc.settings.ndi_gpu_upload);
        assert_eq!(doc.settings.preview_color, RgbColor { r: 0, g: 255, b: 0 });
        assert_eq!(doc.settings.program_color, RgbColor { r: 255, g: 0, b: 0 });
        assert_eq!(
            doc.settings.inactive_color,
            RgbColor {
                r: 64,
                g: 64,
                b: 64
            }
        );
        assert!(doc.input_tags.is_empty());
        assert!(doc.scene_tags.is_empty());
        assert!(doc.inputs[0].tags.is_empty());
        assert!(doc.scenes[0].tags.is_empty());
        assert!(!doc.scenes[0].preview_collapsed);
        assert_eq!(doc.units[0].switcher_scene_filter, SwitcherSceneFilter::All);
        assert!(doc.units[0].switcher_scene_ids.is_empty());
        assert!(!doc.units[0].always_on_top);
    }

    #[test]
    fn renderer_vulkan_roundtrip() {
        let src = r#"{
  "version": 2,
  "settings": { "renderer": "Vulkan" }
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.settings.renderer, Renderer::Vulkan);
        assert_eq!(Renderer::Vulkan.to_abi(), 2);
        let bytes = canonicalize_bytes(src.as_bytes()).expect("canonicalize");
        let again = parse(&bytes).unwrap();
        assert_eq!(again.settings.renderer, Renderer::Vulkan);
        let text = String::from_utf8(bytes).unwrap();
        assert!(
            text.contains("\"renderer\": \"Vulkan\"") || text.contains("\"renderer\":\"Vulkan\"")
        );
    }

    #[test]
    fn renderer_parse_name_accepts_cli_aliases() {
        assert_eq!(Renderer::parse_name("vulkan"), Some(Renderer::Vulkan));
        assert_eq!(Renderer::parse_name("DX12"), Some(Renderer::Dx12));
        assert_eq!(Renderer::parse_name("direct3d-12"), Some(Renderer::Dx12));
        assert_eq!(Renderer::parse_name("nope"), None);
        #[cfg(windows)]
        {
            assert!(Renderer::Dx12.os_supported());
            assert!(Renderer::Vulkan.os_supported());
            assert!(!Renderer::Metal.os_supported());
        }
        #[cfg(target_os = "macos")]
        {
            assert!(Renderer::Metal.os_supported());
            assert!(!Renderer::Vulkan.os_supported());
        }
        #[cfg(target_os = "linux")]
        {
            assert!(Renderer::Vulkan.os_supported());
            assert!(!Renderer::Dx12.os_supported());
        }
    }

    #[test]
    fn renderer_create_abi_keeps_same_os_choice() {
        assert_eq!(Renderer::Auto.create_abi(), 0);
        #[cfg(windows)]
        {
            assert_eq!(Renderer::Dx12.create_abi(), 1);
            assert_eq!(Renderer::Vulkan.create_abi(), 2);
            assert_eq!(Renderer::Metal.create_abi(), 0);
        }
        #[cfg(target_os = "macos")]
        {
            assert_eq!(Renderer::Metal.create_abi(), 3);
            assert_eq!(Renderer::Dx12.create_abi(), 0);
            assert_eq!(Renderer::Vulkan.create_abi(), 0);
        }
        #[cfg(target_os = "linux")]
        {
            assert_eq!(Renderer::Vulkan.create_abi(), 2);
            assert_eq!(Renderer::Dx12.create_abi(), 0);
            assert_eq!(Renderer::Metal.create_abi(), 0);
        }
    }

    #[test]
    fn explicit_output_audio_none_is_kept() {
        let src = r#"{
  "version": 2,
  "outputs": [{ "id": 100, "name": "eiviz-pgm", "transport": "Omt", "audioUnitId": 0 }]
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.outputs[0].audio_unit_id, 0);
    }

    #[test]
    fn skip_encode_when_no_receivers_false_roundtrip() {
        let src = r#"{
  "version": 2,
  "outputs": [{ "id": 100, "name": "eiviz-pgm", "transport": "Omt", "skipEncodeWhenNoReceivers": false }]
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert!(!doc.outputs[0].skip_encode_when_no_receivers);
        let bytes = canonicalize_bytes(src.as_bytes()).expect("canonicalize");
        let again = parse(&bytes).unwrap();
        assert!(!again.outputs[0].skip_encode_when_no_receivers);
    }

    #[test]
    fn multiview_output_audio_is_forced_silent() {
        let src = r#"{
  "version": 2,
  "outputs": [{ "id": 100, "name": "eiviz-mv", "transport": "Omt", "sourceKind": "Multiview", "audioUnitId": 1 }]
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.outputs[0].audio_unit_id, 0);
    }

    #[test]
    fn tags_and_preview_collapsed_roundtrip() {
        let src = r#"{
  "version": 2,
  "inputTags": ["Cameras", "VTR"],
  "sceneTags": ["Open"],
  "inputs": [{ "id": 10, "name": "Cam 1", "kind": "NDI", "tags": ["Cameras"] }],
  "scenes": [{ "id": 1, "name": "Scene 1", "tags": ["Open"], "previewCollapsed": true }]
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.input_tags, vec!["Cameras", "VTR"]);
        assert_eq!(doc.scene_tags, vec!["Open"]);
        assert_eq!(doc.inputs[0].tags, vec!["Cameras"]);
        assert_eq!(doc.scenes[0].tags, vec!["Open"]);
        assert!(doc.scenes[0].preview_collapsed);
        let text = String::from_utf8(to_vec(&doc).unwrap()).unwrap();
        let again = parse(text.as_bytes()).unwrap();
        assert_eq!(again.input_tags, vec!["Cameras", "VTR"]);
        assert_eq!(again.scene_tags, vec!["Open"]);
        assert_eq!(again.inputs[0].tags, vec!["Cameras"]);
        assert_eq!(again.scenes[0].tags, vec!["Open"]);
        assert!(again.scenes[0].preview_collapsed);
    }

    #[test]
    fn stream_encoder_collapsed_roundtrip() {
        let src = r#"{
  "version": 2,
  "streamEncoders": [{ "id": 1, "name": "Encode 1", "collapsed": true }, { "id": 2, "name": "Encode 2" }]
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert!(doc.stream_encoders[0].collapsed);
        assert!(!doc.stream_encoders[1].collapsed);
        let text = String::from_utf8(to_vec(&doc).unwrap()).unwrap();
        let again = parse(text.as_bytes()).unwrap();
        assert!(again.stream_encoders[0].collapsed);
        assert!(!again.stream_encoders[1].collapsed);
    }

    #[test]
    fn mix_input_roundtrip_and_legacy_defaults() {
        let legacy = r#"{
  "version": 2,
  "inputs": [{ "id": 2, "name": "SMPTE Bars", "kind": "Bars" }]
}"#;
        let doc = parse(legacy.as_bytes()).unwrap();
        assert_eq!(doc.inputs[0].mix_source, MixSource::MuProgram);
        assert_eq!(doc.inputs[0].mix_target_id, 0);
        assert!(doc.inputs[0].audio_units.is_empty());

        let src = r#"{
  "version": 2,
  "inputs": [{
    "id": 20,
    "name": "MU1 PGM",
    "kind": "Mix",
    "mixSource": "MuPreview",
    "mixTargetId": 1,
    "audioUnits": [1],
    "frameBufferFrames": 4
  }]
}"#;
        let mix = parse(src.as_bytes()).unwrap();
        assert_eq!(mix.inputs[0].kind, InputKind::Mix);
        assert_eq!(mix.inputs[0].mix_source, MixSource::MuPreview);
        assert_eq!(mix.inputs[0].mix_target_id, 1);
        assert_eq!(mix.inputs[0].frame_buffer_frames, 4);
        assert!(mix.inputs[0].audio_units.is_empty());
        let text = String::from_utf8(to_vec(&mix).unwrap()).unwrap();
        let again = parse(text.as_bytes()).unwrap();
        assert_eq!(again.inputs[0].kind, InputKind::Mix);
        assert_eq!(again.inputs[0].mix_source, MixSource::MuPreview);
        assert_eq!(again.inputs[0].mix_target_id, 1);
        assert_eq!(again.inputs[0].frame_buffer_frames, 4);
        assert!(again.inputs[0].audio_units.is_empty());
    }

    #[test]
    fn switcher_scene_filter_defaults_and_roundtrip() {
        let missing = r#"{
  "version": 2,
  "units": [{ "id": 1, "name": "Mixing Unit 1" }]
}"#;
        let doc = parse(missing.as_bytes()).unwrap();
        assert_eq!(doc.units[0].switcher_scene_filter, SwitcherSceneFilter::All);
        assert!(doc.units[0].switcher_scene_ids.is_empty());

        let src = r#"{
  "version": 2,
  "units": [{
    "id": 1,
    "name": "Mixing Unit 1",
    "switcherSceneFilter": "Exclude",
    "switcherSceneIds": [3, 5]
  }]
}"#;
        let filtered = parse(src.as_bytes()).unwrap();
        assert_eq!(
            filtered.units[0].switcher_scene_filter,
            SwitcherSceneFilter::Exclude
        );
        assert_eq!(filtered.units[0].switcher_scene_ids, vec![3, 5]);
        let text = String::from_utf8(to_vec(&filtered).unwrap()).unwrap();
        let again = parse(text.as_bytes()).unwrap();
        assert_eq!(
            again.units[0].switcher_scene_filter,
            SwitcherSceneFilter::Exclude
        );
        assert_eq!(again.units[0].switcher_scene_ids, vec![3, 5]);
    }

    #[test]
    fn preview_program_colors_roundtrip() {
        let src = r#"{
  "version": 2,
  "settings": {
    "previewColor": { "r": 10, "g": 20, "b": 30 },
    "programColor": { "r": 40, "g": 50, "b": 60 }
  }
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(
            doc.settings.preview_color,
            RgbColor {
                r: 10,
                g: 20,
                b: 30
            }
        );
        assert_eq!(
            doc.settings.program_color,
            RgbColor {
                r: 40,
                g: 50,
                b: 60
            }
        );
        let text = String::from_utf8(to_vec(&doc).unwrap()).unwrap();
        let again = parse(text.as_bytes()).unwrap();
        assert_eq!(
            again.settings.preview_color,
            RgbColor {
                r: 10,
                g: 20,
                b: 30
            }
        );
        assert_eq!(
            again.settings.program_color,
            RgbColor {
                r: 40,
                g: 50,
                b: 60
            }
        );
        assert_eq!(
            again.settings.inactive_color,
            RgbColor {
                r: 64,
                g: 64,
                b: 64
            }
        );
        assert_eq!(again.settings.multiview_label_size, 18.0);
        assert_eq!(again.settings.multiview_label_unit, MvLabelUnit::Px);
        assert_eq!(again.settings.multiview_label_anchor, MvLabelAnchor::Bottom);
    }

    #[test]
    fn mv_label_size_roundtrip() {
        let src = r#"{
  "version": 2,
  "settings": { "multiviewLabelSize": 4, "multiviewLabelUnit": "Percent", "multiviewLabelAnchor": "Top" }
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.settings.multiview_label_size, 4.0);
        assert_eq!(doc.settings.multiview_label_unit, MvLabelUnit::Percent);
        assert_eq!(doc.settings.multiview_label_anchor, MvLabelAnchor::Top);
    }

    #[test]
    fn inactive_color_and_mv_labels_roundtrip() {
        let src = r#"{
  "version": 2,
  "settings": {
    "inactiveColor": { "r": 8, "g": 9, "b": 10 }
  },
  "multiviews": [{
    "id": 1,
    "name": "MV",
    "previewLabelFollow": false,
    "previewLabel": "PRV custom",
    "programLabelFollow": true,
    "tiles": [{ "kind": "Scene", "sourceId": 1, "labelFollow": false, "label": "Cam 1" }]
  }]
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.settings.inactive_color, RgbColor { r: 8, g: 9, b: 10 });
        assert!(!doc.multiviews[0].preview_label_follow);
        assert_eq!(doc.multiviews[0].preview_label, "PRV custom");
        assert!(doc.multiviews[0].program_label_follow);
        assert!(!doc.multiviews[0].tiles[0].label_follow);
        assert_eq!(doc.multiviews[0].tiles[0].label, "Cam 1");
        assert_eq!(
            doc.multiviews[0].template,
            MultiviewTemplate::PreviewProgram8
        );
        assert_eq!(doc.multiviews[0].label_anchor, None);
        assert_eq!(doc.multiviews[0].label_size, None);
        assert_eq!(doc.multiviews[0].label_unit, None);
        assert!(!doc.multiviews[0].always_on_top);
    }

    #[test]
    fn mv_per_layout_fields_roundtrip() {
        let src = r#"{
  "version": 2,
  "multiviews": [{
    "id": 1,
    "name": "MV",
    "labelAnchor": "Top",
    "labelSize": 6,
    "labelUnit": "Percent",
    "alwaysOnTop": false
  }]
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.multiviews[0].label_anchor, Some(MvLabelAnchor::Top));
        assert_eq!(doc.multiviews[0].label_size, Some(6.0));
        assert_eq!(doc.multiviews[0].label_unit, Some(MvLabelUnit::Percent));
        assert!(!doc.multiviews[0].always_on_top);
        let text = String::from_utf8(to_vec(&doc).unwrap()).unwrap();
        let again = parse(text.as_bytes()).unwrap();
        assert_eq!(again.multiviews[0].label_anchor, Some(MvLabelAnchor::Top));
        assert_eq!(again.multiviews[0].label_size, Some(6.0));
        assert_eq!(again.multiviews[0].label_unit, Some(MvLabelUnit::Percent));
        assert!(!again.multiviews[0].always_on_top);
    }

    #[test]
    fn multiview_template_canonicalize_tile_count() {
        let src = r#"{
  "version": 2,
  "multiviews": [{ "id": 1, "name": "MV", "template": "Grid4x4", "tiles": [] }]
}"#;
        let text = String::from_utf8(canonicalize_bytes(src.as_bytes()).unwrap()).unwrap();
        let doc = parse(text.as_bytes()).unwrap();
        assert_eq!(doc.multiviews[0].template, MultiviewTemplate::Grid4x4);
        assert_eq!(doc.multiviews[0].tiles.len(), 16);
    }

    #[test]
    fn multiview_aspect_templates_tile_counts() {
        assert_eq!(MultiviewTemplate::PreviewProgram8Left.tile_count(), 10);
        assert_eq!(MultiviewTemplate::PreviewProgram2.tile_count(), 4);
        assert_eq!(MultiviewTemplate::Quad4TopLeft.tile_count(), 7);
        assert_eq!(MultiviewTemplate::Large5TopLeft.tile_count(), 6);
    }

    #[test]
    fn multiview_absorbs_fixed_bus_panes() {
        let src = r#"{
  "version": 2,
  "multiviews": [{
    "id": 1,
    "name": "MV",
    "template": "PreviewProgram8",
    "previewUnitId": 2,
    "programUnitId": 3,
    "tiles": [
      { "kind": "Input", "sourceId": 2 },
      { "kind": "Input", "sourceId": 3 },
      { "kind": "None" },
      { "kind": "None" },
      { "kind": "None" },
      { "kind": "None" },
      { "kind": "None" },
      { "kind": "None" }
    ]
  }]
}"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.multiviews[0].tiles.len(), 10);
        assert_eq!(doc.multiviews[0].tiles[0].kind, MvSlotKind::MuPreview);
        assert_eq!(doc.multiviews[0].tiles[0].source_id, 2);
        assert_eq!(doc.multiviews[0].tiles[1].kind, MvSlotKind::MuProgram);
        assert_eq!(doc.multiviews[0].tiles[1].source_id, 3);
        assert_eq!(doc.multiviews[0].tiles[2].kind, MvSlotKind::Input);
        assert_eq!(doc.multiviews[0].tiles[2].source_id, 2);
    }

    #[test]
    fn core_audio_enum_roundtrips() {
        let src =
            r#"{ "version": 2, "units": [{ "id": 1, "audio": { "deviceKind": "CoreAudio" } }] }"#;
        let doc = parse(src.as_bytes()).unwrap();
        assert_eq!(doc.units[0].audio.device_kind, AudioDeviceKind::CoreAudio);
        let text = String::from_utf8(to_vec(&doc).unwrap()).unwrap();
        assert!(text.contains("\"CoreAudio\""));
    }

    #[test]
    fn version_two_transition_roundtrips() {
        let src = r#"{
  "version": 2,
  "units": [{ "id": 1, "name": "MU" }],
  "transitions": [{
    "kind": 2,
    "durationValue": 12,
    "durationUnit": 1,
    "swap": true,
    "keepPreview": true,
    "easing": 3,
    "direction": 1,
    "dipR": 0.1,
    "dipG": 0.2,
    "dipB": 0.3,
    "dipA": 1.0
  }]
}"#;
        let doc = parse(src.as_bytes()).unwrap().canonicalize();
        assert_eq!(doc.version, 2);
        assert_eq!(doc.transitions[0].kind, 2);
        assert_eq!(doc.transitions[0].duration_value, 12);
        assert_eq!(doc.transitions[0].duration_unit, 1);
        assert!(doc.transitions[0].keep_preview);
        assert_eq!(doc.transitions[0].easing, 3);
        assert!((doc.transitions[0].dip_g - 0.2).abs() < f32::EPSILON);
    }

    #[test]
    fn stamp_keeps_stored_buses_when_live_is_not_a_scene() {
        let src = r#"{
          "version": 2,
          "inputs": [{ "id": 2, "name": "Bars", "kind": "Bars" }],
          "scenes": [
            { "id": 1, "name": "Scene 1", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] },
            { "id": 2, "name": "Scene 2", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] }
          ],
          "units": [{ "id": 1, "name": "MU 1", "previewSceneId": 2, "programSceneId": 1 }]
        }"#;
        let mut doc = parse(src.as_bytes()).unwrap();
        let mut live = crate::live::LiveState::default();
        live.units.insert(
            1,
            crate::live::UnitLiveState {
                preview_source: 2,
                program_source: 2,
                ..Default::default()
            },
        );
        stamp_live_scene_buses(&mut doc, &live);
        assert_eq!(doc.units[0].preview_scene_id, 2);
        assert_eq!(doc.units[0].program_scene_id, 1);
        live.units.insert(
            1,
            crate::live::UnitLiveState {
                preview_source: crate::ids::scene_gpu_id(1),
                program_source: crate::ids::scene_gpu_id(2),
                ..Default::default()
            },
        );
        stamp_live_scene_buses(&mut doc, &live);
        assert_eq!(doc.units[0].preview_scene_id, 1);
        assert_eq!(doc.units[0].program_scene_id, 2);
    }
}
