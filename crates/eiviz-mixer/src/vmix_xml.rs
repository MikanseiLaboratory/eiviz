//! Flatten eiviz session + live buses into a vMix `Vmix` document.

use std::collections::HashMap;

use vmix_core::{
    Audio, AudioBus, Dynamic, Input, InputOverlay, Inputs, Mix, Output, Outputs, Overlays,
    OverlaysOverlay, Position, ReplayCamera, ReplayChannel, ReplayEvent, ReplayEventList,
    ReplayEvents, State, Transition, Transitions, Vmix,
};

use crate::abi::{DURATION_FRAMES, DURATION_MS, SCENE_BASE, TRANSITION_FADE};
use crate::session::replay::channel_letter;
use crate::session::{Document, InputKind, TransitionPreset};

pub(crate) const VERSION: &str = "0.4.0";
const EDITION: &str = "eiviz";

#[derive(Debug, Clone)]
pub struct UnitLive {
    pub program_source: u64,
    pub preview_source: u64,
    pub overlay_sources: Vec<u64>,
}

#[derive(Debug, Clone, Default)]
pub struct LiveSnapshot {
    pub units: HashMap<u64, UnitLive>,
    /// What the replay recorder and its channels are doing, for the `<replay>`
    /// node on a Replay input. Panels such as Bitfocus Companion read these
    /// attributes as feedback, so an empty node leaves them at their defaults.
    pub replay: ReplayLive,
}

/// Recorder state and per-channel transport state, keyed by channel index. The
/// document's Replay inputs are the channels: the first is A, the second B.
#[derive(Debug, Clone, Default)]
pub struct ReplayLive {
    pub recording: bool,
    pub channels: HashMap<u32, ReplayChannelLive>,
}

#[derive(Debug, Clone, Default)]
pub struct ReplayChannelLive {
    /// The channel's transport is running. Part of the replay live state the
    /// engine publishes; the XML node does not carry it yet.
    #[allow(dead_code)]
    pub playing: bool,
    /// The transport is following the recording edge (the "Live" position).
    pub live: bool,
    /// Played speed in milli of normal, so 500 is half speed.
    pub speed_milli: i32,
    /// Frame the channel's playhead sits on, on the recording's timeline.
    pub position_frame: u64,
    /// Angle of the clip on air. 0 when nothing is playing.
    pub angle_id: u32,
}

#[derive(Debug, Clone)]
pub struct FlatInput {
    pub number: u32,
    pub key: String,
    pub title: String,
    pub input_type: String,
    pub source_id: u64,
    pub is_scene: bool,
    pub overlays: Vec<InputOverlay>,
}

#[derive(Debug, Clone)]
pub struct FlatMap {
    pub inputs: Vec<FlatInput>,
}

impl FlatMap {
    pub fn build(doc: &Document) -> Self {
        let mut inputs = Vec::new();
        let mut number = 1u32;
        let key_by_input_id: HashMap<u64, String> = doc
            .inputs
            .iter()
            .map(|input| (input.id, guid_or_fallback(&input.guid, input.id, false)))
            .collect();
        for scene in &doc.scenes {
            let mut overlays = Vec::new();
            for (index, layer) in scene.layers.iter().enumerate() {
                let Some(key) = key_by_input_id.get(&layer.input_id) else {
                    continue;
                };
                overlays.push(InputOverlay {
                    index: index.to_string(),
                    key: key.clone(),
                    position: Some(Position {
                        pan_x: None,
                        pan_y: None,
                        zoom_x: None,
                        zoom_y: None,
                        x: Some(layer.x.to_string()),
                        y: Some(layer.y.to_string()),
                        width: Some(layer.width.to_string()),
                        height: Some(layer.height.to_string()),
                    }),
                });
            }
            inputs.push(FlatInput {
                number,
                key: guid_or_fallback(&scene.guid, scene.id, true),
                title: title_or_fallback(&scene.name, scene.id, true),
                input_type: "Blank".into(),
                source_id: SCENE_BASE | scene.id,
                is_scene: true,
                overlays,
            });
            number += 1;
        }
        for input in &doc.inputs {
            inputs.push(FlatInput {
                number,
                key: guid_or_fallback(&input.guid, input.id, false),
                title: title_or_fallback(&input.name, input.id, false),
                input_type: input_type(input.kind),
                source_id: input.id,
                is_scene: false,
                overlays: Vec::new(),
            });
            number += 1;
        }
        Self { inputs }
    }

    pub fn by_number(&self, number: u32) -> Option<&FlatInput> {
        self.inputs.iter().find(|input| input.number == number)
    }

    pub fn by_source(&self, source_id: u64) -> Option<&FlatInput> {
        self.inputs
            .iter()
            .find(|input| input.source_id == source_id)
    }

    pub fn resolve_input(&self, raw: &str) -> Result<Option<&FlatInput>, String> {
        if raw.is_empty() {
            return Ok(None);
        }
        if raw == "0" || raw == "-1" {
            return Ok(None);
        }
        if let Ok(number) = raw.parse::<u32>()
            && number > 0
        {
            return self
                .by_number(number)
                .map(Some)
                .ok_or_else(|| format!("unknown Input {raw}"));
        }
        if let Some(found) = self.inputs.iter().find(|input| input.key == raw) {
            return Ok(Some(found));
        }
        if let Some(found) = self.inputs.iter().find(|input| input.title == raw) {
            return Ok(Some(found));
        }
        Err(format!("unknown Input {raw}"))
    }

    pub fn resolve_scene(&self, raw: &str) -> Result<&FlatInput, String> {
        let input = self
            .resolve_input(raw)?
            .ok_or_else(|| format!("unknown Input {raw}"))?;
        if !input.is_scene {
            return Err(format!("Input {raw} is not a Scene"));
        }
        Ok(input)
    }
}

pub fn resolve_mix(doc: &Document, raw: Option<&str>) -> Result<u64, String> {
    let Some(raw) = raw.filter(|value| !value.is_empty()) else {
        return default_unit_id(doc).ok_or_else(|| "no Mixing Unit".into());
    };
    if raw == "0" {
        return default_unit_id(doc).ok_or_else(|| "no Mixing Unit".into());
    }
    let index = raw
        .parse::<usize>()
        .map_err(|_| format!("invalid Mix {raw}"))?;
    if index == 0 {
        return default_unit_id(doc).ok_or_else(|| "no Mixing Unit".into());
    }
    doc.units
        .get(index - 1)
        .map(|unit| unit.id)
        .ok_or_else(|| format!("unknown Mix {raw}"))
}

fn default_unit_id(doc: &Document) -> Option<u64> {
    if doc.selected_unit_id != 0 && doc.units.iter().any(|unit| unit.id == doc.selected_unit_id) {
        return Some(doc.selected_unit_id);
    }
    doc.units.first().map(|unit| unit.id)
}

pub fn fade_duration_ms(transitions: &[TransitionPreset], fps_num: u32, fps_den: u32) -> u32 {
    let preset = transitions
        .iter()
        .find(|item| item.kind == TRANSITION_FADE)
        .or_else(|| transitions.first());
    match preset {
        Some(preset) => preset_duration_ms(preset, fps_num, fps_den),
        None => 1000,
    }
}

pub fn preset_duration_ms(preset: &TransitionPreset, fps_num: u32, fps_den: u32) -> u32 {
    if preset.duration_unit == DURATION_MS {
        return preset.duration_value.max(1);
    }
    if preset.duration_unit == DURATION_FRAMES || preset.duration_unit == 0 {
        let fps = if fps_den == 0 {
            60.0
        } else {
            fps_num as f32 / fps_den as f32
        };
        let fps = if fps <= 0.0 { 60.0 } else { fps };
        return ((preset.duration_value.max(1) as f32) * 1000.0 / fps).round() as u32;
    }
    preset.duration_value.max(1)
}

pub fn render_xml(doc: &Document, live: &LiveSnapshot) -> Result<String, String> {
    let vmix = build_vmix(doc, live);
    let xml = vmix_core::to_string(&vmix).map_err(|error| error.to_string())?;
    Ok(sanitize_vmix_xml(
        xml.replace("<Vmix>", "<vmix>")
            .replace("</Vmix>", "</vmix>"),
    ))
}

/// `vmix-core::to_string` writes empty attributes for `None`. `from_str` rejects those.
fn sanitize_vmix_xml(xml: String) -> String {
    drop_absent_elements(strip_empty_attributes(xml))
}

/// Elements `vmix-core` writes as an empty tag when their value is absent. vMix omits
/// them instead, and a controller would read the empty text as a real answer: an input
/// with no Replay session must not look like it has one, and an unknown `nowTimecode`
/// must not read as a timecode of `""`.
fn drop_absent_elements(xml: String) -> String {
    let mut out = xml;
    for tag in [
        "preset",
        "list",
        "replay",
        "crop",
        "outputs",
        "nowTimecode",
        "busA",
        "busB",
        "busC",
        "busD",
        "busE",
        "busF",
        "busG",
    ] {
        out = out.replace(&format!("<{tag}/>"), "");
    }
    out.replace("<position/>", "")
}

/// The `<replay>` document vMix 30 answers `GET /ReplayAPI` with. `Replay Input not
/// found` is vMix's own answer when the session has nowhere to replay from, and the
/// error the vmix-rs client expects to see; the HTTP layer turns it into a 500.
pub fn render_replay_xml(doc: &Document, live: &LiveSnapshot) -> Result<String, String> {
    require_replay_input(doc)?;
    let replay = replay_document(doc, &live.replay, true);
    let xml = vmix_core::quick_xml::se::to_string_with_root("replay", &replay)
        .map_err(|error| error.to_string())?;
    Ok(drop_absent_elements(strip_empty_attributes(xml)))
}

/// The `<events>` document vMix 30 answers `GET /ReplayEventsAPI` with: twenty event
/// lists, of which eiviz files everything into the first one.
pub fn render_replay_events_xml(doc: &Document) -> Result<String, String> {
    require_replay_input(doc)?;
    let replay = doc.replay.as_ref();
    let (fps_num, fps_den) = replay_fps(replay);
    // One description and one selection flag per camera angle, the way vMix lays an
    // event out. An event is a range on the recording, so every angle has it.
    let angles: Vec<&crate::session::replay::AngleDto> = replay
        .map(|replay| replay.angles.iter().collect())
        .unwrap_or_default();
    let event = replay
        .map(|replay| {
            replay
                .events
                .iter()
                .map(|item| ReplayEvent {
                    in_point: replay_timecode(item.in_frame, fps_num, fps_den, '.'),
                    out_point: replay_timecode(item.out_frame, fps_num, fps_den, '.'),
                    description: angles
                        .iter()
                        .map(|angle| {
                            if angle.name.trim().is_empty() {
                                "-".to_string()
                            } else {
                                angle.name.clone()
                            }
                        })
                        .collect(),
                    selected_angles: vec![true; angles.len()],
                    id: item.id.to_string(),
                    // -1 is vMix's "the last/current speed", the only one an event
                    // filed by eiviz has: the speed belongs to the channel, not the mark.
                    speed: "-1".into(),
                })
                .collect()
        })
        .unwrap_or_default();
    let mut lists = Vec::with_capacity(20);
    lists.push(ReplayEventList {
        number: "1".into(),
        name: String::new(),
        event,
    });
    for number in 2..=20 {
        lists.push(ReplayEventList {
            number: number.to_string(),
            name: String::new(),
            event: Vec::new(),
        });
    }
    let events = ReplayEvents { list: lists };
    vmix_core::quick_xml::se::to_string_with_root("events", &events)
        .map_err(|error| error.to_string())
}

/// vMix refuses both Replay endpoints with the same message when the session has no
/// Replay input, which is also when there is nothing to describe.
fn require_replay_input(doc: &Document) -> Result<(), String> {
    if doc
        .inputs
        .iter()
        .any(|input| input.kind == InputKind::Replay)
    {
        return Ok(());
    }
    Err("Replay Input not found".into())
}

/// Drops every `attr=""`. vMix never writes one, and the `vmix-core` deserializer
/// refuses an empty attribute where it expects a value.
fn strip_empty_attributes(xml: String) -> String {
    let mut out = String::with_capacity(xml.len());
    let chars: Vec<char> = xml.chars().collect();
    let mut i = 0;
    while i < chars.len() {
        if i + 2 < chars.len() && chars[i] == '=' && chars[i + 1] == '"' && chars[i + 2] == '"' {
            while matches!(out.chars().last(), Some(c) if c != ' ' && c != '<') {
                out.pop();
            }
            if out.ends_with(' ') {
                out.pop();
            }
            i += 3;
            continue;
        }
        out.push(chars[i]);
        i += 1;
    }
    out
}

pub fn build_vmix(doc: &Document, live: &LiveSnapshot) -> Vmix {
    let flat = FlatMap::build(doc);
    let selected = resolve_mix(doc, None).ok();
    let selected_live = selected.and_then(|id| live.units.get(&id));
    let preview = selected_live
        .and_then(|unit| flat.by_source(unit.preview_source))
        .map(|input| input.number.to_string())
        .unwrap_or_else(|| "0".into());
    let active = selected_live
        .and_then(|unit| flat.by_source(unit.program_source))
        .map(|input| input.number.to_string())
        .unwrap_or_else(|| "0".into());

    let mixes = doc
        .units
        .iter()
        .enumerate()
        .skip(1)
        .map(|(index, unit)| {
            let live_unit = live.units.get(&unit.id);
            Mix {
                number: (index + 1).to_string(),
                preview: live_unit
                    .and_then(|item| flat.by_source(item.preview_source))
                    .map(|input| input.number.to_string())
                    .unwrap_or_else(|| "0".into()),
                active: live_unit
                    .and_then(|item| flat.by_source(item.program_source))
                    .map(|input| input.number.to_string())
                    .unwrap_or_else(|| "0".into()),
            }
        })
        .collect();

    let overlay_sources = selected_live
        .map(|unit| unit.overlay_sources.as_slice())
        .unwrap_or(&[]);
    // vMix 30 reports all 16 overlay slots. Only the first eight can be assigned,
    // but controllers index into the list, so the empty ones are still published.
    let overlays = Overlays {
        overlay: (1..=16)
            .map(|slot| {
                let source = overlay_sources.get(slot - 1).copied().unwrap_or(0);
                OverlaysOverlay {
                    number: slot.to_string(),
                    input: flat
                        .by_source(source)
                        .map(|input| input.number.to_string())
                        .filter(|_| source != 0),
                }
            })
            .collect(),
    };

    let unit = selected.and_then(|id| doc.units.iter().find(|item| item.id == id));
    let transitions = Transitions {
        transition: doc
            .transitions
            .iter()
            .take(4)
            .enumerate()
            .map(|(index, preset)| Transition {
                number: (index + 1).to_string(),
                effect: crate::session::transition_label(preset.kind).to_string(),
                duration: preset_duration_ms(
                    preset,
                    unit.map(|item| item.fps_num).unwrap_or(60_000),
                    unit.map(|item| item.fps_den).unwrap_or(1_001),
                )
                .to_string(),
            })
            .collect(),
    };

    Vmix {
        version: VERSION.into(),
        edition: EDITION.into(),
        preset: None,
        inputs: Inputs {
            input: flat
                .inputs
                .iter()
                .map(|input| to_vmix_input(input, &live.replay, doc))
                .collect(),
        },
        outputs: Some(outputs()),
        overlays,
        preview,
        active,
        fade_to_black: false,
        transitions,
        recording: false,
        external: false,
        streaming: false,
        play_list: false,
        multi_corder: false,
        fullscreen: false,
        mix: mixes,
        audio: dummy_audio(),
        dynamic: dummy_dynamic(),
    }
}

/// vMix 30 always reports the eight output slots, whether or not a controller is
/// driving them. eiviz routes its own output rows (DeckLink, NDI, RTMP) and has no
/// vMix slot assignment, so every slot answers `Output`, which is what vMix reports
/// for an unassigned output, and no slot claims an OMT or NDI send.
fn outputs() -> Outputs {
    Outputs {
        output: (1..=8)
            .map(|number| Output {
                output_type: "output".into(),
                number: number.to_string(),
                source: "Output".into(),
                external: None,
                ndi: None,
                omt: None,
                mix: None,
                input_number: None,
            })
            .collect(),
    }
}

fn to_vmix_input(flat: &FlatInput, replay: &ReplayLive, doc: &Document) -> Input {
    let replay = replay_node(flat, replay, doc);
    Input {
        key: flat.key.clone(),
        number: flat.number.to_string(),
        input_type: flat.input_type.clone(),
        title: flat.title.clone(),
        short_title: flat.title.clone(),
        state: State::Running,
        position: "0".into(),
        duration: "0".into(),
        input_loop: false,
        muted: None,
        volume: None,
        balance: None,
        solo: None,
        solo_pfl: None,
        audiobusses: None,
        meter_f1: None,
        meter_f2: None,
        gain_db: None,
        selected_index: None,
        preset: None,
        list: None,
        image: Vec::new(),
        replay,
        overlay: flat.overlays.clone(),
        crop: None,
        input_position: None,
    }
}

/// One Replay input, shaped the way vMix 30 publishes its replay state. Bitfocus
/// Companion and the vMix Stream Deck plugin read these attributes as feedback:
/// recording, live versus recorded mode, per-channel speed, camera (angle) and
/// timecode, plus the event count.
///
/// Every Replay input carries the whole session: vMix puts all channels in one
/// `<replay>` node, so it does not matter which Replay input a controller reads.
/// The un-suffixed attributes follow channel A, the way vMix reports the selected
/// channel's numbers. `nowTimecode` belongs to the Replay API response only, so
/// the state document leaves it out.
fn replay_node(flat: &FlatInput, live: &ReplayLive, doc: &Document) -> Option<vmix_core::Replay> {
    if !matches!(input_kind_of(flat.source_id, doc), Some(InputKind::Replay)) {
        return None;
    }
    Some(replay_document(doc, live, false))
}

/// The `<replay>` document vMix 30 serves at `GET /ReplayAPI`, and the node the
/// state document carries on each Replay input. A channel the mixer is not running
/// (Replay never configured, plan refused) still shows the document's numbers: the
/// session is the shared state.
///
/// `now_timecode` asks for the recorder's current playhead. Only the channel sitting
/// at the live edge knows it; with nothing following the edge the recorder's frame
/// count is not in the snapshot, and the answer stays absent.
fn replay_document(doc: &Document, live: &ReplayLive, now_timecode: bool) -> vmix_core::Replay {
    let replay_doc = doc.replay.as_ref();
    let (fps_num, fps_den) = replay_fps(replay_doc);
    let events = replay_doc.map(|replay| replay.events.len()).unwrap_or(0);
    let mut indexes: Vec<u32> = replay_doc
        .map(|replay| {
            replay
                .channels
                .iter()
                .map(|channel| channel.index)
                .collect()
        })
        .unwrap_or_default();
    indexes.sort_unstable();
    // vMix's Replay runs four channels at most, and its `channelMode` names them.
    // A session may hold more; the ones vMix can address are reported.
    indexes.truncate(4);

    let state_a = live.channels.get(&0);
    let state_b = live.channels.get(&1);
    let timecode_text = |state: Option<&ReplayChannelLive>, separator: char| -> String {
        let frame = state.map(|item| item.position_frame).unwrap_or(0);
        replay_timecode(frame, fps_num, fps_den, separator)
    };
    let speed_text = |state: Option<&ReplayChannelLive>| -> String {
        let milli = state.map(|item| item.speed_milli).unwrap_or(1000).max(0);
        let speed = f64::from(milli) / 1000.0;
        format!("{speed}")
    };
    let camera_text = |state: Option<&ReplayChannelLive>| -> String {
        let angle = state.map(|item| item.angle_id).unwrap_or(0);
        if angle == 0 {
            String::new()
        } else {
            angle.to_string()
        }
    };
    let channel = indexes
        .iter()
        .map(|index| {
            let state = live.channels.get(index);
            ReplayChannel {
                name: channel_letter(*index).to_string(),
                // Events and their clips are filed per recording, not per channel.
                events: events.to_string(),
                playing: Some(state.map(|item| item.playing).unwrap_or(false)),
                camera: Some(camera_text(state)).filter(|text| !text.is_empty()),
                // The cued clip, its range and its length are not tracked by the
                // session, so vMix's clip fields stay empty rather than invented.
                clips: None,
                remaining: None,
                id: None,
                in_point: None,
                out_point: None,
                timecode: Some(timecode_text(state, '.')),
                speed: Some(speed_percent(state)),
                tag: None,
            }
        })
        .collect();
    let cameras = replay_doc
        .map(|replay| {
            replay
                .angles
                .iter()
                .map(|angle| ReplayCamera {
                    number: angle.id.to_string(),
                    // eiviz records every angle off the same clock, so an angle
                    // has no offset to apply when it is synchronised.
                    sync_frames: Some("0".into()),
                })
                .collect()
        })
        .unwrap_or_default();
    let now = if now_timecode {
        live.channels
            .iter()
            .filter(|(_, state)| state.live)
            .min_by_key(|(index, _)| **index)
            .map(|(_, state)| timecode_text(Some(state), '.'))
    } else {
        None
    };
    vmix_core::Replay {
        timecode: timecode_text(state_a, ':'),
        timecode_a: timecode_text(state_a, ':'),
        timecode_b: timecode_text(state_b, ':'),
        now_timecode: now,
        channel,
        cameras,
        live: Some(bool_text(state_a.map(|item| item.live).unwrap_or(false)).to_string()),
        recording: Some(bool_text(live.recording).to_string()),
        channel_mode: channel_mode(indexes.len()),
        events: events.to_string(),
        events_a: events.to_string(),
        events_b: events.to_string(),
        camera: Some(camera_text(state_a)).filter(|text| !text.is_empty()),
        camera_a: camera_text(state_a),
        camera_b: camera_text(state_b),
        speed: speed_text(state_a),
        speed_a: speed_text(state_a),
        speed_b: speed_text(state_b),
    }
}

/// Recording frame rate the replay timeline counts in, defaulting to 1080p59.94's
/// clock when the document has no format yet.
fn replay_fps(replay: Option<&crate::session::replay::ReplayDto>) -> (u32, u32) {
    let num = replay
        .map(|replay| replay.format.fps_num)
        .filter(|fps| *fps != 0)
        .unwrap_or(60_000);
    let den = replay
        .map(|replay| replay.format.fps_den)
        .filter(|fps| *fps != 0)
        .unwrap_or(1_001);
    (num, den)
}

/// vMix 30 names the active channel set (`AB`, `ABC`, `ABCD`) instead of writing a
/// count. A session can hold more channels than vMix's own four.
fn channel_mode(channel_count: usize) -> String {
    ('A'..).take(channel_count.clamp(1, 4)).collect()
}

/// A channel's speed as vMix writes it in the Replay API: whole percent of normal.
fn speed_percent(state: Option<&ReplayChannelLive>) -> String {
    let milli = state.map(|item| item.speed_milli).unwrap_or(1000).max(0);
    format!("{}%", milli / 10)
}

/// Input kind of a flattened input, found through its source id. Scene ids use
/// the `SCENE_BASE` flag and never collide with an input id.
fn input_kind_of(source_id: u64, doc: &Document) -> Option<InputKind> {
    doc.inputs
        .iter()
        .find(|input| input.id == source_id)
        .map(|input| input.kind)
}

/// vMix writes XML booleans as `True` / `False`.
fn bool_text(value: bool) -> &'static str {
    if value { "True" } else { "False" }
}

/// Non-drop timecode from a recording-timeline frame number, at the replay
/// format's frame rate. A frame counter is what the replay bus counts, so this
/// shows the same pace the deck's slider does.
///
/// `frame_separator` is what vMix puts between the seconds and the frame count:
/// the document's `timecode*` attributes carry the clock the deck already parses
/// (`00:00:01:31`), while the Replay API writes `00:00:01.31`.
fn replay_timecode(frames: u64, fps_num: u32, fps_den: u32, frame_separator: char) -> String {
    let whole = u64::from(fps_num.max(1) / fps_den.max(1));
    if whole == 0 {
        return String::new();
    }
    let seconds = frames / whole;
    let rest = (frames % whole) as u32;
    format!(
        "{:02}:{:02}:{:02}{frame_separator}{:02}",
        seconds / 3600,
        (seconds % 3600) / 60,
        seconds % 60,
        rest
    )
}

fn dummy_audio() -> Audio {
    Audio {
        master: AudioBus {
            volume: 100.0,
            muted: false,
            meter_f1: 0.0,
            meter_f2: 0.0,
            headphones_volume: None,
            solo: None,
            send_to_master: None,
        },
        bus_a: None,
        bus_b: None,
        bus_c: None,
        bus_d: None,
        bus_e: None,
        bus_f: None,
        bus_g: None,
    }
}

fn dummy_dynamic() -> Dynamic {
    Dynamic {
        input1: String::new(),
        input2: String::new(),
        input3: String::new(),
        input4: String::new(),
        value1: String::new(),
        value2: String::new(),
        value3: String::new(),
        value4: String::new(),
    }
}

fn input_type(kind: InputKind) -> String {
    match kind {
        InputKind::Color | InputKind::Black => "Colour",
        InputKind::Bars => "Colour",
        InputKind::Still => "Image",
        InputKind::Video => "Video",
        InputKind::OMT => "OMT",
        InputKind::NDI => "NDI",
        InputKind::UVC => "Capture",
        // vMix has no desktop source type; its Capture type is the closest
        // equivalent and keeps the exported XML loadable there.
        InputKind::Desktop => "Capture",
        InputKind::Mix => "Mix",
        InputKind::Audio => "Audio",
        InputKind::DeckLink => "DeckLink",
        InputKind::Replay => "Replay",
    }
    .into()
}

fn guid_or_fallback(guid: &str, id: u64, scene: bool) -> String {
    if guid.is_empty() {
        if scene {
            format!("scene-{id}")
        } else {
            format!("input-{id}")
        }
    } else {
        guid.to_string()
    }
}

fn title_or_fallback(name: &str, id: u64, scene: bool) -> String {
    if name.is_empty() {
        if scene {
            format!("Scene {id}")
        } else {
            format!("Input {id}")
        }
    } else {
        name.to_string()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sample_doc() -> Document {
        crate::session::parse(
            br#"{
            "version": 2,
            "selectedUnitId": 1,
            "inputs": [
                {"id": 1, "guid": "aaa", "name": "Color", "kind": "Color"},
                {"id": 2, "guid": "bbb", "name": "Bars", "kind": "Bars"}
            ],
            "scenes": [{
                "id": 1,
                "guid": "scene-1",
                "name": "Scene One",
                "layers": [{"inputId": 2}]
            }],
            "units": [{
                "id": 1,
                "name": "MU1"
            }],
            "transitions": [{"kind": 1, "durationValue": 500, "durationUnit": 1}]
        }"#,
        )
        .expect("sample session")
    }

    #[test]
    fn flatten_numbers_scenes_then_inputs() {
        let doc = sample_doc();
        let flat = FlatMap::build(&doc);
        assert_eq!(flat.inputs.len(), 3);
        assert_eq!(flat.inputs[0].number, 1);
        assert_eq!(flat.inputs[0].input_type, "Blank");
        assert_eq!(flat.inputs[0].source_id, SCENE_BASE | 1);
        assert_eq!(flat.inputs[0].overlays.len(), 1);
        assert_eq!(flat.inputs[0].overlays[0].key, "bbb");
        assert_eq!(flat.inputs[1].number, 2);
        assert_eq!(flat.inputs[1].source_id, 1);
        assert_eq!(flat.inputs[2].number, 3);
        assert_eq!(flat.inputs[2].source_id, 2);
    }

    #[test]
    fn xml_round_trips_through_vmix_core() {
        let doc = sample_doc();
        let mut live = LiveSnapshot::default();
        live.units.insert(
            1,
            UnitLive {
                program_source: SCENE_BASE | 1,
                preview_source: 1,
                overlay_sources: Vec::new(),
            },
        );
        let xml = render_xml(&doc, &live).expect("xml");
        assert!(xml.contains("<vmix>"), "{xml}");
        let parsed =
            vmix_core::from_str(&xml).unwrap_or_else(|error| panic!("parse {error}: {xml}"));
        assert_eq!(parsed.preview, "2");
        assert_eq!(parsed.active, "1");
        assert_eq!(parsed.inputs.input.len(), 3);
        assert_eq!(parsed.inputs.input[0].input_type, "Blank");
        assert_eq!(parsed.inputs.input[0].overlay.len(), 1);
    }

    /// A Replay input carries the vMix `<replay>` node with the channel's real
    /// numbers, and nothing else does.
    fn replay_doc() -> Document {
        crate::session::parse(
            br#"{
            "version": 2,
            "inputs": [
                {"id": 2, "guid": "bbb", "name": "Bars", "kind": "Bars"},
                {"id": 524289, "guid": "replay-80001", "name": "Replay A", "kind": "Replay"},
                {"id": 524290, "guid": "replay-80002", "name": "Replay B", "kind": "Replay"}
            ],
            "scenes": [{
                "id": 1,
                "name": "Scene One",
                "layers": [{"inputId": 2}]
            }],
            "units": [{"id": 1, "name": "MU1"}],
            "replay": {
                "enabled": true,
                "channels": [
                    {"index": 0, "inputId": 524289, "playlistId": 1},
                    {"index": 1, "inputId": 524290}
                ],
                "angles": [{"id": 1, "name": "Cam 1"}, {"id": 2, "name": "Cam 2"}],
                "events": [{"id": 1, "inFrame": 10, "outFrame": 20}],
                "format": {"width": 640, "height": 360, "fpsNum": 60000, "fpsDen": 1001,
                           "profile": "Sq", "segmentFrames": 120},
                "playlists": [{"id": 1, "name": "PL1", "revision": 1, "clips": []}]
            }
        }"#,
        )
        .expect("replay session")
    }

    fn replay_live() -> crate::vmix_xml::ReplayLive {
        let mut replay = crate::vmix_xml::ReplayLive::default();
        replay.recording = true;
        replay.channels.insert(
            0,
            crate::vmix_xml::ReplayChannelLive {
                playing: true,
                live: false,
                speed_milli: 500,
                position_frame: 90,
                angle_id: 1,
            },
        );
        replay
    }

    fn replay_live_snapshot() -> LiveSnapshot {
        let mut live = LiveSnapshot::default();
        live.replay = replay_live();
        live
    }

    #[test]
    fn replay_input_publishes_the_vmix_replay_node() {
        let doc = replay_doc();
        let input_id = doc
            .inputs
            .iter()
            .find(|i| i.kind == InputKind::Replay)
            .map(|i| i.id)
            .unwrap();
        let mut live = replay_live_snapshot();
        live.units.insert(
            999,
            UnitLive {
                program_source: input_id,
                preview_source: 0,
                overlay_sources: Vec::new(),
            },
        );
        let xml = render_xml(&doc, &live).expect("xml");
        let parsed =
            vmix_core::from_str(&xml).unwrap_or_else(|error| panic!("parse {error}: {xml}"));
        let replay_input = parsed
            .inputs
            .input
            .iter()
            .find(|input| input.replay.is_some())
            .map(|input| input.replay.clone().unwrap());
        let node = replay_input.expect("the Replay input carries <replay>");
        // Recording is live, speed is half, one event, and the A timecode runs at
        // the format's frame count (59 at 59.94).
        assert!(
            matches!(node.recording.as_deref(), Some("True")),
            "{node:?}"
        );
        assert_eq!(node.events, "1");
        assert_eq!(node.speed_a, "0.5");
        assert_eq!(node.camera_a, "1");
        assert_eq!(node.timecode_a, "00:00:01:31", "{node:?}");
        // A plain Colour input shows no node.
        assert!(
            parsed
                .inputs
                .input
                .iter()
                .filter(|input| input.replay.is_none())
                .count()
                >= 1
        );
    }

    /// vMix 30 reports all eight output slots and all sixteen overlay slots, and a
    /// controller indexes straight into them.
    #[test]
    fn document_reports_eight_outputs_and_sixteen_overlays() {
        let doc = sample_doc();
        let xml = render_xml(&doc, &LiveSnapshot::default()).expect("xml");
        let parsed =
            vmix_core::from_str(&xml).unwrap_or_else(|error| panic!("parse {error}: {xml}"));
        let outputs = parsed.outputs.expect("outputs");
        assert_eq!(outputs.output.len(), 8);
        assert_eq!(outputs.output[0].number, "1");
        assert_eq!(outputs.output[7].number, "8");
        assert!(
            outputs
                .output
                .iter()
                .all(|output| output.output_type == "output" && output.source == "Output")
        );
        assert!(outputs.output.iter().all(|output| output.omt.is_none()));
        assert_eq!(parsed.overlays.overlay.len(), 16);
        assert_eq!(parsed.overlays.overlay[15].number, "16");
        assert!(parsed.overlays.overlay[15].input.is_none());
    }

    /// The Replay API document is the same `<replay>` node vMix puts on a Replay
    /// input, and it parses back with `replay_from_str`.
    #[test]
    fn replay_api_document_round_trips_with_channels_and_cameras() {
        let doc = replay_doc();
        let live = replay_live_snapshot();
        let xml = render_replay_xml(&doc, &live).expect("replay api");
        assert!(xml.starts_with("<replay "), "{xml}");
        let replay =
            vmix_core::replay_from_str(&xml).unwrap_or_else(|error| panic!("parse {error}: {xml}"));
        assert_eq!(replay.channel_mode, "AB");
        assert_eq!(replay.cameras.len(), 2);
        assert_eq!(replay.cameras[0].number, "1");
        assert_eq!(replay.cameras[1].sync_frames.as_deref(), Some("0"));
        let channel_a = replay.channel_by_name("A").expect("channel A");
        assert_eq!(channel_a.playing, Some(true));
        assert_eq!(channel_a.speed.as_deref(), Some("50%"));
        assert_eq!(channel_a.timecode.as_deref(), Some("00:00:01.31"));
        assert_eq!(channel_a.camera.as_deref(), Some("1"));
        // Channel B is not being played, so its numbers sit at the top of the clock.
        let channel_b = replay.channel_by_name("B").expect("channel B");
        assert_eq!(channel_b.playing, Some(false));
        assert_eq!(channel_b.timecode.as_deref(), Some("00:00:00.00"));
        // Nothing follows the live edge, so the recorder's playhead is not known.
        assert!(replay.now_timecode.is_none(), "{:?}", replay.now_timecode);
    }

    /// `nowTimecode` is the frame the recorder is writing, which only the channel
    /// sitting at the live edge can name.
    #[test]
    fn replay_api_reports_the_live_edge_as_now_timecode() {
        let doc = replay_doc();
        let mut live = replay_live_snapshot();
        let state = live.replay.channels.get_mut(&0).expect("channel A");
        state.live = true;
        state.position_frame = 180;
        let xml = render_replay_xml(&doc, &live).expect("replay api");
        let replay =
            vmix_core::replay_from_str(&xml).unwrap_or_else(|error| panic!("parse {error}: {xml}"));
        assert_eq!(replay.now_timecode.as_deref(), Some("00:00:03.03"));
    }

    #[test]
    fn replay_events_api_lists_twenty_lists_and_the_filed_events() {
        let doc = replay_doc();
        let xml = render_replay_events_xml(&doc).expect("events api");
        assert!(xml.starts_with("<events>"), "{xml}");
        let events = vmix_core::replay_events_from_str(&xml)
            .unwrap_or_else(|error| panic!("parse {error}: {xml}"));
        assert_eq!(events.list.len(), 20);
        assert_eq!(events.list[0].number, "1");
        assert_eq!(events.list[19].number, "20");
        assert_eq!(events.events().count(), 1);
        let event = events.events().next().expect("one event");
        // Event 1 runs from frame 10 to frame 20 at the format's 59.94 clock.
        assert_eq!(event.id, "1");
        assert_eq!(event.in_point, "00:00:00.10");
        assert_eq!(event.out_point, "00:00:00.20");
        // Two angles, both present in the recording, both described by name.
        assert_eq!(event.description, vec!["Cam 1", "Cam 2"]);
        assert_eq!(event.selected_angles, vec![true, true]);
        assert_eq!(event.speed, "-1");
    }

    /// vMix answers both Replay endpoints with `Replay Input not found`, and so does
    /// this layer, rather than pretending a session without Replay can replay.
    #[test]
    fn replay_api_needs_a_replay_input() {
        let doc = sample_doc();
        let error = render_replay_xml(&doc, &LiveSnapshot::default()).expect_err("no replay input");
        assert_eq!(error, "Replay Input not found");
        assert_eq!(
            render_replay_events_xml(&doc).expect_err("no replay input"),
            "Replay Input not found"
        );
    }

    #[test]
    fn mix_and_input_resolve() {
        let doc = sample_doc();
        let flat = FlatMap::build(&doc);
        assert_eq!(resolve_mix(&doc, None).unwrap(), 1);
        assert_eq!(resolve_mix(&doc, Some("1")).unwrap(), 1);
        assert!(resolve_mix(&doc, Some("9")).is_err());
        assert_eq!(flat.resolve_input("3").unwrap().unwrap().title, "Bars");
        assert_eq!(flat.resolve_input("aaa").unwrap().unwrap().number, 2);
        assert!(flat.resolve_input("missing").is_err());
        assert!(flat.resolve_scene("3").is_err());
        assert_eq!(flat.resolve_scene("1").unwrap().title, "Scene One");
        assert!(flat.resolve_scene("missing").is_err());
    }

    #[test]
    fn fade_ms_from_preset() {
        let doc = sample_doc();
        assert_eq!(fade_duration_ms(&doc.transitions, 60_000, 1_001), 500);
    }
}
