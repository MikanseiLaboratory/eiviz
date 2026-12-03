use crate::live::LiveState;
use crate::session::{
    AudioCaptureMode, AudioDeviceKind, AudioLinkMode, BandwidthSave, Document, InputDto, InputKind,
    MixSource, MultiviewDto, MvSlotKind, NdiQualityPolicy, OmtQuality, OutputDto, OutputSourceKind,
    OutputTransport, SceneDto, StreamEncoderDto, VideoPlayWhen,
};
use crate::{geometry::MultiviewPane, ids, port::*};

#[derive(Debug, Clone, PartialEq)]
pub enum ReconcileOp {
    Settings,
    CreateUnit {
        id: u64,
        width: u32,
        height: u32,
    },
    ConfigureUnit {
        id: u64,
        width: u32,
        height: u32,
        fps_num: u32,
        fps_den: u32,
    },
    DestroyUnit {
        id: u64,
    },
    SetUnitAudio(UnitAudioApply),
    SetHeadphone(HeadphoneApply),
    DefineGenerator(GeneratorApply),
    DefineMixInput(MixInputApply),
    LoadStill {
        id: u64,
        path: String,
    },
    StartVideo(VideoStartApply),
    StartDesktop(DesktopStartApply),
    ConnectOmt(LiveConnectApply),
    ConnectNdi(LiveConnectApply),
    ConnectDeckLink(LiveConnectApply),
    StartAudioCapture(AudioCaptureApply),
    DestroySource {
        id: u64,
    },
    FailInput {
        id: u64,
        message: String,
    },
    DefineScene(SceneApply),
    DefineSceneAnim(SceneAnimApply),
    DestroyScene {
        id: u64,
    },
    DefineMultiview {
        spec: SceneApply,
        preview_unit: u64,
        program_unit: u64,
    },
    SetLiveState {
        unit_id: u64,
        program: u64,
        preview: u64,
    },
    SetUnitOverlays {
        unit_id: u64,
        layers: Vec<OverlayLayer>,
    },
    AddOutput(OutputApply),
    RemoveOutput {
        id: u64,
    },
    AddStreamEncoder(StreamEncoderApply),
    /// Stops the live encoder for `id` when one is running, and keeps the profile
    /// row in the document. Used when the document stops naming a profile.
    StopStreamEncoderIfLive {
        id: u64,
    },
    RemoveStreamEncoder {
        id: u64,
    },
    AddStreamDestination(StreamDestinationApply),
    RemoveStreamDestination {
        encoder_id: u64,
        id: u64,
    },
    /// A documented destination names a stream encoder the document never
    /// defines. Attaching it would fail on every reconcile, so report it as a
    /// final state instead of a retriable one.
    FailOutput {
        id: u64,
        message: String,
    },
    AudioInput {
        id: u64,
        units: Vec<u64>,
        gain: f32,
        mute: bool,
    },
    AudioUnitLink {
        unit_id: u64,
        mode: u32,
    },
    HeadphoneCopyMonitor {
        enabled: bool,
    },
    HeadphoneListen {
        kind: u32,
        id: u64,
    },
    ConfigureVmixApi {
        http_enabled: bool,
        tcp_enabled: bool,
        port: u32,
        user: String,
        pass: String,
    },
    ConfigureNativeApi {
        enabled: bool,
        port: u32,
    },
    ReplayConfigure {
        json: String,
    },
}

#[inline(never)]
pub fn plan(previous: Option<&Document>, next: &Document) -> Vec<ReconcileOp> {
    let mut ops = Vec::new();
    ops.push(ReconcileOp::Settings);
    let prev_units: Vec<u64> = previous
        .map(|doc| doc.units.iter().map(|item| item.id).collect())
        .unwrap_or_default();
    let next_units: Vec<u64> = next.units.iter().map(|item| item.id).collect();
    for unit in &next.units {
        let prev_unit = previous.and_then(|doc| doc.units.iter().find(|item| item.id == unit.id));
        if prev_unit.is_none() {
            ops.push(ReconcileOp::CreateUnit {
                id: unit.id,
                width: unit.width,
                height: unit.height,
            });
        }
        if prev_unit.is_none_or(|prev| {
            prev.width != unit.width
                || prev.height != unit.height
                || prev.fps_num != unit.fps_num
                || prev.fps_den != unit.fps_den
        }) {
            ops.push(ReconcileOp::ConfigureUnit {
                id: unit.id,
                width: unit.width,
                height: unit.height,
                fps_num: unit.fps_num,
                fps_den: unit.fps_den,
            });
        }
    }
    for unit in &next.units {
        let prev_audio = previous.and_then(|doc| doc.units.iter().find(|item| item.id == unit.id));
        if prev_audio.is_none_or(|prev| prev.audio != unit.audio) {
            ops.push(ReconcileOp::SetUnitAudio(unit_audio_apply(unit)));
        }
    }
    if previous.is_none_or(|prev| prev.headphone != next.headphone) {
        ops.push(ReconcileOp::SetHeadphone(headphone_apply(&next.headphone)));
    }

    let prev_inputs = previous.map(|doc| doc.inputs.as_slice()).unwrap_or(&[]);
    for input in &next.inputs {
        let prev = prev_inputs.iter().find(|item| item.id == input.id);
        if let Some(prev) = prev {
            if input_desired_equal(prev, input) {
                continue;
            }
            if !crate::session::media_file_missing(prev) {
                ops.push(ReconcileOp::DestroySource { id: input.id });
            }
        }
        ops.extend(input_ops(input));
    }
    for prev in prev_inputs {
        if !next.inputs.iter().any(|item| item.id == prev.id) {
            ops.push(ReconcileOp::DestroySource { id: prev.id });
        }
    }

    let width = next.settings.default_width;
    let height = next.settings.default_height;
    let prev_scenes = previous.map(|doc| doc.scenes.as_slice()).unwrap_or(&[]);
    for scene in &next.scenes {
        let apply = scene_apply(scene, width, height);
        let anim = scene_anim_apply(scene);
        let prev = prev_scenes.iter().find(|item| item.id == scene.id);
        if !prev.is_some_and(|prev| scene_apply(prev, width, height) == apply) {
            ops.push(ReconcileOp::DefineScene(apply));
        }
        if !prev.is_some_and(|prev| scene_anim_apply(prev) == anim) {
            ops.push(ReconcileOp::DefineSceneAnim(anim));
        }
    }
    for prev in prev_scenes {
        if !next.scenes.iter().any(|item| item.id == prev.id) {
            ops.push(ReconcileOp::DestroyScene {
                id: ids::scene_gpu_id(prev.id),
            });
        }
    }

    let prev_mv = previous.map(|doc| doc.multiviews.as_slice()).unwrap_or(&[]);
    for layout in &next.multiviews {
        let op = multiview_op(layout, next, width, height);
        if prev_mv.iter().any(|prev| {
            prev.id == layout.id
                && multiview_op(prev, previous.unwrap_or(next), width, height) == op
        }) {
            continue;
        }
        ops.push(op);
    }
    for prev in prev_mv {
        if !next.multiviews.iter().any(|item| item.id == prev.id) {
            ops.push(ReconcileOp::DestroyScene {
                id: ids::multiview_gpu_id(prev.id),
            });
        }
    }

    let fallback_preview = next
        .scenes
        .first()
        .map(|scene| ids::scene_gpu_id(scene.id))
        .unwrap_or(0);
    let fallback_program = next
        .scenes
        .get(1)
        .map(|scene| ids::scene_gpu_id(scene.id))
        .unwrap_or(fallback_preview);
    for unit in &next.units {
        // Seed buses when the Mixing Unit itself is new. Stored scene IDs win
        // over the first/second-scene default when they are present.
        if !prev_units.contains(&unit.id) {
            let preview = if unit.preview_scene_id != 0 {
                ids::scene_gpu_id(unit.preview_scene_id)
            } else {
                fallback_preview
            };
            let program = if unit.program_scene_id != 0 {
                ids::scene_gpu_id(unit.program_scene_id)
            } else {
                fallback_program
            };
            ops.push(ReconcileOp::SetLiveState {
                unit_id: unit.id,
                program,
                preview,
            });
        }
        let prev_link = previous.and_then(|doc| doc.units.iter().find(|item| item.id == unit.id));
        if prev_link.is_none_or(|prev| prev.audio_link != unit.audio_link) {
            ops.push(ReconcileOp::AudioUnitLink {
                unit_id: unit.id,
                mode: match unit.audio_link {
                    AudioLinkMode::Follow => 0,
                    AudioLinkMode::Independent => 1,
                },
            });
        }
        let layers = on_air_layers(next, unit);
        let prev_layers = previous.and_then(|doc| {
            doc.units
                .iter()
                .find(|item| item.id == unit.id)
                .map(|prev| on_air_layers(doc, prev))
        });
        if prev_layers.as_ref() != Some(&layers) {
            ops.push(ReconcileOp::SetUnitOverlays {
                unit_id: unit.id,
                layers,
            });
        }
    }

    for input in &next.inputs {
        ops.push(ReconcileOp::AudioInput {
            id: input.id,
            units: input.audio_units.clone(),
            gain: input.gain,
            mute: input.mute,
        });
    }
    if previous.is_none_or(|prev| prev.headphone_copy_monitor != next.headphone_copy_monitor) {
        ops.push(ReconcileOp::HeadphoneCopyMonitor {
            enabled: next.headphone_copy_monitor,
        });
    }
    if previous.is_none_or(|prev| {
        prev.headphone_listen_kind != next.headphone_listen_kind
            || prev.headphone_listen_id != next.headphone_listen_id
    }) {
        ops.push(ReconcileOp::HeadphoneListen {
            kind: next.headphone_listen_kind,
            id: next.headphone_listen_id,
        });
    }

    let prev_outputs = previous.map(|doc| doc.outputs.as_slice()).unwrap_or(&[]);
    for output in &next.outputs {
        if output.transport == OutputTransport::Rtmp {
            continue;
        }
        if !output.enabled {
            if prev_outputs.iter().any(|item| item.id == output.id) {
                ops.push(ReconcileOp::RemoveOutput { id: output.id });
            }
            continue;
        }
        let prev = prev_outputs.iter().find(|item| item.id == output.id);
        if prev.is_some_and(|item| output_equal(item, output)) {
            continue;
        }
        if prev.is_some() {
            ops.push(ReconcileOp::RemoveOutput { id: output.id });
        }
        ops.push(ReconcileOp::AddOutput(output_apply(output)));
    }
    for prev in prev_outputs {
        if prev.transport == OutputTransport::Rtmp {
            continue;
        }
        if !next
            .outputs
            .iter()
            .any(|item| item.id == prev.id && prev.enabled)
        {
            ops.push(ReconcileOp::RemoveOutput { id: prev.id });
        }
    }
    diff_streams(previous, next, &mut ops);

    if previous.is_none_or(|prev| {
        prev.settings.vmix_api_enabled != next.settings.vmix_api_enabled
            || prev.settings.vmix_tcp_enabled != next.settings.vmix_tcp_enabled
            || prev.settings.vmix_api_port != next.settings.vmix_api_port
            || prev.settings.vmix_api_user != next.settings.vmix_api_user
            || prev.settings.vmix_api_password != next.settings.vmix_api_password
    }) {
        ops.push(ReconcileOp::ConfigureVmixApi {
            http_enabled: next.settings.vmix_api_enabled,
            tcp_enabled: next.settings.vmix_tcp_enabled,
            port: next.settings.vmix_api_port,
            user: next.settings.vmix_api_user.clone(),
            pass: next.settings.vmix_api_password.clone(),
        });
    }

    if previous.is_none_or(|prev| prev.replay != next.replay) {
        // The mixer reads "null" as "clear every Replay channel", so a
        // serialization failure must never be turned into one.
        if let Ok(json) = serde_json::to_string(&next.replay) {
            ops.push(ReconcileOp::ReplayConfigure { json });
        }
    }

    for id in prev_units {
        if !next_units.contains(&id) {
            ops.push(ReconcileOp::DestroyUnit { id });
        }
    }
    ops
}

/// Retarget PGM/PVW only when the live source disappeared from the next
/// document. Does not invent a new bus layout for settings-only replaces.
pub fn repair_live(next: &Document, live: &LiveState) -> Vec<ReconcileOp> {
    let preview = next
        .scenes
        .first()
        .map(|scene| ids::scene_gpu_id(scene.id))
        .unwrap_or(0);
    let program = next
        .scenes
        .get(1)
        .map(|scene| ids::scene_gpu_id(scene.id))
        .unwrap_or(preview);
    let mut ops = Vec::new();
    for unit in &next.units {
        let Some(state) = live.units.get(&unit.id) else {
            continue;
        };
        let next_program = if source_still_live(next, state.program_source) {
            state.program_source
        } else {
            program
        };
        let next_preview = if source_still_live(next, state.preview_source) {
            state.preview_source
        } else {
            preview
        };
        if next_program != state.program_source || next_preview != state.preview_source {
            ops.push(ReconcileOp::SetLiveState {
                unit_id: unit.id,
                program: next_program,
                preview: next_preview,
            });
        }
    }
    ops
}

fn source_still_live(doc: &Document, source: u64) -> bool {
    if source == 0 {
        return true;
    }
    if source & ids::MU_SOURCE_FLAG == ids::MU_SOURCE_FLAG {
        let unit_id = source & ids::MU_ID_MASK;
        return doc.units.iter().any(|unit| unit.id == unit_id);
    }
    // Range checks, not bit masks. A mask matches every id that happens to share
    // the bit, which is how a `0x0005_0001` Replay channel was read as a Scene
    // and had program retargeted off it on every MarkOut.
    if (ids::SCENE_BASE..ids::MULTIVIEW_BASE).contains(&source) {
        return doc
            .scenes
            .iter()
            .any(|scene| ids::scene_gpu_id(scene.id) == source);
    }
    if (ids::MULTIVIEW_BASE..ids::LABEL_BASE).contains(&source) {
        return doc
            .multiviews
            .iter()
            .any(|layout| ids::multiview_gpu_id(layout.id) == source);
    }
    doc.inputs.iter().any(|input| input.id == source)
}

fn on_air_layers(doc: &Document, unit: &crate::session::UnitDto) -> Vec<OverlayLayer> {
    unit.overlays_on_air
        .iter()
        .filter_map(|id| doc.overlays.iter().find(|slot| slot.id == *id))
        .map(|slot| OverlayLayer {
            source_id: slot.scene_gpu_id,
            x: slot.x,
            y: slot.y,
            width: slot.width,
            height: slot.height,
            crop_x: slot.crop_x,
            crop_y: slot.crop_y,
            crop_width: slot.crop_width,
            crop_height: slot.crop_height,
            opacity: slot.opacity,
            z: slot.z,
            audio_follow: slot.audio_follow,
            hidden: slot.hidden,
            label: String::new(),
            layer_id: 0,
        })
        .collect()
}

fn device_kind_code(kind: AudioDeviceKind) -> u32 {
    match kind {
        AudioDeviceKind::None => 0,
        AudioDeviceKind::Wasapi => 1,
        AudioDeviceKind::Asio => 2,
        AudioDeviceKind::CoreAudio => 3,
    }
}

fn unit_audio_apply(unit: &crate::session::UnitDto) -> UnitAudioApply {
    UnitAudioApply {
        unit_id: unit.id,
        device_kind: device_kind_code(unit.audio.device_kind),
        device_id: unit.audio.device_id.clone(),
        map_left: unit.audio.map_left,
        map_right: unit.audio.map_right,
        gain: unit.audio.gain,
        mute: unit.audio.mute,
    }
}

fn headphone_apply(bus: &crate::session::HeadphoneDto) -> HeadphoneApply {
    HeadphoneApply {
        device_kind: device_kind_code(bus.device_kind),
        device_id: bus.device_id.clone(),
        map_left: bus.map_left,
        map_right: bus.map_right,
    }
}

#[inline(never)]
pub fn apply_one<P: crate::port::MixerPort + ?Sized>(
    port: &mut P,
    next: &Document,
    op: &ReconcileOp,
    statuses: &mut Vec<crate::live::ResourceStatus>,
) -> crate::error::ControlResult<()> {
    match op {
        ReconcileOp::Settings => apply_settings(port, next),
        ReconcileOp::CreateUnit { .. }
        | ReconcileOp::ConfigureUnit { .. }
        | ReconcileOp::DestroyUnit { .. }
        | ReconcileOp::SetUnitAudio(_)
        | ReconcileOp::SetHeadphone(_) => apply_units(port, op),
        ReconcileOp::DefineGenerator(_)
        | ReconcileOp::DefineMixInput(_)
        | ReconcileOp::LoadStill { .. }
        | ReconcileOp::StartVideo(_)
        | ReconcileOp::StartDesktop(_)
        | ReconcileOp::ConnectOmt(_)
        | ReconcileOp::ConnectNdi(_)
        | ReconcileOp::ConnectDeckLink(_)
        | ReconcileOp::StartAudioCapture(_)
        | ReconcileOp::DestroySource { .. }
        | ReconcileOp::FailInput { .. } => apply_inputs(port, op, statuses),
        ReconcileOp::DefineScene(_)
        | ReconcileOp::DefineSceneAnim(_)
        | ReconcileOp::DestroyScene { .. }
        | ReconcileOp::DefineMultiview { .. } => apply_scenes(port, next, op),
        _ => apply_live(port, op, statuses),
    }
}

#[inline(never)]
fn apply_units<P: crate::port::MixerPort + ?Sized>(
    port: &mut P,
    op: &ReconcileOp,
) -> crate::error::ControlResult<()> {
    match op {
        ReconcileOp::CreateUnit { id, width, height } => port.create_unit(*id, *width, *height),
        ReconcileOp::ConfigureUnit {
            id,
            width,
            height,
            fps_num,
            fps_den,
        } => port.configure_unit(*id, *width, *height, *fps_num, *fps_den),
        ReconcileOp::DestroyUnit { id } => port.destroy_unit(*id),
        ReconcileOp::SetUnitAudio(spec) => {
            port.audio_set_unit_device(spec.clone())?;
            port.audio_set_bus_gain(spec.unit_id, spec.gain, spec.mute)
        }
        ReconcileOp::SetHeadphone(spec) => port.audio_set_headphone_device(spec.clone()),
        _ => Ok(()),
    }
}

#[inline(never)]
fn apply_inputs<P: crate::port::MixerPort + ?Sized>(
    port: &mut P,
    op: &ReconcileOp,
    statuses: &mut Vec<crate::live::ResourceStatus>,
) -> crate::error::ControlResult<()> {
    match op {
        ReconcileOp::DefineGenerator(spec) => accept_io(
            port.define_generator(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Input,
            spec.id,
        ),
        ReconcileOp::DefineMixInput(spec) => {
            port.define_mix_input(spec.clone())?;
            statuses.push(ready(crate::ids::ResourceKind::Input, spec.id));
            Ok(())
        }
        ReconcileOp::LoadStill { id, path } => accept_io(
            port.load_still(*id, path),
            statuses,
            crate::ids::ResourceKind::Input,
            *id,
        ),
        ReconcileOp::StartVideo(spec) => accept_io(
            port.video_start(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Input,
            spec.id,
        ),
        ReconcileOp::StartDesktop(spec) => accept_io(
            port.desktop_start(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Input,
            spec.id,
        ),
        ReconcileOp::ConnectOmt(spec) => accept_io(
            port.omt_connect(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Input,
            spec.id,
        ),
        ReconcileOp::ConnectNdi(spec) => accept_io(
            port.ndi_connect(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Input,
            spec.id,
        ),
        ReconcileOp::ConnectDeckLink(spec) => accept_io(
            port.decklink_connect(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Input,
            spec.id,
        ),
        ReconcileOp::StartAudioCapture(spec) => accept_io(
            port.audio_capture_start(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Input,
            spec.id,
        ),
        ReconcileOp::DestroySource { id } => port.destroy_source(*id),
        ReconcileOp::FailInput { id, message } => {
            statuses.push(failed(crate::ids::ResourceKind::Input, *id, message));
            Ok(())
        }
        _ => Ok(()),
    }
}

#[inline(never)]
fn apply_scenes<P: crate::port::MixerPort + ?Sized>(
    port: &mut P,
    next: &Document,
    op: &ReconcileOp,
) -> crate::error::ControlResult<()> {
    match op {
        ReconcileOp::DefineScene(spec) => port.define_scene(spec.clone()),
        ReconcileOp::DefineSceneAnim(spec) => port.define_scene_anim(spec.clone()),
        ReconcileOp::DestroyScene { id } => port.destroy_scene(*id),
        ReconcileOp::DefineMultiview {
            spec,
            preview_unit,
            program_unit,
        } => apply_multiview(port, next, spec, *preview_unit, *program_unit),
        _ => Ok(()),
    }
}

#[inline(never)]
fn apply_live<P: crate::port::MixerPort + ?Sized>(
    port: &mut P,
    op: &ReconcileOp,
    statuses: &mut Vec<crate::live::ResourceStatus>,
) -> crate::error::ControlResult<()> {
    match op {
        ReconcileOp::SetLiveState {
            unit_id,
            program,
            preview,
        } => port.unit_set_state(*unit_id, *program, *preview, 0.0),
        ReconcileOp::SetUnitOverlays { unit_id, layers } => {
            port.set_unit_overlays(*unit_id, layers)
        }
        ReconcileOp::AddOutput(spec) => accept_io(
            port.output_add(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Output,
            spec.id,
        ),
        ReconcileOp::RemoveOutput { id } => port.output_remove(*id),
        ReconcileOp::AddStreamEncoder(spec) => accept_io(
            port.stream_encoder_add(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Output,
            spec.id,
        ),
        ReconcileOp::RemoveStreamEncoder { id } => port.stream_encoder_remove(*id),
        ReconcileOp::StopStreamEncoderIfLive { id } => port.stream_encoder_remove(*id),
        ReconcileOp::AddStreamDestination(spec) => accept_io(
            port.stream_destination_add(spec.clone()),
            statuses,
            crate::ids::ResourceKind::Output,
            spec.id,
        ),
        ReconcileOp::RemoveStreamDestination { encoder_id, id } => {
            port.stream_destination_remove(*encoder_id, *id)
        }
        ReconcileOp::FailOutput { id, message } => {
            statuses.push(failed(crate::ids::ResourceKind::Output, *id, message));
            Ok(())
        }
        ReconcileOp::AudioInput {
            id,
            units,
            gain,
            mute,
        } => port.audio_set_input(*id, units, *gain, *mute),
        ReconcileOp::AudioUnitLink { unit_id, mode } => port.audio_set_unit_link(*unit_id, *mode),
        ReconcileOp::HeadphoneCopyMonitor { enabled } => {
            port.audio_set_headphone_copy_monitor(*enabled)
        }
        ReconcileOp::HeadphoneListen { kind, id } => port.audio_set_headphone_listen(*kind, *id),
        ReconcileOp::ConfigureVmixApi {
            http_enabled,
            tcp_enabled,
            port: api_port,
            user,
            pass,
        } => port.configure_vmix_api(*http_enabled, *tcp_enabled, *api_port, user, pass),
        ReconcileOp::ConfigureNativeApi {
            enabled,
            port: ws_port,
        } => port.configure_native_api(*enabled, *ws_port),
        // A refused configure used to be recorded as "retrying" and the new
        // document was committed anyway. Nothing retried it, so Replay Setup
        // could report success while the mixer kept the previous settings.
        ReconcileOp::ReplayConfigure { json } => port.replay_configure(json),
        _ => Ok(()),
    }
}

#[inline(never)]
fn apply_settings<P: crate::port::MixerPort + ?Sized>(
    port: &mut P,
    next: &Document,
) -> crate::error::ControlResult<()> {
    port.set_master_fps(next.settings.master_fps_num, next.settings.master_fps_den)?;
    port.set_frame_buffer(next.settings.frame_buffer_frames)?;
    port.set_rebar_optimization(next.settings.rebar_optimization)?;
    port.set_ndi_gpu_upload(next.settings.ndi_gpu_upload)?;
    port.set_bus_colors(
        [
            next.settings.preview_color.r,
            next.settings.preview_color.g,
            next.settings.preview_color.b,
        ],
        [
            next.settings.program_color.r,
            next.settings.program_color.g,
            next.settings.program_color.b,
        ],
        [
            next.settings.inactive_color.r,
            next.settings.inactive_color.g,
            next.settings.inactive_color.b,
        ],
    )
}

#[inline(never)]
fn apply_multiview<P: crate::port::MixerPort + ?Sized>(
    port: &mut P,
    next: &Document,
    spec: &crate::port::SceneApply,
    preview_unit: u64,
    program_unit: u64,
) -> crate::error::ControlResult<()> {
    port.define_scene(spec.clone())?;
    port.bind_multiview(spec.id, preview_unit, program_unit)?;
    let percent = matches!(
        next.settings.multiview_label_unit,
        crate::session::MvLabelUnit::Percent
    );
    let top = matches!(
        next.settings.multiview_label_anchor,
        crate::session::MvLabelAnchor::Top
    );
    port.set_mv_label(spec.id, next.settings.multiview_label_size, percent, top)
}

fn accept_io(
    result: crate::error::ControlResult<()>,
    statuses: &mut Vec<crate::live::ResourceStatus>,
    kind: crate::ids::ResourceKind,
    id: u64,
) -> crate::error::ControlResult<()> {
    match result {
        Ok(()) => {
            statuses.push(ready(kind, id));
            Ok(())
        }
        Err(error) if matches!(error, crate::error::ControlError::NotSupportedPlan { .. }) => {
            statuses.push(failed(kind, id, error.message()));
            Ok(())
        }
        Err(error)
            if matches!(
                error,
                crate::error::ControlError::Io { .. }
                    | crate::error::ControlError::InvalidArgument { .. }
                    | crate::error::ControlError::Unavailable { .. }
                    | crate::error::ControlError::Internal { .. }
            ) =>
        {
            statuses.push(retrying(kind, id, error.message()));
            Ok(())
        }
        Err(error) => Err(error),
    }
}

fn ready(kind: crate::ids::ResourceKind, id: u64) -> crate::live::ResourceStatus {
    crate::live::ResourceStatus {
        kind,
        id,
        phase: crate::live::ResourcePhase::Ready,
        message: String::new(),
    }
}

fn retrying(kind: crate::ids::ResourceKind, id: u64, message: &str) -> crate::live::ResourceStatus {
    crate::live::ResourceStatus {
        kind,
        id,
        phase: crate::live::ResourcePhase::Retrying,
        message: message.to_string(),
    }
}

fn failed(kind: crate::ids::ResourceKind, id: u64, message: &str) -> crate::live::ResourceStatus {
    crate::live::ResourceStatus {
        kind,
        id,
        phase: crate::live::ResourcePhase::Failed,
        message: message.to_string(),
    }
}

fn input_ops(input: &InputDto) -> Vec<ReconcileOp> {
    match input.kind {
        InputKind::Color | InputKind::Bars | InputKind::Black => {
            vec![ReconcileOp::DefineGenerator(GeneratorApply {
                id: input.id,
                bars: input.kind == InputKind::Bars,
                r: input.color_r,
                g: input.color_g,
                b: input.color_b,
                scroll: input.scroll,
                tone_hz: input.tone_hz,
                tone_level_dbfs: input.tone_level_dbfs,
            })]
        }
        InputKind::Still => vec![match crate::session::missing_media_message(input) {
            Some(message) => ReconcileOp::FailInput {
                id: input.id,
                message,
            },
            None => ReconcileOp::LoadStill {
                id: input.id,
                path: input.path_or_address.clone().unwrap_or_default(),
            },
        }],
        InputKind::Video => vec![match crate::session::missing_media_message(input) {
            Some(message) => ReconcileOp::FailInput {
                id: input.id,
                message,
            },
            None => ReconcileOp::StartVideo(VideoStartApply {
                id: input.id,
                path: input.path_or_address.clone().unwrap_or_default(),
                capture: false,
                decode_path: input.decode_path,
                loop_playback: input.video_loop,
                playing: matches!(
                    input.video_play_when,
                    VideoPlayWhen::Never | VideoPlayWhen::Always
                ),
                width: input.capture_width,
                height: input.capture_height,
                fps_num: input.capture_fps_num,
                fps_den: input.capture_fps_den,
                frame_buffer_frames: input.frame_buffer_frames,
                position_hns: 0,
            }),
        }],
        InputKind::UVC => vec![ReconcileOp::StartVideo(VideoStartApply {
            id: input.id,
            path: input.path_or_address.clone().unwrap_or_default(),
            capture: true,
            decode_path: input.decode_path,
            loop_playback: input.video_loop,
            playing: matches!(
                input.video_play_when,
                VideoPlayWhen::Never | VideoPlayWhen::Always
            ),
            width: input.capture_width,
            height: input.capture_height,
            fps_num: input.capture_fps_num,
            fps_den: input.capture_fps_den,
            frame_buffer_frames: input.frame_buffer_frames,
            position_hns: 0,
        })],
        InputKind::Desktop => vec![ReconcileOp::StartDesktop(DesktopStartApply {
            id: input.id,
            target: input.path_or_address.clone().unwrap_or_default(),
            cursor: input.desktop_cursor,
            fps_num: input.capture_fps_num,
            fps_den: input.capture_fps_den,
            frame_buffer_frames: input.frame_buffer_frames,
        })],
        InputKind::OMT => vec![ReconcileOp::ConnectOmt(live_connect(input))],
        InputKind::NDI => vec![ReconcileOp::ConnectNdi(live_connect(input))],
        InputKind::DeckLink => vec![ReconcileOp::ConnectDeckLink(live_connect(input))],
        InputKind::Mix => {
            let mut target_id = input.mix_target_id;
            let source_kind = match input.mix_source {
                MixSource::MuPreview => 1,
                MixSource::MuProgram => 2,
                MixSource::SessionMultiview => 3,
            };
            if input.mix_source == MixSource::SessionMultiview
                && target_id != 0
                && target_id < ids::MULTIVIEW_BASE
            {
                target_id = ids::multiview_gpu_id(target_id);
            }
            vec![ReconcileOp::DefineMixInput(MixInputApply {
                id: input.id,
                target_id,
                source_kind,
                delay: input.frame_buffer_frames,
            })]
        }
        InputKind::Audio => vec![ReconcileOp::StartAudioCapture(AudioCaptureApply {
            id: input.id,
            kind: match input.audio_device_kind {
                AudioDeviceKind::Wasapi => 1,
                AudioDeviceKind::Asio => 2,
                AudioDeviceKind::CoreAudio => 3,
                AudioDeviceKind::None => 0,
            },
            device_id: if input.audio_device_id.is_empty() {
                input.path_or_address.clone().unwrap_or_default()
            } else {
                input.audio_device_id.clone()
            },
            mode: match input.audio_capture_mode {
                AudioCaptureMode::Mic => 0,
                AudioCaptureMode::EndpointLoopback => 1,
                AudioCaptureMode::ProcessLoopback => 2,
            },
            map_left: input.audio_map_left,
            map_right: input.audio_map_right,
            process_exe: input.audio_process_exe.clone(),
            process_aumid: input.audio_process_aumid.clone(),
        })],
        InputKind::Replay => Vec::new(),
    }
}

pub(crate) fn omt_quality_to_abi(quality: OmtQuality) -> u32 {
    match quality {
        OmtQuality::Default => 0,
        OmtQuality::Low => 1,
        OmtQuality::Medium => 50,
        OmtQuality::High => 100,
    }
}

pub(crate) fn ndi_quality_policy_to_abi(policy: NdiQualityPolicy) -> u32 {
    // Kept in step with `eiviz_mixer::abi::NDI_QUALITY_*`.
    match policy {
        NdiQualityPolicy::ProgramPreview => 0,
        NdiQualityPolicy::Program => 1,
        NdiQualityPolicy::AlwaysFull => 2,
        NdiQualityPolicy::AlwaysReduced => 3,
    }
}

fn live_connect(input: &InputDto) -> LiveConnectApply {
    LiveConnectApply {
        id: input.id,
        address: input.path_or_address.clone().unwrap_or_default(),
        use_gpu: input.use_gpu,
        omt_decode_exact: input.kind == InputKind::OMT && input.omt_decode_exact,
        frame_buffer_frames: input.frame_buffer_frames,
        quality_or_policy: omt_quality_to_abi(input.omt_quality),
        ndi_quality_policy: ndi_quality_policy_to_abi(input.ndi_quality_policy),
        save_mode: match input.bandwidth_save {
            BandwidthSave::AlwaysLow => 0,
            BandwidthSave::NotOnProgram => 1,
            BandwidthSave::NotOnPreviewOrProgram => 2,
            BandwidthSave::AlwaysFull => 3,
        },
        keep_full_on_multiview: input.keep_full_on_multiview,
        mode: input.decklink_mode.clone(),
    }
}

fn scene_apply(scene: &SceneDto, width: u32, height: u32) -> SceneApply {
    SceneApply {
        id: ids::scene_gpu_id(scene.id),
        width,
        height,
        layers: scene
            .layers
            .iter()
            .map(|layer| OverlayLayer {
                source_id: layer.input_id,
                x: layer.x,
                y: layer.y,
                width: layer.width,
                height: layer.height,
                crop_x: layer.crop_x,
                crop_y: layer.crop_y,
                crop_width: layer.crop_width,
                crop_height: layer.crop_height,
                opacity: layer.opacity,
                z: layer.z,
                audio_follow: layer.audio_follow,
                hidden: layer.hidden,
                label: String::new(),
                layer_id: layer.layer_id,
            })
            .collect(),
        camera: camera_apply(scene.camera),
    }
}

fn scene_anim_apply(scene: &SceneDto) -> SceneAnimApply {
    SceneAnimApply {
        id: ids::scene_gpu_id(scene.id),
        states: scene
            .states
            .iter()
            .map(|state| StateApply {
                id: state.id,
                layers: state
                    .layers
                    .iter()
                    .map(|key| key_layer(scene, key))
                    .collect(),
                camera: state.camera.map(camera_apply),
                enter: motion_apply(&state.enter),
            })
            .collect(),
        sequences: scene
            .sequences
            .iter()
            .map(|sequence| SequenceApply {
                id: sequence.id,
                steps: sequence
                    .steps
                    .iter()
                    .map(|step| StepApply {
                        state_id: step.state_id,
                        motion: step.motion.as_ref().map(motion_apply),
                        hold_frames: step.hold_frames,
                        replay: step
                            .replay
                            .as_ref()
                            .map(|action| crate::port::ReplayActionApply {
                                channel: action.channel,
                                clip_uid: action.clip_uid.clone(),
                                play: action.play,
                            }),
                    })
                    .collect(),
            })
            .collect(),
    }
}

fn camera_apply(camera: crate::session::SceneCamera) -> CameraApply {
    CameraApply {
        x: camera.x,
        y: camera.y,
        zoom: camera.zoom,
    }
}

fn motion_apply(motion: &crate::session::Motion) -> MotionApply {
    MotionApply {
        duration_frames: motion.duration_frames,
        easing: motion.easing,
        bezier: motion.bezier.map(|handles| handles.as_array()),
    }
}

fn key_layer(scene: &SceneDto, key: &crate::session::LayerKey) -> OverlayLayer {
    let source = scene
        .layers
        .iter()
        .find(|layer| layer.layer_id == key.layer_id);
    OverlayLayer {
        source_id: source.map(|layer| layer.input_id).unwrap_or(0),
        x: key.geom.x,
        y: key.geom.y,
        width: key.geom.width,
        height: key.geom.height,
        crop_x: key.geom.crop_x,
        crop_y: key.geom.crop_y,
        crop_width: key.geom.crop_width,
        crop_height: key.geom.crop_height,
        opacity: key.geom.opacity,
        z: key.geom.z,
        audio_follow: source.map(|layer| layer.audio_follow).unwrap_or(true),
        hidden: source.map(|layer| layer.hidden).unwrap_or(false),
        label: String::new(),
        layer_id: key.layer_id,
    }
}

fn encode_slot(kind: MvSlotKind, source_id: u64) -> u64 {
    match kind {
        MvSlotKind::None => 0,
        MvSlotKind::Input => source_id,
        MvSlotKind::Scene => {
            if source_id < ids::SCENE_BASE {
                ids::scene_gpu_id(source_id)
            } else {
                source_id
            }
        }
        MvSlotKind::MuPreview => ids::mu_preview(source_id),
        MvSlotKind::MuProgram => ids::mu_program(source_id),
    }
}

fn tile_label(layout: &MultiviewDto, index: usize, doc: &Document) -> String {
    let Some(tile) = layout.tiles.get(index) else {
        return String::new();
    };
    if !tile.label_follow {
        return tile.label.clone();
    }
    match tile.kind {
        MvSlotKind::Input => doc
            .inputs
            .iter()
            .find(|item| item.id == tile.source_id)
            .map(|item| item.name.clone())
            .unwrap_or_default(),
        MvSlotKind::Scene => doc
            .scenes
            .iter()
            .find(|item| ids::scene_gpu_id(item.id) == tile.source_id || item.id == tile.source_id)
            .map(|item| item.name.clone())
            .unwrap_or_default(),
        MvSlotKind::MuPreview => format!(
            "PRV  {}",
            doc.units
                .iter()
                .find(|item| item.id == tile.source_id)
                .map(|item| item.name.as_str())
                .unwrap_or("")
        ),
        MvSlotKind::MuProgram => format!(
            "PGM  {}",
            doc.units
                .iter()
                .find(|item| item.id == tile.source_id)
                .map(|item| item.name.as_str())
                .unwrap_or("")
        ),
        MvSlotKind::None => String::new(),
    }
}

fn multiview_op(layout: &MultiviewDto, doc: &Document, width: u32, height: u32) -> ReconcileOp {
    let panes: Vec<MultiviewPane> = layout.template.panes();
    let layers = panes
        .iter()
        .enumerate()
        .map(|(index, pane)| {
            let tile = layout.tiles.get(index);
            OverlayLayer {
                source_id: tile
                    .map(|tile| encode_slot(tile.kind, tile.source_id))
                    .unwrap_or(0),
                x: pane.x,
                y: pane.y,
                width: pane.width,
                height: pane.height,
                crop_x: 0.0,
                crop_y: 0.0,
                crop_width: 1.0,
                crop_height: 1.0,
                opacity: 1.0,
                z: index as i32,
                audio_follow: false,
                hidden: false,
                label: tile_label(layout, index, doc),
                layer_id: 0,
            }
        })
        .collect();
    let preview = layout
        .tiles
        .iter()
        .find(|tile| tile.kind == MvSlotKind::MuPreview)
        .map(|tile| tile.source_id)
        .unwrap_or(layout.preview_unit_id)
        .max(1);
    let program = layout
        .tiles
        .iter()
        .find(|tile| tile.kind == MvSlotKind::MuProgram)
        .map(|tile| tile.source_id)
        .unwrap_or(layout.program_unit_id)
        .max(1);
    ReconcileOp::DefineMultiview {
        spec: SceneApply {
            id: ids::multiview_gpu_id(layout.id),
            width,
            height,
            layers,
            camera: CameraApply::default(),
        },
        preview_unit: preview,
        program_unit: program,
    }
}

fn output_apply(output: &OutputDto) -> OutputApply {
    let mut source_id = output.source_id;
    let source_kind = match output.source_kind {
        OutputSourceKind::Scene => 0,
        OutputSourceKind::MuPreview => 1,
        OutputSourceKind::MuProgram => 2,
        OutputSourceKind::Multiview => 3,
        OutputSourceKind::Input => 4,
    };
    if output.source_kind == OutputSourceKind::Multiview
        && source_id != 0
        && source_id < ids::MULTIVIEW_BASE
    {
        source_id = ids::multiview_gpu_id(source_id);
    } else if output.source_kind == OutputSourceKind::Scene
        && source_id != 0
        && source_id < ids::SCENE_BASE
    {
        source_id = ids::scene_gpu_id(source_id);
    }
    OutputApply {
        id: output.id,
        transport: match output.transport {
            OutputTransport::Omt => 0,
            OutputTransport::Ndi => 1,
            OutputTransport::DeckLink => 2,
            OutputTransport::Rtmp => 3,
        },
        name: output.name.clone(),
        source_kind,
        source_id,
        unit_id: output.unit_id,
        use_gpu: output.use_gpu,
        audio_unit_id: if output.source_kind == OutputSourceKind::Multiview {
            0
        } else {
            output.audio_unit_id
        },
        skip_encode_when_no_receivers: output.skip_encode_when_no_receivers,
        width: output.width,
        height: output.height,
        fps_num: output.fps_num,
        fps_den: output.fps_den,
        config: output_config_json(output),
    }
}

fn output_config_json(output: &OutputDto) -> String {
    serde_json::json!({
        "device": output.decklink_device,
        "mode": output.decklink_mode,
        "externalKey": output.decklink_external_key,
        "url": output.rtmp_url,
        "secretRef": output.rtmp_secret_ref,
    })
    .to_string()
}

fn input_desired_equal(a: &InputDto, b: &InputDto) -> bool {
    a.kind == b.kind
        && a.path_or_address == b.path_or_address
        && a.color_r == b.color_r
        && a.color_g == b.color_g
        && a.color_b == b.color_b
        && a.scroll == b.scroll
        && a.use_gpu == b.use_gpu
        && a.omt_decode_exact == b.omt_decode_exact
        && a.decode_path == b.decode_path
        && a.frame_buffer_frames == b.frame_buffer_frames
        && a.mix_target_id == b.mix_target_id
        && a.mix_source == b.mix_source
        && a.capture_width == b.capture_width
        && a.capture_height == b.capture_height
        && a.capture_fps_num == b.capture_fps_num
        && a.capture_fps_den == b.capture_fps_den
        && a.desktop_cursor == b.desktop_cursor
        && a.decklink_mode == b.decklink_mode
}

fn output_equal(a: &OutputDto, b: &OutputDto) -> bool {
    a.transport == b.transport
        && a.name == b.name
        && a.source_kind == b.source_kind
        && a.source_id == b.source_id
        && a.unit_id == b.unit_id
        && a.use_gpu == b.use_gpu
        && a.enabled == b.enabled
        && a.audio_unit_id == b.audio_unit_id
        && a.skip_encode_when_no_receivers == b.skip_encode_when_no_receivers
        && a.width == b.width
        && a.height == b.height
        && a.fps_num == b.fps_num
        && a.fps_den == b.fps_den
        && a.decklink_device == b.decklink_device
        && a.decklink_mode == b.decklink_mode
        && a.decklink_external_key == b.decklink_external_key
        && a.rtmp_url == b.rtmp_url
        && a.rtmp_secret_ref == b.rtmp_secret_ref
        && a.stream_encoder_id == b.stream_encoder_id
}

fn encoder_equal(a: &StreamEncoderDto, b: &StreamEncoderDto) -> bool {
    a.source_kind == b.source_kind
        && a.source_id == b.source_id
        && a.unit_id == b.unit_id
        && a.audio_unit_id == b.audio_unit_id
        && a.width == b.width
        && a.height == b.height
        && a.fps_num == b.fps_num
        && a.fps_den == b.fps_den
        && a.video_bitrate == b.video_bitrate
        && a.audio_bitrate == b.audio_bitrate
        && a.keyint == b.keyint
        && a.video_only == b.video_only
        && a.encoder_threads == b.encoder_threads
        && a.buffer_ms == b.buffer_ms
        && a.encoder == b.encoder
        && a.encoder_device == b.encoder_device
        && a.complexity == b.complexity
        && a.ref_frames == b.ref_frames
        && a.cabac == b.cabac
        && a.deblock == b.deblock
        && a.background_detection == b.background_detection
        && a.adaptive_quant == b.adaptive_quant
        && a.scene_change == b.scene_change
        && a.audio_delay_ms == b.audio_delay_ms
}

fn destination_equal(a: &OutputDto, b: &OutputDto) -> bool {
    a.rtmp_url == b.rtmp_url
        && a.rtmp_secret_ref == b.rtmp_secret_ref
        && a.stream_encoder_id == b.stream_encoder_id
}

fn rtmp_destination(output: &OutputDto) -> bool {
    output.transport == OutputTransport::Rtmp && output.enabled
}

fn diff_streams(previous: Option<&Document>, next: &Document, ops: &mut Vec<ReconcileOp>) {
    let prev_encoders = previous
        .map(|doc| doc.stream_encoders.as_slice())
        .unwrap_or(&[]);
    let prev_outputs = previous.map(|doc| doc.outputs.as_slice()).unwrap_or(&[]);
    let mut seen = Vec::new();
    for encoder in &next.stream_encoders {
        seen.push(encoder.id);
        let dests: Vec<&OutputDto> = next
            .outputs
            .iter()
            .filter(|output| rtmp_destination(output) && output.stream_encoder_id == encoder.id)
            .collect();
        let prev = prev_encoders.iter().find(|item| item.id == encoder.id);
        if dests.is_empty() {
            if prev.is_some() {
                remove_stream(prev_outputs, encoder.id, ops);
            }
            continue;
        }
        if prev.is_none_or(|item| !encoder_equal(item, encoder)) {
            if prev.is_some() {
                ops.push(ReconcileOp::RemoveStreamEncoder { id: encoder.id });
            }
            ops.push(ReconcileOp::AddStreamEncoder(stream_encoder_apply(encoder)));
            for dest in dests {
                ops.push(ReconcileOp::AddStreamDestination(destination_apply(dest)));
            }
            continue;
        }
        // An encoding profile may exist with no destination yet (#303). The
        // mixer never started it, so attaching a destination now has to start
        // the encoder in this same pass, or the attach fails with
        // "stream encoder is not running" and waits for a second publish.
        let was_running = prev_outputs
            .iter()
            .any(|output| rtmp_destination(output) && output.stream_encoder_id == encoder.id);
        if !was_running {
            ops.push(ReconcileOp::AddStreamEncoder(stream_encoder_apply(encoder)));
            for dest in &dests {
                ops.push(ReconcileOp::AddStreamDestination(destination_apply(dest)));
            }
            continue;
        }
        for dest in &dests {
            let prev_dest = prev_outputs.iter().find(|item| item.id == dest.id);
            if prev_dest.is_some_and(|item| rtmp_destination(item) && destination_equal(item, dest))
            {
                continue;
            }
            if prev_dest.is_some_and(rtmp_destination) {
                ops.push(ReconcileOp::RemoveStreamDestination {
                    encoder_id: encoder.id,
                    id: dest.id,
                });
            }
            ops.push(ReconcileOp::AddStreamDestination(destination_apply(dest)));
        }
        for prev_dest in prev_outputs {
            if rtmp_destination(prev_dest)
                && prev_dest.stream_encoder_id == encoder.id
                && !dests.iter().any(|item| item.id == prev_dest.id)
            {
                ops.push(ReconcileOp::RemoveStreamDestination {
                    encoder_id: encoder.id,
                    id: prev_dest.id,
                });
            }
        }
    }
    for prev in prev_encoders {
        if !seen.contains(&prev.id) {
            // The document no longer names this profile, but the row is an
            // operator asset (created on the Stream page, possibly between two
            // destinations). Only its running encoder is stopped.
            let was_running = prev_outputs
                .iter()
                .any(|output| rtmp_destination(output) && output.stream_encoder_id == prev.id);
            if was_running {
                ops.push(ReconcileOp::StopStreamEncoderIfLive { id: prev.id });
            }
        }
    }
    for output in &next.outputs {
        if rtmp_destination(output)
            && !next
                .stream_encoders
                .iter()
                .any(|encoder| encoder.id == output.stream_encoder_id)
        {
            // The mixer has no such encoder and nothing ever retries the
            // dangling reference, so report it as a final failure instead of
            // attaching a destination that keeps failing on every publish.
            // An earlier document that already carried the same dangling
            // reference already reported it.
            let previously_dangling = previous
                .map(|prev| {
                    prev.outputs.iter().any(|prev_output| {
                        rtmp_destination(prev_output)
                            && prev_output.id == output.id
                            && prev_output.stream_encoder_id == output.stream_encoder_id
                            && !prev.stream_encoders.iter().any(|prev_encoder| {
                                prev_encoder.id == prev_output.stream_encoder_id
                            })
                    })
                })
                .unwrap_or(false);
            if !previously_dangling {
                ops.push(ReconcileOp::FailOutput {
                    id: output.id,
                    message: format!(
                        "output {} needs stream encoder {}, which the session does not define",
                        output.id, output.stream_encoder_id
                    ),
                });
            }
        }
    }
}

fn remove_stream(prev_outputs: &[OutputDto], encoder_id: u64, ops: &mut Vec<ReconcileOp>) {
    for output in prev_outputs {
        if rtmp_destination(output) && output.stream_encoder_id == encoder_id {
            ops.push(ReconcileOp::RemoveStreamDestination {
                encoder_id,
                id: output.id,
            });
        }
    }
    ops.push(ReconcileOp::RemoveStreamEncoder { id: encoder_id });
}

fn stream_encoder_apply(encoder: &StreamEncoderDto) -> StreamEncoderApply {
    let mut source_id = encoder.source_id;
    if encoder.source_kind == OutputSourceKind::Multiview
        && source_id != 0
        && source_id < ids::MULTIVIEW_BASE
    {
        source_id = ids::multiview_gpu_id(source_id);
    } else if encoder.source_kind == OutputSourceKind::Scene
        && source_id != 0
        && source_id < ids::SCENE_BASE
    {
        source_id = ids::scene_gpu_id(source_id);
    }
    StreamEncoderApply {
        id: encoder.id,
        source_kind: match encoder.source_kind {
            OutputSourceKind::Scene => 0,
            OutputSourceKind::MuPreview => 1,
            OutputSourceKind::MuProgram => 2,
            OutputSourceKind::Multiview => 3,
            OutputSourceKind::Input => 4,
        },
        source_id,
        unit_id: encoder.unit_id,
        audio_unit_id: if encoder.source_kind == OutputSourceKind::Multiview {
            0
        } else {
            encoder.audio_unit_id
        },
        width: encoder.width,
        height: encoder.height,
        fps_num: encoder.fps_num,
        fps_den: encoder.fps_den,
        video_bitrate: encoder.video_bitrate,
        audio_bitrate: encoder.audio_bitrate,
        keyint: encoder.keyint,
        video_only: encoder.video_only,
        encoder_threads: encoder.encoder_threads,
        buffer_ms: encoder.buffer_ms,
        encoder: match encoder.encoder.as_str() {
            "" | "OpenH264" => 0,
            // `STREAM_ENCODER_VIDEOTOOLBOX` / `STREAM_ENCODER_MEDIAFOUNDATION`
            // in eiviz-pro-api. The code goes through unchanged: the module
            // refuses one it cannot build (VideoToolbox is macOS only,
            // MediaFoundation is Windows only), so a mismatch is an error at
            // stream start rather than a quietly different encoder doing the
            // work.
            "VideoToolbox" => 1,
            "MediaFoundation" => 2,
            _ => u32::MAX,
        },
        encoder_device: encoder.encoder_device.clone(),
        complexity: encoder.complexity,
        ref_frames: encoder.ref_frames,
        cabac: encoder.cabac,
        deblock: encoder.deblock,
        background_detection: encoder.background_detection,
        adaptive_quant: encoder.adaptive_quant,
        scene_change: encoder.scene_change,
        audio_delay_ms: encoder.audio_delay_ms,
    }
}

/// A failed attach is otherwise skipped forever: the next document compares equal
/// and `plan` emits nothing. Re-issue destination adds, and rebuild an encoder
/// whose last attempt never started — either because its own row is not ready,
/// whatever the reason it recorded, or because a destination still reports a
/// missing encoder.
pub fn reinforce_streams(
    previous: &[crate::live::ResourceStatus],
    next: &Document,
    ops: &mut Vec<ReconcileOp>,
) {
    let trouble = |id: u64| {
        previous.iter().find(|status| {
            status.kind == crate::ids::ResourceKind::Output
                && status.id == id
                && status.phase != crate::live::ResourcePhase::Ready
        })
    };
    let needs_encoder = |status: &crate::live::ResourceStatus| {
        status.message.contains("not running") || status.message.contains("not linked")
    };
    for encoder in &next.stream_encoders {
        let dests: Vec<&OutputDto> = next
            .outputs
            .iter()
            .filter(|output| rtmp_destination(output) && output.stream_encoder_id == encoder.id)
            .collect();
        if dests.is_empty() {
            continue;
        }
        let encoder_down = trouble(encoder.id).is_some()
            || dests
                .iter()
                .any(|dest| trouble(dest.id).is_some_and(needs_encoder));
        let adding_encoder = ops
            .iter()
            .any(|op| matches!(op, ReconcileOp::AddStreamEncoder(spec) if spec.id == encoder.id));
        if encoder_down && !adding_encoder {
            ops.push(ReconcileOp::RemoveStreamEncoder { id: encoder.id });
            ops.push(ReconcileOp::AddStreamEncoder(stream_encoder_apply(encoder)));
            for dest in &dests {
                ops.push(ReconcileOp::AddStreamDestination(destination_apply(dest)));
            }
            continue;
        }
        for dest in &dests {
            let adding = ops.iter().any(
                |op| matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == dest.id),
            );
            if !adding {
                ops.push(ReconcileOp::AddStreamDestination(destination_apply(dest)));
            }
        }
    }
}

fn destination_apply(output: &OutputDto) -> StreamDestinationApply {
    StreamDestinationApply {
        encoder_id: output.stream_encoder_id,
        id: output.id,
        url: output.rtmp_url.clone(),
        secret_ref: output.rtmp_secret_ref.clone(),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::session::parse;

    #[test]
    fn desktop_input_maps_to_start_desktop_and_cursor_change_restarts() {
        let src = br#"{
          "version": 2,
          "inputs": [{
            "id": 20,
            "name": "Desktop",
            "kind": "Desktop",
            "pathOrAddress": "display:0",
            "captureFpsNum": 60,
            "captureFpsDen": 1,
            "frameBufferFrames": 3
          }],
          "scenes": [],
          "units": []
        }"#;
        let doc = parse(src).unwrap();
        let ops = plan(None, &doc);
        let spec = ops
            .iter()
            .find_map(|op| match op {
                ReconcileOp::StartDesktop(spec) => Some(spec),
                _ => None,
            })
            .expect("desktop start");
        assert_eq!(spec.target, "display:0");
        assert!(spec.cursor);
        assert_eq!(spec.fps_num, 60);
        assert_eq!(spec.frame_buffer_frames, 3);

        let mut changed = doc.clone();
        changed.inputs[0].desktop_cursor = false;
        let ops = plan(Some(&doc), &changed);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::DestroySource { id: 20 }))
        );
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::StartDesktop(spec) if !spec.cursor))
        );
    }

    #[test]
    fn cold_apply_creates_graph_in_order() {
        let src = br#"{
          "version": 2,
          "inputs": [{ "id": 2, "name": "Bars", "kind": "Bars" }],
          "scenes": [{ "id": 1, "name": "Scene 1", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] }],
          "units": [{ "id": 1, "name": "MU 1" }]
        }"#;
        let doc = parse(src).unwrap();
        let ops = plan(None, &doc);
        assert!(matches!(ops.first(), Some(ReconcileOp::Settings)));
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::CreateUnit { id: 1, .. }))
        );
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::DefineGenerator(_)))
        );
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::DefineScene(_)))
        );
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::SetLiveState { .. }))
        );
    }

    #[test]
    fn cold_apply_uses_stored_preview_program() {
        let src = br#"{
          "version": 2,
          "inputs": [{ "id": 2, "name": "Bars", "kind": "Bars" }],
          "scenes": [
            { "id": 1, "name": "Scene 1", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] },
            { "id": 2, "name": "Scene 2", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] }
          ],
          "units": [{ "id": 1, "name": "MU 1", "previewSceneId": 2, "programSceneId": 1 }]
        }"#;
        let doc = parse(src).unwrap();
        let ops = plan(None, &doc);
        assert!(ops.iter().any(|op| matches!(
            op,
            ReconcileOp::SetLiveState {
                unit_id: 1,
                program,
                preview,
            } if *program == ids::scene_gpu_id(1) && *preview == ids::scene_gpu_id(2)
        )));
    }

    #[test]
    fn reapply_same_document_skips_input_restart() {
        let src = br#"{
          "version": 2,
          "inputs": [{ "id": 2, "name": "Bars", "kind": "Bars" }],
          "scenes": [{ "id": 1, "name": "Scene 1", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] }],
          "units": [{ "id": 1, "name": "MU 1" }]
        }"#;
        let doc = parse(src).unwrap();
        let ops = plan(Some(&doc), &doc);
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::DefineGenerator(_)))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::DestroySource { .. }))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::SetLiveState { .. }))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::StartVideo(_)))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::DefineScene(_)))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::ConfigureUnit { .. }))
        );
    }

    #[test]
    fn settings_only_replace_keeps_live_and_media() {
        let src = br#"{
          "version": 2,
          "inputs": [{ "id": 10, "name": "Clip", "kind": "Video", "pathOrAddress": "clip.mp4" }],
          "scenes": [
            { "id": 1, "name": "Scene 1", "layers": [{ "inputId": 10, "width": 1, "height": 1 }] },
            { "id": 2, "name": "Scene 2", "layers": [{ "inputId": 10, "width": 1, "height": 1 }] }
          ],
          "units": [{ "id": 1, "name": "MU 1" }]
        }"#;
        let doc = parse(src).unwrap();
        let mut next = doc.clone();
        next.settings.vmix_api_port = 9099;
        let ops = plan(Some(&doc), &next);
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::SetLiveState { .. }))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::StartVideo(_)))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::DestroySource { .. }))
        );
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::ConfigureVmixApi { port: 9099, .. }))
        );
    }

    #[test]
    fn missing_still_is_failed_not_loaded() {
        let src = br#"{
          "version": 2,
          "inputs": [{ "id": 2, "name": "Card", "kind": "Still", "pathOrAddress": "/no/such/card.png" }],
          "scenes": [{ "id": 1, "name": "Scene 1", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] }],
          "units": [{ "id": 1, "name": "MU 1" }]
        }"#;
        let doc = parse(src).unwrap();
        let ops = plan(None, &doc);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::FailInput { id: 2, .. }))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::LoadStill { .. }))
        );
    }

    #[test]
    fn mix_session_multiview_promotes_layout_id() {
        let src = br#"{
          "version": 2,
          "inputs": [
            { "id": 2, "name": "Bars", "kind": "Bars" },
            { "id": 20, "name": "MV", "kind": "Mix", "mixSource": "SessionMultiview", "mixTargetId": 1 }
          ],
          "scenes": [{ "id": 1, "name": "Scene 1", "layers": [{ "inputId": 20, "width": 1, "height": 1 }] }],
          "units": [{ "id": 1, "name": "MU 1" }],
          "multiviews": [{ "id": 1, "name": "MV 1" }]
        }"#;
        let doc = parse(src).unwrap();
        let ops = plan(None, &doc);
        assert!(ops.iter().any(|op| matches!(
            op,
            ReconcileOp::DefineMixInput(spec)
                if spec.id == 20
                    && spec.source_kind == 3
                    && spec.target_id == ids::multiview_gpu_id(1)
        )));
    }

    #[test]
    fn omt_quality_maps_to_mixer_abi_values() {
        assert_eq!(omt_quality_to_abi(OmtQuality::Default), 0);
        assert_eq!(omt_quality_to_abi(OmtQuality::Low), 1);
        assert_eq!(omt_quality_to_abi(OmtQuality::Medium), 50);
        assert_eq!(omt_quality_to_abi(OmtQuality::High), 100);
        for (label, expected) in [("Default", 0u32), ("Low", 1), ("Medium", 50), ("High", 100)] {
            let src = format!(
                r#"{{
                  "version": 2,
                  "inputs": [{{
                    "id": 10,
                    "name": "Cam",
                    "kind": "Omt",
                    "pathOrAddress": "omt://studio/cam",
                    "omtQuality": "{label}"
                  }}],
                  "scenes": [{{ "id": 1, "name": "Scene 1", "layers": [{{ "inputId": 10, "width": 1, "height": 1 }}] }}],
                  "units": [{{ "id": 1, "name": "MU 1" }}]
                }}"#
            );
            let doc = parse(src.as_bytes()).unwrap();
            let ops = plan(None, &doc);
            assert!(
                ops.iter().any(|op| matches!(
                    op,
                    ReconcileOp::ConnectOmt(spec)
                        if spec.id == 10 && spec.quality_or_policy == expected
                )),
                "omtQuality {label} should map to ABI {expected}"
            );
        }
    }

    #[test]
    fn ndi_quality_policy_reaches_the_connect_op() {
        assert_eq!(
            ndi_quality_policy_to_abi(NdiQualityPolicy::ProgramPreview),
            0
        );
        assert_eq!(ndi_quality_policy_to_abi(NdiQualityPolicy::Program), 1);
        assert_eq!(ndi_quality_policy_to_abi(NdiQualityPolicy::AlwaysFull), 2);
        assert_eq!(
            ndi_quality_policy_to_abi(NdiQualityPolicy::AlwaysReduced),
            3
        );
        for (label, expected) in [
            ("programPreview", 0u32),
            ("program", 1),
            ("alwaysFull", 2),
            ("alwaysReduced", 3),
        ] {
            let src = format!(
                r#"{{
                  "version": 2,
                  "inputs": [{{
                    "id": 10,
                    "name": "Cam",
                    "kind": "NDI",
                    "pathOrAddress": "CAM 1",
                    "ndiQualityPolicy": "{label}"
                  }}],
                  "scenes": [{{ "id": 1, "name": "Scene 1", "layers": [{{ "inputId": 10, "width": 1, "height": 1 }}] }}],
                  "units": [{{ "id": 1, "name": "MU 1" }}]
                }}"#
            );
            let doc = parse(src.as_bytes()).unwrap();
            let ops = plan(None, &doc);
            assert!(
                ops.iter().any(|op| matches!(
                    op,
                    ReconcileOp::ConnectNdi(spec)
                        if spec.id == 10 && spec.ndi_quality_policy == expected
                )),
                "ndiQualityPolicy {label} should map to ABI {expected}"
            );
        }
    }

    #[test]
    fn ndi_quality_policy_defaults_to_program_preview() {
        let src = br#"{
          "version": 2,
          "inputs": [{
            "id": 10,
            "name": "Cam",
            "kind": "NDI",
            "pathOrAddress": "CAM 1"
          }],
          "scenes": [{ "id": 1, "name": "Scene 1", "layers": [{ "inputId": 10, "width": 1, "height": 1 }] }],
          "units": [{ "id": 1, "name": "MU 1" }]
        }"#;
        let doc = parse(src).unwrap();
        let ops = plan(None, &doc);
        assert!(ops.iter().any(|op| matches!(
            op,
            ReconcileOp::ConnectNdi(spec)
                if spec.id == 10 && spec.ndi_quality_policy == 0
        )));
    }

    #[test]
    fn omt_decode_exact_reaches_the_connect_op() {
        let src = br#"{
          "version": 2,
          "inputs": [
            {
              "id": 10,
              "name": "Cam",
              "kind": "Omt",
              "pathOrAddress": "omt://studio/cam",
              "useGpu": true,
              "omtDecodeExact": true
            },
            {
              "id": 11,
              "name": "Cam fast",
              "kind": "Omt",
              "pathOrAddress": "omt://studio/cam2",
              "useGpu": true
            }
          ],
          "scenes": [{ "id": 1, "name": "Scene 1", "layers": [{ "inputId": 10, "width": 1, "height": 1 }] }],
          "units": [{ "id": 1, "name": "MU 1" }]
        }"#;
        let doc = parse(src).unwrap();
        let ops = plan(None, &doc);
        let exact = |id: u64| {
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::ConnectOmt(spec) if spec.id == id && spec.omt_decode_exact)
            })
        };
        assert!(exact(10), "input 10 asked for the exact GPU decode path");
        assert!(!exact(11), "input 11 left it at the fast default");
    }

    #[test]
    fn repair_live_retargets_deleted_program_scene() {
        let src = br#"{
          "version": 2,
          "inputs": [{ "id": 2, "name": "Bars", "kind": "Bars" }],
          "scenes": [{ "id": 1, "name": "Scene 1", "layers": [{ "inputId": 2, "width": 1, "height": 1 }] }],
          "units": [{ "id": 1, "name": "MU 1" }]
        }"#;
        let doc = parse(src).unwrap();
        let mut live = crate::live::LiveState::default();
        live.units.insert(
            1,
            crate::live::UnitLiveState {
                program_source: ids::scene_gpu_id(2),
                preview_source: ids::scene_gpu_id(1),
                ..crate::live::UnitLiveState::default()
            },
        );
        let ops = repair_live(&doc, &live);
        assert!(ops.iter().any(|op| matches!(
            op,
            ReconcileOp::SetLiveState {
                unit_id: 1,
                program,
                preview
            } if *program == ids::scene_gpu_id(1) && *preview == ids::scene_gpu_id(1)
        )));
    }

    #[test]
    fn incomplete_or_offline_io_does_not_abort_session() {
        let mut statuses = Vec::new();
        for error in [
            crate::error::ControlError::invalid("RTMP output requires a url"),
            crate::error::ControlError::invalid("DeckLink output needs a device"),
            crate::error::ControlError::io("DeckLink device 'eiviz-out' was not found"),
            crate::error::ControlError::from_abi(4, "device"),
            crate::error::ControlError::unavailable("DeckLink is not linked in this build"),
            crate::error::ControlError::not_supported_plan("1080p60 exceeds this plan"),
        ] {
            accept_io(
                Err(error),
                &mut statuses,
                crate::ids::ResourceKind::Output,
                102,
            )
            .expect("live I/O must stay on the session");
        }
        assert_eq!(statuses.len(), 6);
        assert!(
            statuses
                .iter()
                .all(|status| status.phase != crate::live::ResourcePhase::Ready)
        );
    }

    fn rtmp_doc(name: &str, url: &str) -> Document {
        let json = format!(
            r#"{{
              "version": 2,
              "inputs": [{{ "id": 2, "name": "Bars", "kind": "Bars" }}],
              "scenes": [{{ "id": 1, "name": "Scene 1", "layers": [{{ "inputId": 2, "width": 1, "height": 1 }}] }}],
              "units": [{{ "id": 1, "name": "MU 1" }}],
              "streamEncoders": [{{
                "id": 1, "name": "Encode 1", "sourceKind": "MuProgram", "unitId": 1,
                "videoBitrate": 6000000, "audioBitrate": 128000, "keyint": 120,
                "width": 1920, "height": 1080, "fpsNum": 60000, "fpsDen": 1001
              }}],
              "outputs": [{{
                "id": 102, "name": "{name}", "transport": "Rtmp", "enabled": true,
                "streamEncoderId": 1, "rtmpUrl": "{url}"
              }}, {{
                "id": 103, "name": "local", "transport": "Rtmp", "enabled": true,
                "streamEncoderId": 1, "rtmpUrl": "rtmp://127.0.0.1/live"
              }}]
            }}"#
        );
        parse(json.as_bytes()).unwrap()
    }

    #[test]
    fn disabling_one_destination_keeps_the_encoder_and_the_other() {
        let prev = rtmp_doc("youtube", "rtmp://example/live");
        let mut next = rtmp_doc("youtube", "rtmp://example/live");
        next.outputs[0].enabled = false;
        let ops = plan(Some(&prev), &next);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamDestination { id: 102, .. }))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamEncoder { .. }))
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamDestination { id: 103, .. }))
        );
    }

    #[test]
    fn an_explicit_video_toolbox_profile_maps_to_encoder_one() {
        let mut doc = rtmp_doc("youtube", "rtmp://example/live");
        doc.stream_encoders[0].encoder = "VideoToolbox".into();
        let ops = plan(None, &doc);
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamEncoder(spec) if spec.encoder == 1)
            }),
            "{ops:?}"
        );
    }

    #[test]
    fn changing_the_encode_profile_rebuilds_the_encoder() {
        let prev = rtmp_doc("youtube", "rtmp://example/live");
        let mut next = rtmp_doc("youtube", "rtmp://example/live");
        next.stream_encoders[0].video_bitrate = 4_000_000;
        let ops = plan(Some(&prev), &next);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamEncoder { id: 1 }))
        );
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::AddStreamEncoder(spec) if spec.id == 1 && spec.video_bitrate == 4_000_000))
        );
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 102)
            })
        );
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 103)
            })
        );
    }

    #[test]
    fn republish_reattaches_a_destination_that_failed_to_start() {
        let doc = rtmp_doc("youtube", "rtmp://example/live");
        let mut ops = plan(Some(&doc), &doc);
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::AddStreamDestination(_)))
        );
        let failed = vec![crate::live::ResourceStatus {
            kind: crate::ids::ResourceKind::Output,
            id: 102,
            phase: crate::live::ResourcePhase::Retrying,
            message: "RTMP secret 'stream-102' is not set".into(),
        }];
        reinforce_streams(&failed, &doc, &mut ops);
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 102)
            })
        );
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 103)
            })
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamEncoder { .. }))
        );
    }

    #[test]
    fn missing_encoder_is_rebuilt_on_the_next_publish() {
        let doc = rtmp_doc("youtube", "rtmp://example/live");
        let mut ops = plan(Some(&doc), &doc);
        let failed = vec![crate::live::ResourceStatus {
            kind: crate::ids::ResourceKind::Output,
            id: 102,
            phase: crate::live::ResourcePhase::Retrying,
            message: "stream encoder is not running".into(),
        }];
        reinforce_streams(&failed, &doc, &mut ops);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::AddStreamEncoder(spec) if spec.id == 1))
        );
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 102)
            })
        );
    }

    #[test]
    fn attaching_a_destination_starts_the_idle_profile_in_the_same_publish() {
        // The session holds a profile with no destination: nothing is running.
        let idle = Document {
            stream_encoders: Vec::new(),
            outputs: Vec::new(),
            ..rtmp_doc("youtube", "rtmp://example/live")
        };
        let live = rtmp_doc("youtube", "rtmp://example/live");
        let mut prev = idle.clone();
        prev.stream_encoders = live.stream_encoders.clone();
        let ops = plan(Some(&prev), &live);
        let encoder = ops
            .iter()
            .position(|op| matches!(op, ReconcileOp::AddStreamEncoder(spec) if spec.id == 1));
        let destination = ops
            .iter()
            .position(|op| matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 102));
        assert!(encoder.is_some(), "{ops:?}");
        assert!(destination.is_some(), "{ops:?}");
        assert!(
            encoder < destination,
            "the encoder starts before its destination attaches: {ops:?}"
        );
    }

    #[test]
    fn picking_a_different_encoder_device_rebuilds_the_encoder() {
        let prev = rtmp_doc("youtube", "rtmp://example/live");
        let mut next = rtmp_doc("youtube", "rtmp://example/live");
        next.stream_encoders[0].encoder = "MediaFoundation".into();
        next.stream_encoders[0].encoder_device = "NVIDIA NVENC H.264 Encoder".into();
        let ops = plan(Some(&prev), &next);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamEncoder { id: 1 })),
            "{ops:?}"
        );
        assert!(
            ops.iter().any(|op| matches!(
                op,
                ReconcileOp::AddStreamEncoder(spec)
                    if spec.encoder == 2
                        && spec.encoder_device == "NVIDIA NVENC H.264 Encoder"
            )),
            "{ops:?}"
        );
        // The same device again keeps the running encoder.
        let ops = plan(Some(&next), &next);
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamEncoder { .. })),
            "{ops:?}"
        );
    }

    #[test]
    fn an_encoder_failure_for_any_reason_is_rebuilt_on_the_next_publish() {
        let doc = rtmp_doc("youtube", "rtmp://example/live");
        let mut ops = plan(Some(&doc), &doc);
        let failed = vec![crate::live::ResourceStatus {
            kind: crate::ids::ResourceKind::Output,
            id: 1,
            phase: crate::live::ResourcePhase::Retrying,
            message: "stream encoder needs both sides of the picture size and frame rate: 1920x0 at 60x0; fill both or leave both at auto".into(),
        }];
        reinforce_streams(&failed, &doc, &mut ops);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamEncoder { id: 1 })),
            "{ops:?}"
        );
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::AddStreamEncoder(spec) if spec.id == 1)),
            "{ops:?}"
        );
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 102)
            }),
            "{ops:?}"
        );
    }

    #[test]
    fn a_mediafoundation_encoder_maps_to_the_mediafoundation_code() {
        let mut doc = rtmp_doc("youtube", "rtmp://example/live");
        doc.stream_encoders[0].encoder = "MediaFoundation".into();
        let ops = plan(None, &doc);
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamEncoder(spec) if spec.encoder == 2)
            }),
            "{ops:?}"
        );
    }

    #[test]
    fn a_destination_without_an_encoder_fails_once_instead_of_retrying() {
        let mut doc = rtmp_doc("youtube", "rtmp://example/live");
        doc.outputs[0].stream_encoder_id = 9;
        let ops = plan(None, &doc);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::FailOutput { id: 102, .. })),
            "{ops:?}"
        );
        assert!(
            !ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 102)
            }),
            "{ops:?}"
        );
        let ops = plan(Some(&doc), &doc);
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::FailOutput { id: 102, .. })),
            "{ops:?}"
        );
        assert!(
            !ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec) if spec.id == 102)
            }),
            "{ops:?}"
        );
        // Naming a defined encoder again restores the ordinary attach, and the
        // stale reference is removed first so the mixer never holds both.
        let ops = plan(Some(&doc), &rtmp_doc("youtube", "rtmp://example/live"));
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamDestination { id: 102, .. })),
            "{ops:?}"
        );
        assert!(
            ops.iter().any(|op| {
                matches!(op, ReconcileOp::AddStreamDestination(spec)
                        if spec.id == 102 && spec.encoder_id == 1)
            }),
            "{ops:?}"
        );
        assert!(
            !ops.iter()
                .any(|op| matches!(op, ReconcileOp::FailOutput { .. })),
            "{ops:?}"
        );
    }

    #[test]
    fn no_enabled_destination_stops_the_encoder() {
        let prev = rtmp_doc("youtube", "rtmp://example/live");
        let mut next = rtmp_doc("youtube", "rtmp://example/live");
        next.outputs[0].enabled = false;
        next.outputs[1].enabled = false;
        let ops = plan(Some(&prev), &next);
        assert!(
            ops.iter()
                .any(|op| matches!(op, ReconcileOp::RemoveStreamEncoder { id: 1 }))
        );
    }
}

#[cfg(test)]
mod encoder_apply_tests {
    use super::*;
    use crate::session::parse;

    /// A document session test already builds; the encoder name is all this test
    /// changes.
    fn encoder_doc(name: &str) -> crate::session::Document {
        let text = format!(
            r#"{{
              "version": 2,
              "inputs": [{{ "id": 2, "name": "Bars", "kind": "Bars" }}],
              "scenes": [{{ "id": 1, "name": "Scene 1", "layers": [{{ "inputId": 2, "width": 1, "height": 1 }}] }}],
              "units": [{{ "id": 1, "name": "MU 1" }}],
              "streamEncoders": [{{ "id": 1, "name": "YT", "sourceKind": "MuProgram", "unitId": 1, "encoder": "{name}" }}]
            }}"#
        );
        parse(text.as_bytes()).unwrap()
    }

    /// The encoder name arrives as the session's string and goes out as the
    /// module's stream code. VideoToolbox reaches the module as its code: the
    /// module refuses one it cannot build, so the ask is never silently switched
    /// to OpenH264, and an unknown name still stops the stream from starting.
    #[test]
    fn the_encoder_name_maps_to_its_stream_code() {
        let empty = encoder_doc("");
        assert_eq!(stream_encoder_apply(&empty.stream_encoders[0]).encoder, 0);
        let openh264 = encoder_doc("OpenH264");
        assert_eq!(
            stream_encoder_apply(&openh264.stream_encoders[0]).encoder,
            0
        );
        let videotoolbox = encoder_doc("VideoToolbox");
        assert_eq!(
            stream_encoder_apply(&videotoolbox.stream_encoders[0]).encoder,
            1,
            "VideoToolbox passes through as its own code"
        );
        let unknown = encoder_doc("Av1");
        assert_eq!(
            stream_encoder_apply(&unknown.stream_encoders[0]).encoder,
            u32::MAX,
            "an unknown encoder builds no stream at all"
        );
    }
}
