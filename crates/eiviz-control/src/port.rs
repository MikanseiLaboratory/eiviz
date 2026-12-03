use crate::error::ControlResult;
use crate::live::{LiveState, UnitLiveState};

/// GPU/OS mixer surface owned by `eiviz_mixer`. Control never talks to wgpu.
pub trait MixerPort: Send {
    fn ping(&self) -> u32 {
        0x4549_5649
    }

    fn create(
        &mut self,
        fps_num: u32,
        fps_den: u32,
        renderer: crate::session::Renderer,
    ) -> ControlResult<()>;
    fn destroy(&mut self) -> ControlResult<()>;
    fn is_ready(&self) -> bool;

    fn create_unit(&mut self, id: u64, width: u32, height: u32) -> ControlResult<()>;
    fn destroy_unit(&mut self, id: u64) -> ControlResult<()>;
    fn configure_unit(
        &mut self,
        id: u64,
        width: u32,
        height: u32,
        fps_num: u32,
        fps_den: u32,
    ) -> ControlResult<()>;

    fn define_scene(&mut self, spec: SceneApply) -> ControlResult<()>;
    fn define_scene_anim(&mut self, spec: SceneAnimApply) -> ControlResult<()>;
    fn destroy_scene(&mut self, id: u64) -> ControlResult<()>;
    fn scene_go_to(&mut self, scene_gpu_id: u64, state_id: u64) -> ControlResult<()>;
    fn scene_sequence(&mut self, scene_gpu_id: u64, sequence_id: u64, op: u32)
    -> ControlResult<()>;

    fn define_generator(&mut self, spec: GeneratorApply) -> ControlResult<()>;
    fn define_mix_input(&mut self, spec: MixInputApply) -> ControlResult<()>;
    fn load_still(&mut self, id: u64, path: &str) -> ControlResult<()>;
    fn video_start(&mut self, spec: VideoStartApply) -> ControlResult<()>;
    fn desktop_start(&mut self, spec: DesktopStartApply) -> ControlResult<()> {
        let _ = spec;
        Err(crate::error::ControlError::io(
            "Desktop capture is not available",
        ))
    }
    fn omt_connect(&mut self, spec: LiveConnectApply) -> ControlResult<()>;
    fn ndi_connect(&mut self, spec: LiveConnectApply) -> ControlResult<()>;
    fn audio_capture_start(&mut self, spec: AudioCaptureApply) -> ControlResult<()>;
    fn destroy_source(&mut self, id: u64) -> ControlResult<()>;
    fn set_live_save(&mut self, id: u64, mode: u32, flags: u32) -> ControlResult<()>;
    fn set_omt_quality(&mut self, id: u64, quality: u32) -> ControlResult<()>;

    fn output_add(&mut self, spec: OutputApply) -> ControlResult<()>;
    fn output_remove(&mut self, id: u64) -> ControlResult<()>;
    fn stream_encoder_add(&mut self, spec: StreamEncoderApply) -> ControlResult<()>;
    /// Encoder devices for the given kind code, as the module's JSON array.
    fn stream_encoder_devices(&mut self, kind: u32) -> ControlResult<String>;
    fn stream_encoder_remove(&mut self, id: u64) -> ControlResult<()>;
    fn stream_destination_add(&mut self, spec: StreamDestinationApply) -> ControlResult<()>;
    fn stream_destination_remove(&mut self, encoder_id: u64, id: u64) -> ControlResult<()>;

    fn audio_set_unit_device(&mut self, spec: UnitAudioApply) -> ControlResult<()>;
    fn audio_set_headphone_device(&mut self, spec: HeadphoneApply) -> ControlResult<()>;
    fn audio_set_input(
        &mut self,
        id: u64,
        units: &[u64],
        gain: f32,
        mute: bool,
    ) -> ControlResult<()>;
    fn audio_set_bus_gain(&mut self, id: u64, gain: f32, mute: bool) -> ControlResult<()>;
    fn audio_set_unit_link(&mut self, unit_id: u64, mode: u32) -> ControlResult<()>;
    fn audio_set_headphone_copy_monitor(&mut self, enabled: bool) -> ControlResult<()>;
    fn audio_set_headphone_listen(&mut self, _kind: u32, _id: u64) -> ControlResult<()> {
        Ok(())
    }

    fn set_frame_buffer(&mut self, frames: u32) -> ControlResult<()>;
    fn set_master_fps(&mut self, fps_num: u32, fps_den: u32) -> ControlResult<()>;
    fn set_rebar_optimization(&mut self, enabled: bool) -> ControlResult<()>;
    fn set_ndi_gpu_upload(&mut self, enabled: bool) -> ControlResult<()>;
    fn set_bus_colors(
        &mut self,
        preview: [u8; 3],
        program: [u8; 3],
        inactive: [u8; 3],
    ) -> ControlResult<()>;
    fn set_mv_label(
        &mut self,
        scene_id: u64,
        size: f32,
        percent: bool,
        top: bool,
    ) -> ControlResult<()>;
    fn bind_multiview(
        &mut self,
        scene_id: u64,
        preview_unit: u64,
        program_unit: u64,
    ) -> ControlResult<()>;

    fn unit_cut(&mut self, unit_id: u64, swap: bool, incoming: u64) -> ControlResult<()>;
    fn unit_auto(&mut self, spec: AutoApply) -> ControlResult<()>;
    fn unit_set_preview(&mut self, unit_id: u64, scene_gpu_id: u64) -> ControlResult<()>;
    fn unit_set_mix(&mut self, unit_id: u64, mix: f32) -> ControlResult<()>;
    fn unit_set_state(
        &mut self,
        unit_id: u64,
        program: u64,
        preview: u64,
        mix: f32,
    ) -> ControlResult<()>;
    fn overlay_auto(&mut self, spec: OverlayAutoApply) -> ControlResult<()> {
        let _ = spec;
        Ok(())
    }
    fn set_unit_overlays(&mut self, unit_id: u64, layers: &[OverlayLayer]) -> ControlResult<()> {
        let _ = (unit_id, layers);
        Ok(())
    }
    fn unit_live(&self, unit_id: u64) -> ControlResult<UnitLiveState>;
    fn live_state(&self) -> ControlResult<LiveState>;

    fn video_set_playing(&mut self, id: u64, playing: bool) -> ControlResult<()>;
    fn video_set_loop(&mut self, id: u64, looping: bool) -> ControlResult<()>;
    fn video_seek(&mut self, id: u64, position_hns: i64) -> ControlResult<()>;

    fn snapshot(&mut self, unit_id: u64, kind: u32, path: &str) -> ControlResult<()>;
    fn publish_session(&mut self, document: &crate::session::Document) -> ControlResult<()> {
        let _ = document;
        Ok(())
    }
    fn configure_vmix_api(
        &mut self,
        http_enabled: bool,
        tcp_enabled: bool,
        port: u32,
        user: &str,
        pass: &str,
    ) -> ControlResult<()>;
    fn configure_native_api(&mut self, enabled: bool, port: u32) -> ControlResult<()>;
    fn discover_omt(&self) -> ControlResult<String> {
        Ok(String::new())
    }
    fn discover_ndi(&self) -> ControlResult<String> {
        Ok(String::new())
    }
    fn discover_uvc(&self) -> ControlResult<String> {
        Ok("[]".into())
    }
    fn discover_uvc_modes(&self, device_id: &str) -> ControlResult<String> {
        let _ = device_id;
        Ok("[]".into())
    }
    fn discover_desktop(&self) -> ControlResult<String> {
        Ok("[]".into())
    }
    fn discover_audio(&self) -> ControlResult<String> {
        Ok("[]".into())
    }
    fn capabilities(&self) -> crate::query::Capabilities {
        crate::query::Capabilities::default()
    }
    fn decklink_connect(&mut self, spec: LiveConnectApply) -> ControlResult<()> {
        let _ = spec;
        Err(crate::error::ControlError::io(
            "DeckLink is not linked in this build",
        ))
    }

    fn replay_configure(&mut self, _json: &str) -> ControlResult<()> {
        Ok(())
    }

    fn replay_record(&mut self, _on: bool) -> ControlResult<()> {
        Ok(())
    }

    fn replay_mark_in(&mut self) -> ControlResult<u64> {
        Ok(0)
    }

    /// The recording the recorder has open, and when it started (ms since the epoch).
    /// Zero when nothing has been recorded.
    fn replay_recording(&mut self) -> ControlResult<(String, u64)> {
        Ok((String::new(), 0))
    }

    fn replay_close_mark(&mut self) -> ControlResult<(String, u64, u64)> {
        Err(crate::error::ControlError::unavailable(
            "replay mark is not open",
        ))
    }

    fn replay_cue(
        &mut self,
        _channel: u32,
        _angle_id: u32,
        _in_frame: u64,
        _out_frame: u64,
        _recording_uuid: &str,
    ) -> ControlResult<()> {
        Ok(())
    }

    fn replay_transport(
        &mut self,
        _channel: u32,
        _playing: bool,
        _speed_milli: i32,
        _seek_frame: i64,
    ) -> ControlResult<()> {
        Ok(())
    }

    fn replay_jump_to_now(&mut self, _channel: u32) -> ControlResult<()> {
        Ok(())
    }

    /// Turns looping on or off for a channel's playlist. A transport that reaches the
    /// end of the list either parks there or goes round again.
    fn replay_set_looping(&mut self, _channel: u32, _looping: bool) -> ControlResult<()> {
        Ok(())
    }

    /// Moves the retention protection boundary of one recording. The session
    /// works out which frame a clip or a protected event still holds; the mixer
    /// carries it to that recording's store, which then refuses to reclaim
    /// anything before it. A mixer without a store for the recording accepts
    /// the call and moves nothing.
    fn replay_set_protect_from(&mut self, _recording: &str, _frame: u64) -> ControlResult<()> {
        Ok(())
    }

    fn replay_state_json(&self) -> String {
        "{}".into()
    }

    /// Concrete impls forward to `reconcile::apply_one` so the large match is
    /// monomorphized per port type instead of taking `&mut dyn MixerPort`.
    fn apply_reconcile(
        &mut self,
        next: &crate::session::Document,
        op: &crate::session::reconcile::ReconcileOp,
        statuses: &mut Vec<crate::live::ResourceStatus>,
    ) -> ControlResult<()>;
}

#[derive(Debug, Clone, PartialEq)]
pub struct OverlayLayer {
    pub source_id: u64,
    pub x: f32,
    pub y: f32,
    pub width: f32,
    pub height: f32,
    pub crop_x: f32,
    pub crop_y: f32,
    pub crop_width: f32,
    pub crop_height: f32,
    pub opacity: f32,
    pub z: i32,
    pub audio_follow: bool,
    pub hidden: bool,
    pub label: String,
    pub layer_id: u64,
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub struct CameraApply {
    pub x: f32,
    pub y: f32,
    pub zoom: f32,
}

impl Default for CameraApply {
    fn default() -> Self {
        Self {
            x: 0.5,
            y: 0.5,
            zoom: 1.0,
        }
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct SceneApply {
    pub id: u64,
    pub width: u32,
    pub height: u32,
    pub layers: Vec<OverlayLayer>,
    pub camera: CameraApply,
}

#[derive(Debug, Clone, PartialEq)]
pub struct MotionApply {
    pub duration_frames: u32,
    pub easing: u32,
    pub bezier: Option<[f32; 4]>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct StateApply {
    pub id: u64,
    pub layers: Vec<OverlayLayer>,
    pub camera: Option<CameraApply>,
    pub enter: MotionApply,
}

#[derive(Debug, Clone, PartialEq)]
pub struct StepApply {
    pub state_id: u64,
    pub motion: Option<MotionApply>,
    pub hold_frames: u32,
    /// Replay cue this step fires when it is reached.
    pub replay: Option<ReplayActionApply>,
}

/// What an animation step asks Replay to do.
#[derive(Debug, Clone, PartialEq)]
pub struct ReplayActionApply {
    pub channel: u32,
    /// Empty means the newest clip on the channel.
    pub clip_uid: String,
    pub play: bool,
}

#[derive(Debug, Clone, PartialEq)]
pub struct SequenceApply {
    pub id: u64,
    pub steps: Vec<StepApply>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct SceneAnimApply {
    pub id: u64,
    pub states: Vec<StateApply>,
    pub sequences: Vec<SequenceApply>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct GeneratorApply {
    pub id: u64,
    pub bars: bool,
    pub r: f32,
    pub g: f32,
    pub b: f32,
    pub scroll: bool,
    pub tone_hz: f32,
    pub tone_level_dbfs: f32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct MixInputApply {
    pub id: u64,
    pub target_id: u64,
    pub source_kind: u32,
    pub delay: u32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct VideoStartApply {
    pub id: u64,
    pub path: String,
    pub capture: bool,
    /// Decoder choice; `Auto` keeps the current behaviour.
    pub decode_path: crate::session::DecodePath,
    pub loop_playback: bool,
    pub playing: bool,
    pub width: u32,
    pub height: u32,
    pub fps_num: u32,
    pub fps_den: u32,
    pub frame_buffer_frames: u32,
    pub position_hns: i64,
}

#[derive(Debug, Clone, PartialEq)]
pub struct DesktopStartApply {
    pub id: u64,
    /// `display:<index>` or `window:<HWND>`.
    pub target: String,
    pub cursor: bool,
    pub fps_num: u32,
    pub fps_den: u32,
    pub frame_buffer_frames: u32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct AudioCaptureApply {
    pub id: u64,
    pub kind: u32,
    pub device_id: String,
    pub mode: u32,
    pub map_left: i32,
    pub map_right: i32,
    pub process_exe: String,
    pub process_aumid: String,
}

#[derive(Debug, Clone, PartialEq)]
pub struct LiveConnectApply {
    pub id: u64,
    pub address: String,
    pub use_gpu: bool,
    /// Decode OMT video bit-identically to the CPU decoder (GPU path only).
    pub omt_decode_exact: bool,
    pub frame_buffer_frames: u32,
    pub quality_or_policy: u32,
    pub ndi_quality_policy: u32,
    pub save_mode: u32,
    pub keep_full_on_multiview: bool,
    /// DeckLink display mode. Empty for OMT and NDI.
    pub mode: String,
}

#[derive(Debug, Clone, PartialEq)]
pub struct OutputApply {
    pub id: u64,
    pub transport: u32,
    pub name: String,
    pub source_kind: u32,
    pub source_id: u64,
    pub unit_id: u64,
    pub use_gpu: bool,
    pub audio_unit_id: u64,
    pub skip_encode_when_no_receivers: bool,
    pub width: u32,
    pub height: u32,
    pub fps_num: u32,
    pub fps_den: u32,
    /// JSON extras for DeckLink. Empty for OMT and NDI.
    pub config: String,
}

#[derive(Debug, Clone, PartialEq)]
pub struct StreamEncoderApply {
    pub id: u64,
    pub source_kind: u32,
    pub source_id: u64,
    pub unit_id: u64,
    pub audio_unit_id: u64,
    pub width: u32,
    pub height: u32,
    pub fps_num: u32,
    pub fps_den: u32,
    pub video_bitrate: u32,
    pub audio_bitrate: u32,
    pub keyint: u32,
    pub video_only: bool,
    /// `0` means automatic.
    pub encoder_threads: u32,
    /// `0` sends immediately.
    pub buffer_ms: u32,
    /// `0` is OpenH264, `1` is VideoToolbox, `2` is MediaFoundation.
    pub encoder: u32,
    /// Encoder device the operator picked, by the name
    /// `stream_encoder_devices` reported. Empty leaves the module's order.
    pub encoder_device: String,
    pub complexity: u32,
    pub ref_frames: u32,
    pub cabac: bool,
    pub deblock: bool,
    pub background_detection: bool,
    pub adaptive_quant: bool,
    pub scene_change: bool,
    pub audio_delay_ms: u32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct StreamDestinationApply {
    pub encoder_id: u64,
    pub id: u64,
    pub url: String,
    pub secret_ref: String,
}

#[derive(Debug, Clone, PartialEq)]
pub struct UnitAudioApply {
    pub unit_id: u64,
    pub device_kind: u32,
    pub device_id: String,
    pub map_left: i32,
    pub map_right: i32,
    pub gain: f32,
    pub mute: bool,
}

#[derive(Debug, Clone, PartialEq)]
pub struct HeadphoneApply {
    pub device_kind: u32,
    pub device_id: String,
    pub map_left: i32,
    pub map_right: i32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct AutoApply {
    pub unit_id: u64,
    pub kind: u32,
    pub duration_frames: u32,
    pub swap: bool,
    pub keep_preview: bool,
    pub easing: u32,
    pub bezier_x1: f32,
    pub bezier_y1: f32,
    pub bezier_x2: f32,
    pub bezier_y2: f32,
    pub direction: u32,
    pub dip_r: f32,
    pub dip_g: f32,
    pub dip_b: f32,
    pub dip_a: f32,
    pub incoming: u64,
    pub softness: f32,
    pub param: f32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct OverlayAutoApply {
    pub unit_id: u64,
    pub to_on: bool,
    pub duration_frames: u32,
    pub easing: u32,
    pub bezier_x1: f32,
    pub bezier_y1: f32,
    pub bezier_x2: f32,
    pub bezier_y2: f32,
    pub source_id: u64,
    pub x: f32,
    pub y: f32,
    pub width: f32,
    pub height: f32,
    pub crop_x: f32,
    pub crop_y: f32,
    pub crop_width: f32,
    pub crop_height: f32,
    pub opacity: f32,
    pub z: i32,
    pub audio_follow: bool,
    pub hidden: bool,
}

/// In-memory mixer used by API/contract tests. It does not touch GPU or I/O.
#[derive(Debug, Default)]
pub struct NullMixer {
    ready: bool,
    units: std::collections::HashMap<u64, UnitLiveState>,
}

impl MixerPort for NullMixer {
    fn create(
        &mut self,
        _fps_num: u32,
        _fps_den: u32,
        _renderer: crate::session::Renderer,
    ) -> ControlResult<()> {
        self.ready = true;
        Ok(())
    }
    fn destroy(&mut self) -> ControlResult<()> {
        self.ready = false;
        self.units.clear();
        Ok(())
    }
    fn is_ready(&self) -> bool {
        self.ready
    }
    fn create_unit(&mut self, id: u64, _width: u32, _height: u32) -> ControlResult<()> {
        self.units.entry(id).or_default();
        Ok(())
    }
    fn destroy_unit(&mut self, id: u64) -> ControlResult<()> {
        self.units.remove(&id);
        Ok(())
    }
    fn configure_unit(
        &mut self,
        _id: u64,
        _width: u32,
        _height: u32,
        _fps_num: u32,
        _fps_den: u32,
    ) -> ControlResult<()> {
        Ok(())
    }
    fn define_scene(&mut self, _spec: SceneApply) -> ControlResult<()> {
        Ok(())
    }
    fn define_scene_anim(&mut self, _spec: SceneAnimApply) -> ControlResult<()> {
        Ok(())
    }
    fn destroy_scene(&mut self, _id: u64) -> ControlResult<()> {
        Ok(())
    }
    fn scene_go_to(&mut self, _scene_gpu_id: u64, _state_id: u64) -> ControlResult<()> {
        Ok(())
    }
    fn scene_sequence(
        &mut self,
        _scene_gpu_id: u64,
        _sequence_id: u64,
        _op: u32,
    ) -> ControlResult<()> {
        Ok(())
    }
    fn define_generator(&mut self, _spec: GeneratorApply) -> ControlResult<()> {
        Ok(())
    }
    fn define_mix_input(&mut self, _spec: MixInputApply) -> ControlResult<()> {
        Ok(())
    }
    fn load_still(&mut self, _id: u64, _path: &str) -> ControlResult<()> {
        Ok(())
    }
    fn video_start(&mut self, _spec: VideoStartApply) -> ControlResult<()> {
        Ok(())
    }
    fn omt_connect(&mut self, _spec: LiveConnectApply) -> ControlResult<()> {
        Ok(())
    }
    fn ndi_connect(&mut self, _spec: LiveConnectApply) -> ControlResult<()> {
        Ok(())
    }
    fn audio_capture_start(&mut self, _spec: AudioCaptureApply) -> ControlResult<()> {
        Ok(())
    }
    fn destroy_source(&mut self, _id: u64) -> ControlResult<()> {
        Ok(())
    }
    fn set_live_save(&mut self, _id: u64, _mode: u32, _flags: u32) -> ControlResult<()> {
        Ok(())
    }
    fn set_omt_quality(&mut self, _id: u64, _quality: u32) -> ControlResult<()> {
        Ok(())
    }
    fn output_add(&mut self, _spec: OutputApply) -> ControlResult<()> {
        Ok(())
    }
    fn output_remove(&mut self, _id: u64) -> ControlResult<()> {
        Ok(())
    }
    /// Encoder devices for a kind, as the module's JSON array. The default
    /// offers none, which leaves the module's own order in charge.
    fn stream_encoder_devices(&mut self, _kind: u32) -> ControlResult<String> {
        Ok("[]".to_string())
    }

    fn stream_encoder_add(&mut self, _spec: StreamEncoderApply) -> ControlResult<()> {
        Ok(())
    }
    fn stream_encoder_remove(&mut self, _id: u64) -> ControlResult<()> {
        Ok(())
    }
    fn stream_destination_add(&mut self, _spec: StreamDestinationApply) -> ControlResult<()> {
        Ok(())
    }
    fn stream_destination_remove(&mut self, _encoder_id: u64, _id: u64) -> ControlResult<()> {
        Ok(())
    }
    fn audio_set_unit_device(&mut self, _spec: UnitAudioApply) -> ControlResult<()> {
        Ok(())
    }
    fn audio_set_headphone_device(&mut self, _spec: HeadphoneApply) -> ControlResult<()> {
        Ok(())
    }
    fn audio_set_input(
        &mut self,
        _id: u64,
        _units: &[u64],
        _gain: f32,
        _mute: bool,
    ) -> ControlResult<()> {
        Ok(())
    }
    fn audio_set_bus_gain(&mut self, _id: u64, _gain: f32, _mute: bool) -> ControlResult<()> {
        Ok(())
    }
    fn audio_set_unit_link(&mut self, _unit_id: u64, _mode: u32) -> ControlResult<()> {
        Ok(())
    }
    fn audio_set_headphone_copy_monitor(&mut self, _enabled: bool) -> ControlResult<()> {
        Ok(())
    }
    fn set_frame_buffer(&mut self, _frames: u32) -> ControlResult<()> {
        Ok(())
    }
    fn set_master_fps(&mut self, _fps_num: u32, _fps_den: u32) -> ControlResult<()> {
        Ok(())
    }
    fn set_rebar_optimization(&mut self, _enabled: bool) -> ControlResult<()> {
        Ok(())
    }
    fn set_ndi_gpu_upload(&mut self, _enabled: bool) -> ControlResult<()> {
        Ok(())
    }
    fn set_bus_colors(
        &mut self,
        _preview: [u8; 3],
        _program: [u8; 3],
        _inactive: [u8; 3],
    ) -> ControlResult<()> {
        Ok(())
    }
    fn set_mv_label(
        &mut self,
        _scene_id: u64,
        _size: f32,
        _percent: bool,
        _top: bool,
    ) -> ControlResult<()> {
        Ok(())
    }
    fn bind_multiview(
        &mut self,
        _scene_id: u64,
        _preview_unit: u64,
        _program_unit: u64,
    ) -> ControlResult<()> {
        Ok(())
    }
    fn unit_cut(&mut self, unit_id: u64, swap: bool, incoming: u64) -> ControlResult<()> {
        let unit = self.units.entry(unit_id).or_default();
        if swap {
            std::mem::swap(&mut unit.program_source, &mut unit.preview_source);
        } else if incoming != 0 {
            unit.program_source = incoming;
        }
        Ok(())
    }
    fn unit_auto(&mut self, spec: AutoApply) -> ControlResult<()> {
        self.unit_cut(spec.unit_id, spec.swap, spec.incoming)
    }
    fn unit_set_preview(&mut self, unit_id: u64, scene_gpu_id: u64) -> ControlResult<()> {
        self.units.entry(unit_id).or_default().preview_source = scene_gpu_id;
        Ok(())
    }
    fn unit_set_mix(&mut self, unit_id: u64, mix: f32) -> ControlResult<()> {
        self.units.entry(unit_id).or_default().mix = mix;
        Ok(())
    }
    fn unit_set_state(
        &mut self,
        unit_id: u64,
        program: u64,
        preview: u64,
        mix: f32,
    ) -> ControlResult<()> {
        self.units.insert(
            unit_id,
            UnitLiveState {
                program_source: program,
                preview_source: preview,
                mix,
                ..UnitLiveState::default()
            },
        );
        Ok(())
    }
    fn unit_live(&self, unit_id: u64) -> ControlResult<UnitLiveState> {
        self.units
            .get(&unit_id)
            .cloned()
            .ok_or_else(|| crate::error::ControlError::not_found("unit"))
    }
    fn live_state(&self) -> ControlResult<LiveState> {
        Ok(LiveState {
            units: self.units.clone(),
            ..Default::default()
        })
    }
    fn video_set_playing(&mut self, _id: u64, _playing: bool) -> ControlResult<()> {
        Ok(())
    }
    fn video_set_loop(&mut self, _id: u64, _looping: bool) -> ControlResult<()> {
        Ok(())
    }
    fn video_seek(&mut self, _id: u64, _position_hns: i64) -> ControlResult<()> {
        Ok(())
    }
    fn snapshot(&mut self, _unit_id: u64, _kind: u32, _path: &str) -> ControlResult<()> {
        Ok(())
    }
    fn configure_vmix_api(
        &mut self,
        _http_enabled: bool,
        _tcp_enabled: bool,
        _port: u32,
        _user: &str,
        _pass: &str,
    ) -> ControlResult<()> {
        Ok(())
    }
    fn configure_native_api(&mut self, _enabled: bool, _port: u32) -> ControlResult<()> {
        Ok(())
    }
    fn apply_reconcile(
        &mut self,
        next: &crate::session::Document,
        op: &crate::session::reconcile::ReconcileOp,
        statuses: &mut Vec<crate::live::ResourceStatus>,
    ) -> ControlResult<()> {
        crate::session::reconcile::apply_one(self, next, op, statuses)
    }
}
