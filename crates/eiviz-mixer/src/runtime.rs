use std::ffi::CString;
use std::sync::{Mutex, OnceLock};

use eiviz_control::error::{ControlError, ControlResult};
use eiviz_control::live::{LiveState, UnitLiveState};
use eiviz_control::port::*;
use eiviz_control::service::{ControlService, RequestKey};
use eiviz_control::{Command, Incoming};

use crate::abi::{
    ERR_BUFFER_TOO_SMALL, ERR_INVALID_ARGUMENT, GEN_BARS, GEN_SOLID, OK, OverlayDesc, Rect,
};
use crate::{
    mixer_api_configure, mixer_audio_capture_start, mixer_audio_headphone_set,
    mixer_audio_set_bus_gain, mixer_audio_set_headphone_copy_monitor,
    mixer_audio_set_headphone_listen, mixer_audio_set_input, mixer_audio_set_unit_link,
    mixer_audio_unit_bus_set, mixer_bind_multiview, mixer_capabilities, mixer_create_unit,
    mixer_decklink_connect, mixer_define_generator, mixer_define_mix_input, mixer_define_scene,
    mixer_desktop_start, mixer_destroy_scene, mixer_destroy_source, mixer_destroy_unit,
    mixer_load_still, mixer_ndi_connect, mixer_omt_connect, mixer_omt_discover,
    mixer_omt_set_quality, mixer_output_add_ex, mixer_output_remove, mixer_set_bus_colors,
    mixer_set_frame_buffer, mixer_set_live_save, mixer_set_master_fps, mixer_set_mv_label,
    mixer_set_ndi_gpu_upload, mixer_set_rebar_optimization, mixer_snapshot,
    mixer_stream_destination_add, mixer_stream_destination_remove, mixer_stream_encoder_add,
    mixer_stream_encoder_devices, mixer_stream_encoder_remove, mixer_unit_configure,
    mixer_video_seek, mixer_video_set_loop, mixer_video_set_playing, mixer_video_start_ex,
};

pub(crate) fn control() -> &'static Mutex<ControlService> {
    static CONTROL: OnceLock<Mutex<ControlService>> = OnceLock::new();
    CONTROL.get_or_init(|| Mutex::new(ControlService::new(ProcessMixer)))
}

pub(crate) fn map_abi(code: i32) -> ControlResult<()> {
    if code == OK {
        Ok(())
    } else {
        Err(ControlError::from_abi(code, last_error_text()))
    }
}

pub(crate) fn last_error_text() -> String {
    let mut buf = vec![0u8; 512];
    let n = unsafe { crate::mixer_last_error(buf.as_mut_ptr(), buf.len()) };
    if n <= 0 {
        return String::new();
    }
    String::from_utf8_lossy(&buf[..n as usize]).into_owned()
}

fn overlay_desc(layer: &OverlayLayer) -> OverlayDesc {
    OverlayDesc {
        source_id: layer.source_id,
        rect: Rect {
            x: layer.x,
            y: layer.y,
            width: layer.width,
            height: layer.height,
        },
        crop: Rect {
            x: layer.crop_x,
            y: layer.crop_y,
            width: layer.crop_width,
            height: layer.crop_height,
        },
        opacity: layer.opacity,
        z: layer.z,
        audio_follow: u32::from(layer.audio_follow),
        hidden: u32::from(layer.hidden),
        label: std::ptr::null(),
        layer_id: layer.layer_id,
    }
}

fn motion_desc(motion: &MotionApply) -> crate::abi::EivizMotion {
    let bezier = motion.bezier.unwrap_or([0.0, 0.0, 1.0, 1.0]);
    crate::abi::EivizMotion {
        duration_frames: motion.duration_frames,
        easing: motion.easing,
        x1: bezier[0],
        y1: bezier[1],
        x2: bezier[2],
        y2: bezier[3],
        has_bezier: u32::from(motion.bezier.is_some()),
    }
}

fn camera_desc(camera: CameraApply) -> crate::abi::EivizSceneCamera {
    crate::abi::EivizSceneCamera {
        x: camera.x,
        y: camera.y,
        zoom: camera.zoom,
    }
}

pub struct ProcessMixer;

impl MixerPort for ProcessMixer {
    fn create(
        &mut self,
        fps_num: u32,
        fps_den: u32,
        renderer: eiviz_control::session::Renderer,
    ) -> ControlResult<()> {
        map_abi(crate::mixer_create_with_backend(
            renderer.create_abi(),
            0,
            fps_num,
            fps_den,
        ))
    }

    fn destroy(&mut self) -> ControlResult<()> {
        crate::mixer_destroy_inner();
        Ok(())
    }

    fn is_ready(&self) -> bool {
        crate::mixer_created()
    }

    fn create_unit(&mut self, id: u64, width: u32, height: u32) -> ControlResult<()> {
        map_abi(mixer_create_unit(id, width, height))
    }

    fn destroy_unit(&mut self, id: u64) -> ControlResult<()> {
        map_abi(mixer_destroy_unit(id))
    }

    fn configure_unit(
        &mut self,
        id: u64,
        width: u32,
        height: u32,
        fps_num: u32,
        fps_den: u32,
    ) -> ControlResult<()> {
        map_abi(mixer_unit_configure(id, width, height, fps_num, fps_den))
    }

    fn define_scene(&mut self, spec: SceneApply) -> ControlResult<()> {
        let labels: Vec<CString> = spec
            .layers
            .iter()
            .map(|layer| {
                CString::new(layer.label.replace('\0', ""))
                    .unwrap_or_else(|_| CString::new("").unwrap())
            })
            .collect();
        let mut layers: Vec<OverlayDesc> = spec
            .layers
            .iter()
            .enumerate()
            .map(|(index, layer)| OverlayDesc {
                source_id: layer.source_id,
                rect: Rect {
                    x: layer.x,
                    y: layer.y,
                    width: layer.width,
                    height: layer.height,
                },
                crop: Rect {
                    x: layer.crop_x,
                    y: layer.crop_y,
                    width: layer.crop_width,
                    height: layer.crop_height,
                },
                opacity: layer.opacity,
                z: layer.z,
                audio_follow: u32::from(layer.audio_follow),
                hidden: u32::from(layer.hidden),
                label: if labels[index].as_bytes().is_empty() {
                    std::ptr::null()
                } else {
                    labels[index].as_ptr()
                },
                layer_id: layer.layer_id,
            })
            .collect();
        let code = unsafe {
            mixer_define_scene(
                spec.id,
                spec.width,
                spec.height,
                layers.len() as u32,
                if layers.is_empty() {
                    std::ptr::null()
                } else {
                    layers.as_mut_ptr()
                },
            )
        };
        map_abi(code)?;
        map_abi(unsafe { crate::mixer_scene_camera_define(spec.id, camera_desc(spec.camera)) })
    }

    fn destroy_scene(&mut self, id: u64) -> ControlResult<()> {
        map_abi(mixer_destroy_scene(id))
    }

    fn define_scene_anim(&mut self, spec: SceneAnimApply) -> ControlResult<()> {
        let layer_bufs: Vec<Vec<OverlayDesc>> = spec
            .states
            .iter()
            .map(|state| state.layers.iter().map(overlay_desc).collect())
            .collect();
        let states: Vec<crate::abi::EivizSceneStateDesc> = spec
            .states
            .iter()
            .enumerate()
            .map(|(index, state)| crate::abi::EivizSceneStateDesc {
                id: state.id,
                layers: layer_bufs[index].as_ptr(),
                layer_count: layer_bufs[index].len() as u32,
                enter: motion_desc(&state.enter),
                camera: state.camera.map(camera_desc).unwrap_or_default(),
                has_camera: u32::from(state.camera.is_some()),
            })
            .collect();
        map_abi(unsafe {
            crate::mixer_scene_states_define(
                spec.id,
                if states.is_empty() {
                    std::ptr::null()
                } else {
                    states.as_ptr()
                },
                states.len() as u32,
            )
        })?;
        // Clip ids are pointed at by the step descriptors, so their bytes must
        // outlive the call. They are kept here until the define call returns.
        let mut clip_bufs: Vec<Vec<u8>> = Vec::new();
        let mut step_bufs: Vec<Vec<crate::abi::EivizSequenceStepDesc>> = Vec::new();
        for sequence in &spec.sequences {
            let mut steps = Vec::with_capacity(sequence.steps.len());
            for step in &sequence.steps {
                clip_bufs.push(
                    step.replay
                        .as_ref()
                        .map(|action| action.clip_uid.as_bytes().to_vec())
                        .unwrap_or_default(),
                );
                let clip = &clip_bufs[clip_bufs.len() - 1];
                steps.push(crate::abi::EivizSequenceStepDesc {
                    state_id: step.state_id,
                    motion: step.motion.as_ref().map(motion_desc).unwrap_or(
                        crate::abi::EivizMotion {
                            duration_frames: 1,
                            easing: 0,
                            x1: 0.0,
                            y1: 0.0,
                            x2: 1.0,
                            y2: 1.0,
                            has_bezier: 0,
                        },
                    ),
                    has_motion: u32::from(step.motion.is_some()),
                    hold_frames: step.hold_frames,
                    replay_channel: step
                        .replay
                        .as_ref()
                        .map(|action| action.channel)
                        .unwrap_or(0),
                    replay_active: u32::from(step.replay.is_some()),
                    replay_play: u32::from(step.replay.as_ref().is_some_and(|action| action.play)),
                    replay_clip: if clip.is_empty() {
                        std::ptr::null()
                    } else {
                        clip.as_ptr()
                    },
                    replay_clip_len: clip.len(),
                });
            }
            step_bufs.push(steps);
        }
        let sequences: Vec<crate::abi::EivizSceneSequenceDesc> = spec
            .sequences
            .iter()
            .enumerate()
            .map(|(index, sequence)| crate::abi::EivizSceneSequenceDesc {
                id: sequence.id,
                steps: step_bufs[index].as_ptr(),
                step_count: step_bufs[index].len() as u32,
            })
            .collect();
        map_abi(unsafe {
            crate::mixer_scene_sequences_define(
                spec.id,
                if sequences.is_empty() {
                    std::ptr::null()
                } else {
                    sequences.as_ptr()
                },
                sequences.len() as u32,
            )
        })
    }

    fn scene_go_to(&mut self, scene_gpu_id: u64, state_id: u64) -> ControlResult<()> {
        map_abi(unsafe { crate::mixer_scene_go_to(scene_gpu_id, state_id) })
    }

    fn scene_sequence(
        &mut self,
        scene_gpu_id: u64,
        sequence_id: u64,
        op: u32,
    ) -> ControlResult<()> {
        map_abi(unsafe { crate::mixer_scene_sequence(scene_gpu_id, sequence_id, op) })
    }

    fn define_generator(&mut self, spec: GeneratorApply) -> ControlResult<()> {
        let kind = if spec.bars { GEN_BARS } else { GEN_SOLID };
        map_abi(mixer_define_generator(
            spec.id,
            kind,
            spec.r,
            spec.g,
            spec.b,
            1.0,
            u32::from(spec.scroll),
        ))?;
        map_abi(crate::mixer_generator_set_tone(
            spec.id,
            spec.tone_hz,
            spec.tone_level_dbfs,
        ))
    }

    fn define_mix_input(&mut self, spec: MixInputApply) -> ControlResult<()> {
        map_abi(mixer_define_mix_input(
            spec.id,
            spec.target_id,
            spec.source_kind,
            spec.delay,
        ))
    }

    fn load_still(&mut self, id: u64, path: &str) -> ControlResult<()> {
        let c_path =
            CString::new(path).map_err(|error| ControlError::invalid(error.to_string()))?;
        map_abi(unsafe { mixer_load_still(id, c_path.as_ptr()) })
    }

    fn video_start(&mut self, spec: VideoStartApply) -> ControlResult<()> {
        let c_path =
            CString::new(spec.path).map_err(|error| ControlError::invalid(error.to_string()))?;
        let decode_path = match spec.decode_path {
            eiviz_control::session::DecodePath::Auto => crate::abi::DECODE_PATH_AUTO,
            eiviz_control::session::DecodePath::Accelerated => crate::abi::DECODE_PATH_ACCELERATED,
            eiviz_control::session::DecodePath::Cpu => crate::abi::DECODE_PATH_CPU,
            eiviz_control::session::DecodePath::MediaFoundation => {
                crate::abi::DECODE_PATH_MEDIAFOUNDATION
            }
            eiviz_control::session::DecodePath::VulkanVideo => crate::abi::DECODE_PATH_VULKAN,
        };
        map_abi(unsafe {
            mixer_video_start_ex(
                spec.id,
                c_path.as_ptr(),
                u32::from(spec.capture),
                crate::abi::FMT_UYVY,
                spec.width,
                spec.height,
                spec.fps_num,
                spec.fps_den,
                spec.frame_buffer_frames,
                decode_path,
            )
        })?;
        map_abi(mixer_video_set_loop(spec.id, u32::from(spec.loop_playback)))?;
        map_abi(mixer_video_set_playing(spec.id, u32::from(spec.playing)))?;
        if spec.position_hns > 0 {
            map_abi(mixer_video_seek(spec.id, spec.position_hns))?;
        }
        Ok(())
    }

    fn desktop_start(&mut self, spec: DesktopStartApply) -> ControlResult<()> {
        let target =
            CString::new(spec.target).map_err(|error| ControlError::invalid(error.to_string()))?;
        map_abi(unsafe {
            mixer_desktop_start(
                spec.id,
                target.as_ptr(),
                u32::from(spec.cursor),
                spec.fps_num,
                spec.fps_den,
                spec.frame_buffer_frames,
            )
        })
    }

    fn omt_connect(&mut self, spec: LiveConnectApply) -> ControlResult<()> {
        let address =
            CString::new(spec.address).map_err(|error| ControlError::invalid(error.to_string()))?;
        map_abi(unsafe {
            mixer_omt_connect(
                spec.id,
                address.as_ptr(),
                u32::from(spec.use_gpu),
                spec.frame_buffer_frames,
                spec.quality_or_policy,
                u32::from(spec.omt_decode_exact),
            )
        })?;
        map_abi(mixer_set_live_save(
            spec.id,
            spec.save_mode,
            if spec.keep_full_on_multiview {
                crate::abi::SAVE_FLAG_MULTIVIEW
            } else {
                0
            },
        ))
    }

    fn ndi_connect(&mut self, spec: LiveConnectApply) -> ControlResult<()> {
        let address =
            CString::new(spec.address).map_err(|error| ControlError::invalid(error.to_string()))?;
        map_abi(unsafe {
            mixer_ndi_connect(
                spec.id,
                address.as_ptr(),
                spec.frame_buffer_frames,
                spec.ndi_quality_policy,
            )
        })
    }

    fn audio_capture_start(&mut self, spec: AudioCaptureApply) -> ControlResult<()> {
        let device = CString::new(spec.device_id)
            .map_err(|error| ControlError::invalid(error.to_string()))?;
        let exe = CString::new(spec.process_exe)
            .map_err(|error| ControlError::invalid(error.to_string()))?;
        let aumid = CString::new(spec.process_aumid)
            .map_err(|error| ControlError::invalid(error.to_string()))?;
        map_abi(unsafe {
            mixer_audio_capture_start(
                spec.id,
                spec.kind,
                device.as_ptr(),
                spec.mode,
                spec.map_left,
                spec.map_right,
                exe.as_ptr(),
                aumid.as_ptr(),
            )
        })
    }

    fn destroy_source(&mut self, id: u64) -> ControlResult<()> {
        map_abi(mixer_destroy_source(id))
    }

    fn set_live_save(&mut self, id: u64, mode: u32, flags: u32) -> ControlResult<()> {
        map_abi(mixer_set_live_save(id, mode, flags))
    }

    fn set_omt_quality(&mut self, id: u64, quality: u32) -> ControlResult<()> {
        map_abi(mixer_omt_set_quality(id, quality))
    }

    fn output_add(&mut self, spec: OutputApply) -> ControlResult<()> {
        let name = CString::new(spec.name).unwrap_or_else(|_| CString::new("").unwrap());
        let config = CString::new(spec.config).unwrap_or_else(|_| CString::new("{}").unwrap());
        map_abi(unsafe {
            mixer_output_add_ex(
                spec.id,
                spec.transport,
                name.as_ptr(),
                spec.source_kind,
                spec.source_id,
                spec.unit_id,
                u32::from(spec.use_gpu),
                spec.audio_unit_id,
                u32::from(spec.skip_encode_when_no_receivers),
                spec.width,
                spec.height,
                spec.fps_num,
                spec.fps_den,
                config.as_ptr(),
            )
        })
    }

    fn decklink_connect(&mut self, spec: LiveConnectApply) -> ControlResult<()> {
        let device = CString::new(spec.address).unwrap_or_else(|_| CString::new("").unwrap());
        let mode = CString::new(spec.mode).unwrap_or_else(|_| CString::new("").unwrap());
        map_abi(unsafe {
            mixer_decklink_connect(
                spec.id,
                device.as_ptr(),
                mode.as_ptr(),
                spec.frame_buffer_frames,
            )
        })
    }

    fn capabilities(&self) -> eiviz_control::query::Capabilities {
        let mut raw = crate::abi::MixerCapabilities {
            plan: 0,
            mixing_unit_limit: 0,
            decklink_input_limit: 0,
            decklink_output_limit: 0,
            rtmp_max_width: 0,
            rtmp_max_height: 0,
            rtmp_max_fps_num: 0,
            rtmp_max_fps_den: 0,
            recording: 0,
            srt: 0,
            hardware_encode: 0,
            decklink_linked: 0,
            rtmp_linked: 0,
            replay_angle_limit: 0,
            replay_channel_limit: 0,
            replay_linked: 0,
            stream_encoder_mask: 0,
        };
        if unsafe { mixer_capabilities(&mut raw) } != crate::abi::OK {
            return eiviz_control::query::Capabilities::default();
        }
        eiviz_control::query::Capabilities {
            plan: raw.plan,
            mixing_unit_limit: raw.mixing_unit_limit,
            decklink_input_limit: raw.decklink_input_limit,
            decklink_output_limit: raw.decklink_output_limit,
            rtmp_max_width: raw.rtmp_max_width,
            rtmp_max_height: raw.rtmp_max_height,
            rtmp_max_fps_num: raw.rtmp_max_fps_num,
            rtmp_max_fps_den: raw.rtmp_max_fps_den,
            recording: raw.recording != 0,
            srt: raw.srt != 0,
            hardware_encode: raw.hardware_encode != 0,
            decklink_linked: raw.decklink_linked != 0,
            rtmp_linked: raw.rtmp_linked != 0,
            replay_angle_limit: raw.replay_angle_limit,
            replay_channel_limit: raw.replay_channel_limit,
            replay_linked: raw.replay_linked != 0,
            stream_encoder_mask: raw.stream_encoder_mask,
            ..eiviz_control::query::Capabilities::default()
        }
    }

    fn replay_configure(&mut self, json: &str) -> ControlResult<()> {
        crate::replay::engine()
            .configure(json)
            .map_err(crate::replay::ReplayFailure::into_control)
    }

    fn replay_record(&mut self, on: bool) -> ControlResult<()> {
        crate::replay::engine()
            .record(on)
            .map_err(crate::replay::ReplayFailure::into_control)
    }

    fn replay_mark_in(&mut self) -> ControlResult<u64> {
        crate::replay::engine()
            .mark_in()
            .map_err(crate::replay::ReplayFailure::into_control)
    }

    fn replay_recording(&mut self) -> ControlResult<(String, u64)> {
        let engine = crate::replay::engine();
        let uuid = engine.recording_uuid();
        Ok((uuid, engine.started_unix_ms()))
    }

    fn replay_close_mark(&mut self) -> ControlResult<(String, u64, u64)> {
        crate::replay::engine()
            .close_mark()
            .map_err(crate::replay::ReplayFailure::into_control)
    }

    fn replay_cue(
        &mut self,
        channel: u32,
        angle_id: u32,
        in_frame: u64,
        out_frame: u64,
        recording_uuid: &str,
    ) -> ControlResult<()> {
        crate::replay::engine()
            .cue(channel, angle_id, in_frame, out_frame, recording_uuid)
            .map_err(crate::replay::ReplayFailure::into_control)
    }

    fn replay_transport(
        &mut self,
        channel: u32,
        playing: bool,
        speed_milli: i32,
        seek_frame: i64,
    ) -> ControlResult<()> {
        crate::replay::engine()
            .transport(channel, playing, speed_milli, seek_frame)
            .map_err(crate::replay::ReplayFailure::into_control)
    }

    fn replay_set_looping(&mut self, channel: u32, looping: bool) -> ControlResult<()> {
        crate::replay::engine()
            .set_looping(channel, looping)
            .map_err(crate::replay::control_error)
    }

    fn replay_set_protect_from(&mut self, recording: &str, frame: u64) -> ControlResult<()> {
        crate::replay::engine().set_protect_from(recording, frame);
        Ok(())
    }

    fn replay_jump_to_now(&mut self, channel: u32) -> ControlResult<()> {
        crate::replay::engine()
            .jump_to_now(channel)
            .map_err(crate::replay::control_error)
    }

    fn replay_state_json(&self) -> String {
        crate::replay::engine().state_json()
    }

    fn output_remove(&mut self, id: u64) -> ControlResult<()> {
        map_abi(mixer_output_remove(id))
    }

    fn stream_encoder_add(&mut self, spec: StreamEncoderApply) -> ControlResult<()> {
        let id = eiviz_control::ids::stream_encoder_gpu_id(spec.id);
        let device = CString::new(spec.encoder_device.clone()).unwrap_or_default();
        map_abi(unsafe {
            mixer_stream_encoder_add(
                id,
                spec.source_kind,
                spec.source_id,
                spec.unit_id,
                spec.audio_unit_id,
                spec.width,
                spec.height,
                spec.fps_num,
                spec.fps_den,
                spec.video_bitrate,
                spec.audio_bitrate,
                spec.keyint,
                u32::from(spec.video_only),
                spec.encoder_threads,
                spec.buffer_ms,
                spec.encoder,
                spec.complexity,
                spec.ref_frames,
                u32::from(spec.cabac),
                u32::from(spec.deblock),
                u32::from(spec.background_detection),
                u32::from(spec.adaptive_quant),
                u32::from(spec.scene_change),
                spec.audio_delay_ms,
                device.as_ptr(),
            )
        })
    }

    fn stream_encoder_devices(&mut self, kind: u32) -> ControlResult<String> {
        let mut needed = 0usize;
        let code =
            unsafe { mixer_stream_encoder_devices(kind, std::ptr::null_mut(), 0, &mut needed) };
        if code != crate::abi::ERR_BUFFER_TOO_SMALL || needed == 0 {
            map_abi(code)?;
            return Ok("[]".to_string());
        }
        let mut buffer = vec![0u8; needed];
        let code = unsafe {
            mixer_stream_encoder_devices(kind, buffer.as_mut_ptr(), buffer.len(), &mut needed)
        };
        map_abi(code)?;
        let written = needed.min(buffer.len());
        Ok(String::from_utf8_lossy(&buffer[..written]).into_owned())
    }

    fn stream_encoder_remove(&mut self, id: u64) -> ControlResult<()> {
        map_abi(mixer_stream_encoder_remove(
            eiviz_control::ids::stream_encoder_gpu_id(id),
        ))
    }

    fn stream_destination_add(&mut self, spec: StreamDestinationApply) -> ControlResult<()> {
        let encoder_id = eiviz_control::ids::stream_encoder_gpu_id(spec.encoder_id);
        let url = CString::new(spec.url).unwrap_or_else(|_| CString::new("").unwrap());
        let secret = CString::new(spec.secret_ref).unwrap_or_else(|_| CString::new("").unwrap());
        map_abi(unsafe {
            mixer_stream_destination_add(encoder_id, spec.id, url.as_ptr(), secret.as_ptr())
        })
    }

    fn stream_destination_remove(&mut self, encoder_id: u64, id: u64) -> ControlResult<()> {
        map_abi(mixer_stream_destination_remove(
            eiviz_control::ids::stream_encoder_gpu_id(encoder_id),
            id,
        ))
    }

    fn audio_set_unit_device(&mut self, spec: UnitAudioApply) -> ControlResult<()> {
        let device = CString::new(spec.device_id).unwrap_or_else(|_| CString::new("").unwrap());
        map_abi(unsafe {
            mixer_audio_unit_bus_set(
                spec.unit_id,
                spec.device_kind,
                device.as_ptr(),
                spec.map_left,
                spec.map_right,
            )
        })
    }

    fn audio_set_headphone_device(&mut self, spec: HeadphoneApply) -> ControlResult<()> {
        let device = CString::new(spec.device_id).unwrap_or_else(|_| CString::new("").unwrap());
        map_abi(unsafe {
            mixer_audio_headphone_set(
                spec.device_kind,
                device.as_ptr(),
                spec.map_left,
                spec.map_right,
            )
        })
    }

    fn audio_set_input(
        &mut self,
        id: u64,
        units: &[u64],
        gain: f32,
        mute: bool,
    ) -> ControlResult<()> {
        map_abi(unsafe {
            mixer_audio_set_input(
                id,
                units.as_ptr(),
                units.len() as u32,
                gain,
                u32::from(mute),
            )
        })
    }

    fn audio_set_bus_gain(&mut self, id: u64, gain: f32, mute: bool) -> ControlResult<()> {
        map_abi(mixer_audio_set_bus_gain(id, gain, u32::from(mute)))
    }

    fn audio_set_unit_link(&mut self, unit_id: u64, mode: u32) -> ControlResult<()> {
        map_abi(mixer_audio_set_unit_link(unit_id, mode))
    }

    fn audio_set_headphone_copy_monitor(&mut self, enabled: bool) -> ControlResult<()> {
        map_abi(mixer_audio_set_headphone_copy_monitor(u32::from(enabled)))
    }

    fn audio_set_headphone_listen(&mut self, kind: u32, id: u64) -> ControlResult<()> {
        map_abi(mixer_audio_set_headphone_listen(kind, id))
    }

    fn set_frame_buffer(&mut self, frames: u32) -> ControlResult<()> {
        map_abi(mixer_set_frame_buffer(frames))
    }

    fn set_master_fps(&mut self, fps_num: u32, fps_den: u32) -> ControlResult<()> {
        map_abi(mixer_set_master_fps(fps_num, fps_den))
    }

    fn set_rebar_optimization(&mut self, enabled: bool) -> ControlResult<()> {
        map_abi(mixer_set_rebar_optimization(u32::from(enabled)))
    }

    fn set_ndi_gpu_upload(&mut self, enabled: bool) -> ControlResult<()> {
        map_abi(mixer_set_ndi_gpu_upload(u32::from(enabled)))
    }

    fn set_bus_colors(
        &mut self,
        preview: [u8; 3],
        program: [u8; 3],
        inactive: [u8; 3],
    ) -> ControlResult<()> {
        map_abi(mixer_set_bus_colors(
            preview[0],
            preview[1],
            preview[2],
            program[0],
            program[1],
            program[2],
            inactive[0],
            inactive[1],
            inactive[2],
        ))
    }

    fn set_mv_label(
        &mut self,
        scene_id: u64,
        size: f32,
        percent: bool,
        top: bool,
    ) -> ControlResult<()> {
        map_abi(mixer_set_mv_label(
            scene_id,
            size,
            u32::from(percent),
            u32::from(top),
        ))
    }

    fn bind_multiview(
        &mut self,
        scene_id: u64,
        preview_unit: u64,
        program_unit: u64,
    ) -> ControlResult<()> {
        map_abi(mixer_bind_multiview(scene_id, preview_unit, program_unit))
    }

    fn unit_cut(&mut self, unit_id: u64, swap: bool, incoming: u64) -> ControlResult<()> {
        map_abi(crate::unit_cut_inner(unit_id, u32::from(swap), incoming))
    }

    fn unit_auto(&mut self, spec: AutoApply) -> ControlResult<()> {
        map_abi(crate::unit_auto_inner(
            spec.unit_id,
            spec.kind,
            spec.duration_frames,
            u32::from(spec.swap),
            u32::from(spec.keep_preview),
            spec.easing,
            [
                spec.bezier_x1,
                spec.bezier_y1,
                spec.bezier_x2,
                spec.bezier_y2,
            ],
            spec.direction,
            spec.dip_r,
            spec.dip_g,
            spec.dip_b,
            spec.dip_a,
            spec.incoming,
            spec.softness,
            spec.param,
        ))
    }

    fn unit_set_preview(&mut self, unit_id: u64, scene_gpu_id: u64) -> ControlResult<()> {
        map_abi(crate::unit_update_state_inner(unit_id, |state| {
            state.preview_source = scene_gpu_id;
        }))
    }

    fn unit_set_mix(&mut self, unit_id: u64, mix: f32) -> ControlResult<()> {
        map_abi(crate::unit_update_state_inner(unit_id, |state| {
            state.mix = mix;
        }))
    }

    fn overlay_auto(&mut self, spec: OverlayAutoApply) -> ControlResult<()> {
        let desc = OverlayDesc {
            source_id: spec.source_id,
            rect: Rect {
                x: spec.x,
                y: spec.y,
                width: spec.width,
                height: spec.height,
            },
            crop: Rect {
                x: spec.crop_x,
                y: spec.crop_y,
                width: spec.crop_width,
                height: spec.crop_height,
            },
            opacity: spec.opacity,
            z: spec.z,
            audio_follow: u32::from(spec.audio_follow),
            hidden: u32::from(spec.hidden),
            label: std::ptr::null(),
            layer_id: 0,
        };
        map_abi(crate::overlay_auto_inner(
            spec.unit_id,
            u32::from(spec.to_on),
            spec.duration_frames,
            desc,
            spec.easing,
            [
                spec.bezier_x1,
                spec.bezier_y1,
                spec.bezier_x2,
                spec.bezier_y2,
            ],
        ))
    }

    fn set_unit_overlays(&mut self, unit_id: u64, layers: &[OverlayLayer]) -> ControlResult<()> {
        let descs: Vec<OverlayDesc> = layers
            .iter()
            .map(|layer| OverlayDesc {
                source_id: layer.source_id,
                rect: Rect {
                    x: layer.x,
                    y: layer.y,
                    width: layer.width,
                    height: layer.height,
                },
                crop: Rect {
                    x: layer.crop_x,
                    y: layer.crop_y,
                    width: layer.crop_width,
                    height: layer.crop_height,
                },
                opacity: layer.opacity,
                z: layer.z,
                audio_follow: u32::from(layer.audio_follow),
                hidden: u32::from(layer.hidden),
                label: std::ptr::null(),
                layer_id: 0,
            })
            .collect();
        map_abi(unsafe {
            crate::mixer_unit_set_overlays(unit_id, descs.as_ptr(), descs.len() as u32)
        })
    }

    fn unit_set_state(
        &mut self,
        unit_id: u64,
        program: u64,
        preview: u64,
        _mix: f32,
    ) -> ControlResult<()> {
        map_abi(crate::unit_update_state_inner(unit_id, |state| {
            state.program_source = program;
            state.preview_source = preview;
        }))
    }

    fn unit_live(&self, unit_id: u64) -> ControlResult<UnitLiveState> {
        crate::live_unit(unit_id)
            .map(|live| UnitLiveState {
                program_source: live.program_source,
                preview_source: live.preview_source,
                mix: 0.0,
                transitioning: false,
                incoming_source: 0,
                overlay_sources: live.overlay_sources,
            })
            .ok_or_else(|| ControlError::not_found(format!("unit {unit_id}")))
    }

    fn live_state(&self) -> ControlResult<LiveState> {
        Ok(crate::all_live_state())
    }

    fn video_set_playing(&mut self, id: u64, playing: bool) -> ControlResult<()> {
        map_abi(mixer_video_set_playing(id, u32::from(playing)))
    }

    fn video_set_loop(&mut self, id: u64, looping: bool) -> ControlResult<()> {
        map_abi(mixer_video_set_loop(id, u32::from(looping)))
    }

    fn video_seek(&mut self, id: u64, position_hns: i64) -> ControlResult<()> {
        map_abi(mixer_video_seek(id, position_hns))
    }

    fn snapshot(&mut self, unit_id: u64, kind: u32, path: &str) -> ControlResult<()> {
        let c_path =
            CString::new(path).map_err(|error| ControlError::invalid(error.to_string()))?;
        map_abi(unsafe { mixer_snapshot(unit_id, kind, c_path.as_ptr()) })
    }

    fn publish_session(
        &mut self,
        document: &eiviz_control::session::Document,
    ) -> ControlResult<()> {
        let bytes = eiviz_control::session::to_vec(document)
            .map_err(|error| ControlError::invalid(error))?;
        crate::vmix_api::publish_bytes(&bytes);
        Ok(())
    }

    fn configure_vmix_api(
        &mut self,
        enabled: bool,
        tcp_enabled: bool,
        port: u32,
        user: &str,
        pass: &str,
    ) -> ControlResult<()> {
        let user = CString::new(user).unwrap_or_else(|_| CString::new("").unwrap());
        let pass = CString::new(pass).unwrap_or_else(|_| CString::new("").unwrap());
        let http =
            unsafe { mixer_api_configure(u32::from(enabled), port, user.as_ptr(), pass.as_ptr()) };
        let tcp = crate::vmix_tcp::configure(tcp_enabled);
        if http == crate::abi::ERR_IO || tcp == crate::abi::ERR_IO {
            return Ok(());
        }
        map_abi(http).and_then(|_| map_abi(tcp))
    }

    fn configure_native_api(&mut self, _enabled: bool, _port: u32) -> ControlResult<()> {
        Ok(())
    }

    fn discover_omt(&self) -> ControlResult<String> {
        let mut cap = 4096usize;
        loop {
            let mut buf = vec![0u8; cap];
            let n = unsafe { mixer_omt_discover(buf.as_mut_ptr(), buf.len()) };
            if n < 0 {
                return Err(ControlError::from_abi(-n, last_error_text()));
            }
            let n = n as usize;
            if n < cap || cap >= 1 << 20 {
                return Ok(String::from_utf8_lossy(&buf[..n]).into_owned());
            }
            cap *= 2;
        }
    }

    fn discover_ndi(&self) -> ControlResult<String> {
        #[cfg(any(windows, target_os = "macos"))]
        {
            match crate::ndi::current_source_names() {
                Ok(names) => Ok(names.join("\n")),
                Err(error) => Err(ControlError::io(error)),
            }
        }
        #[cfg(not(any(windows, target_os = "macos")))]
        {
            Ok(String::new())
        }
    }

    fn discover_uvc(&self) -> ControlResult<String> {
        #[cfg(any(windows, target_os = "macos"))]
        {
            encode_captures(crate::enumerate_video_captures())
        }
        #[cfg(not(any(windows, target_os = "macos")))]
        {
            Ok("[]".into())
        }
    }

    fn discover_uvc_modes(&self, device_id: &str) -> ControlResult<String> {
        encode_capture_modes(device_id)
    }

    fn discover_desktop(&self) -> ControlResult<String> {
        Ok(crate::desktop::targets_json())
    }

    fn discover_audio(&self) -> ControlResult<String> {
        Ok(crate::audio::processes_json())
    }

    fn apply_reconcile(
        &mut self,
        next: &eiviz_control::session::Document,
        op: &eiviz_control::session::reconcile::ReconcileOp,
        statuses: &mut Vec<eiviz_control::live::ResourceStatus>,
    ) -> ControlResult<()> {
        eiviz_control::session::reconcile::apply_one(self, next, op, statuses)
    }
}

fn encode_captures(devices: Vec<(String, String)>) -> ControlResult<String> {
    let items: Vec<serde_json::Value> = devices
        .into_iter()
        .map(|(name, id)| serde_json::json!({ "name": name, "id": id }))
        .collect();
    serde_json::to_string(&items).map_err(|error| ControlError::internal(error.to_string()))
}

fn encode_capture_modes(device_id: &str) -> ControlResult<String> {
    #[cfg(windows)]
    let modes = crate::media::enumerate_capture_modes(device_id);
    #[cfg(target_os = "macos")]
    let modes = crate::media_macos::enumerate_capture_modes(device_id);
    #[cfg(not(any(windows, target_os = "macos")))]
    let modes: Vec<crate::abi::VideoCaptureMode> = {
        let _ = device_id;
        Vec::new()
    };
    let items: Vec<serde_json::Value> = modes
        .into_iter()
        .map(|mode| {
            serde_json::json!({
                "width": mode.width,
                "height": mode.height,
                "fpsNum": mode.fps_num,
                "fpsDen": mode.fps_den,
                "format": mode.format,
            })
        })
        .collect();
    serde_json::to_string(&items).map_err(|error| ControlError::internal(error.to_string()))
}

pub(crate) fn replace_session_bytes(bytes: &[u8], expected_revision: u64) -> i32 {
    let document = match eiviz_control::session::parse(bytes) {
        Ok(doc) => doc,
        Err(error) => {
            crate::diag::error(&error);
            // The host shows this text next to the failure, so it has to say why.
            report_session_error(&error);
            return -ERR_INVALID_ARGUMENT;
        }
    };
    let expected = if expected_revision == 0 {
        None
    } else {
        Some(expected_revision)
    };
    match control().lock() {
        Ok(mut svc) => match svc.execute(
            RequestKey {
                client_instance_id: "c-abi".into(),
                request_id: String::new(),
            },
            Command::ReplaceSession {
                document: Box::new(document),
                expected_revision: expected,
            },
        ) {
            Ok(_) => {
                let _ = crate::vmix_api::publish_bytes(bytes);
                OK
            }
            Err(error) => {
                crate::diag::error(error.message());
                report_session_error(error.message());
                -error.to_abi()
            }
        },
        Err(_) => -ERR_INVALID_ARGUMENT,
    }
}

/// Applies one session mutation and answers with the code the host reads.
///
/// The mutation goes through the same path a Remote client uses, so a local edit and a
/// remote one obey one set of rules: the same validation, the same Replay quota check,
/// and the same conflict handling.
/// Registers an input the host already started, without reconciling (and thus
/// restarting) its source. Used by the macOS host after it opened a capture device.
pub(crate) fn register_input_bytes(bytes: &[u8]) -> i32 {
    let input = match serde_json::from_slice::<eiviz_control::session::InputDto>(bytes) {
        Ok(input) => input,
        Err(error) => {
            let message = format!("registered input is not valid JSON: {error}");
            crate::diag::error(&message);
            report_session_error(&message);
            return -ERR_INVALID_ARGUMENT;
        }
    };
    match control().lock() {
        Ok(mut svc) => match svc.register_input(input) {
            Ok(_) => OK,
            Err(error) => {
                crate::diag::error(error.message());
                report_session_error(error.message());
                -error.to_abi()
            }
        },
        Err(_) => -ERR_INVALID_ARGUMENT,
    }
}

pub(crate) fn mutate_session_bytes(bytes: &[u8]) -> i32 {
    let mutation = match serde_json::from_slice::<eiviz_control::command::SessionMutation>(bytes) {
        Ok(mutation) => mutation,
        Err(error) => {
            let message = format!("session mutation is not valid JSON: {error}");
            crate::diag::error(&message);
            report_session_error(&message);
            return -ERR_INVALID_ARGUMENT;
        }
    };
    match control().lock() {
        Ok(mut svc) => match svc.mutate_session(mutation, None, "c-abi") {
            Ok(_) => OK,
            Err(error) => {
                crate::diag::error(error.message());
                report_session_error(error.message());
                -error.to_abi()
            }
        },
        Err(_) => -ERR_INVALID_ARGUMENT,
    }
}

/// Records why a session change was refused, so `mixer_last_error` can hand the
/// reason to the host instead of a code alone.
fn report_session_error(message: &str) {
    let _ = crate::lifecycle::with_mixer(|mixer| {
        crate::set_error(&mixer.telemetry, message);
    });
}

pub(crate) fn poll_event(after: u64, out: &mut [u8]) -> i32 {
    let Ok(svc) = control().lock() else {
        return -ERR_INVALID_ARGUMENT;
    };
    let events = svc.events_after(after);
    if events.is_empty() {
        return 0;
    }
    let json = serde_json::to_vec(&events_json(&events)).unwrap_or_default();
    copy_json_payload(&json, out)
}

pub(crate) fn copy_json_payload(json: &[u8], out: &mut [u8]) -> i32 {
    if json.len() > out.len() {
        return if json.len() > ERR_BUFFER_TOO_SMALL as usize {
            -(json.len() as i32)
        } else {
            -ERR_BUFFER_TOO_SMALL
        };
    }
    out[..json.len()].copy_from_slice(json);
    json.len() as i32
}

fn events_json(events: &[eiviz_control::Event]) -> serde_json::Value {
    serde_json::json!({
        "events": events.iter().map(|event| {
            let mut value = serde_json::json!({
                "sequence": event.meta().sequence,
                "revision": event.meta().session_revision,
                "kind": event.kind_name(),
                "requestId": event.meta().request_id,
            });
            if let eiviz_control::Event::SessionChanged { document, .. } = event {
                if let Ok(json) = eiviz_control::session::to_vec(document) {
                    value["documentJson"] = serde_json::Value::String(String::from_utf8_lossy(&json).into_owned());
                }
            }
            if let eiviz_control::Event::LiveChanged { live, .. } = event {
                if let Ok(json) = serde_json::to_vec(live) {
                    value["liveJson"] = serde_json::Value::String(String::from_utf8_lossy(&json).into_owned());
                }
            }
            if let eiviz_control::Event::ReplayHealth {
                severity,
                issues,
                stop_reason,
                remaining_secs,
                message,
                ..
            } = event
            {
                value["healthJson"] = serde_json::json!({
                    "severity": severity,
                    "issues": issues,
                    "stopReason": stop_reason,
                    "remainingSecs": remaining_secs,
                    "message": message,
                });
            }
            value
        }).collect::<Vec<_>>()
    })
}

pub(crate) fn copy_snapshot_bytes(out: &mut [u8]) -> i32 {
    let Ok(svc) = control().lock() else {
        return -ERR_INVALID_ARGUMENT;
    };
    let Ok(snap) = svc.snapshot() else {
        return -ERR_INVALID_ARGUMENT;
    };
    let json = eiviz_control::session::to_vec(&snap.document).unwrap_or_default();
    let n = json.len().min(out.len());
    if json.len() > out.len() {
        return -1;
    }
    out[..n].copy_from_slice(&json[..n]);
    n as i32
}

pub(crate) fn c_auto(
    unit_id: u64,
    kind: u32,
    duration_frames: u32,
    swap: u32,
    keep_preview: u32,
    easing: u32,
    bezier: [f32; 4],
    direction: u32,
    dip_r: f32,
    dip_g: f32,
    dip_b: f32,
    dip_a: f32,
    incoming: u64,
    softness: f32,
    param: f32,
) -> i32 {
    match control().lock() {
        Ok(mut svc) => match svc.execute(
            RequestKey {
                client_instance_id: "c-abi".into(),
                request_id: String::new(),
            },
            Command::Auto {
                unit_id,
                kind,
                duration_value: duration_frames,
                duration_unit: 0,
                swap: swap != 0,
                keep_preview: keep_preview != 0,
                easing,
                bezier_x1: bezier[0],
                bezier_y1: bezier[1],
                bezier_x2: bezier[2],
                bezier_y2: bezier[3],
                direction,
                dip_r,
                dip_g,
                dip_b,
                dip_a,
                incoming: Incoming::from_u64(incoming),
                softness,
                param,
            },
        ) {
            Ok(_) => OK,
            Err(error) => -error.to_abi(),
        },
        Err(_) => -ERR_INVALID_ARGUMENT,
    }
}

pub(crate) fn note_live(name: &str) {
    if let Ok(mut svc) = control().try_lock() {
        svc.note_external_live(name, "c-abi");
    }
}

pub(crate) fn c_cut(unit_id: u64, swap: u32, incoming: u64) -> i32 {
    match control().lock() {
        Ok(mut svc) => match svc.execute(
            RequestKey {
                client_instance_id: "c-abi".into(),
                request_id: String::new(),
            },
            Command::Cut {
                unit_id,
                swap: swap != 0,
                incoming: Incoming::from_u64(incoming),
            },
        ) {
            Ok(_) => OK,
            Err(error) => -error.to_abi(),
        },
        Err(_) => -ERR_INVALID_ARGUMENT,
    }
}

#[cfg(test)]
mod tests {
    use super::copy_json_payload;
    use crate::abi::ERR_BUFFER_TOO_SMALL;

    #[test]
    fn event_payload_returns_needed_length_instead_of_truncating() {
        let json = vec![b'x'; 64];
        let mut small = [0u8; 8];
        let code = copy_json_payload(&json, &mut small);
        assert_eq!(code, -64);
        assert!(small.iter().all(|byte| *byte == 0));
        let mut exact = vec![0u8; json.len()];
        assert_eq!(copy_json_payload(&json, &mut exact), 64);
        assert_eq!(exact, json);
    }

    #[test]
    fn tiny_event_payload_uses_buffer_too_small_code() {
        let json = [b'{', b'}'];
        let mut out = [0u8; 1];
        assert_eq!(copy_json_payload(&json, &mut out), -ERR_BUFFER_TOO_SMALL);
    }
}
