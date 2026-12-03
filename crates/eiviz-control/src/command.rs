use crate::session::{Document, InputDto, InputKind, OverlaySlot, SceneDto, SceneLayer, UnitDto};

pub const SCENE_SEQ_PLAY: u32 = 1;
pub const SCENE_SEQ_REVERSE: u32 = 2;
pub const SCENE_SEQ_STOP: u32 = 3;
use serde::{Deserialize, Serialize};

/// Client-originated mutation. Live ops change Mix Effect state. Session ops
/// edit the canonical document. Ops never carry GPU handles or native surfaces.
#[derive(Debug, Clone)]
pub enum Command {
    Preview {
        unit_id: u64,
        scene_id: u64,
    },
    Cut {
        unit_id: u64,
        swap: bool,
        incoming: Incoming,
    },
    Auto {
        unit_id: u64,
        kind: u32,
        /// Master frames when `duration_unit` is 0, milliseconds when it is 1.
        duration_value: u32,
        duration_unit: u32,
        swap: bool,
        keep_preview: bool,
        easing: u32,
        bezier_x1: f32,
        bezier_y1: f32,
        bezier_x2: f32,
        bezier_y2: f32,
        direction: u32,
        dip_r: f32,
        dip_g: f32,
        dip_b: f32,
        dip_a: f32,
        incoming: Incoming,
        softness: f32,
        param: f32,
    },
    SetMix {
        unit_id: u64,
        value: f32,
    },
    OverlayAuto {
        unit_id: u64,
        overlay_id: u64,
        /// Master frames when `duration_unit` is 0, milliseconds when it is 1.
        duration_value: u32,
        duration_unit: u32,
        to_on: bool,
    },
    /// `scene_id` is the document scene id. `state_id` 0 returns to the saved layout.
    SceneGoTo {
        scene_id: u64,
        state_id: u64,
    },
    /// `op` is 1 play, 2 reverse, 3 stop.
    SceneSequence {
        scene_id: u64,
        sequence_id: u64,
        op: u32,
    },
    VideoPlay {
        input_id: u64,
        playing: bool,
    },
    VideoLoop {
        input_id: u64,
        looping: bool,
    },
    VideoSeek {
        input_id: u64,
        position_hns: i64,
    },
    AudioSetInput {
        input_id: u64,
        units: Vec<u64>,
        gain: f32,
        mute: bool,
    },
    AudioSetBus {
        unit_id: u64,
        gain: f32,
        mute: bool,
    },
    ReplaceSession {
        document: Box<Document>,
        expected_revision: Option<u64>,
    },
    MutateSession {
        mutation: Box<SessionMutation>,
        expected_revision: Option<u64>,
    },
    Snapshot {
        unit_id: u64,
        kind: SnapshotKind,
        path: String,
    },
    Discover {
        kind: DiscoverKind,
        query: String,
    },
    Shutdown,
    SaveSession,
    ReplayRecord {
        on: bool,
    },
    ReplayMarkIn,
    ReplayMarkOut {
        name: String,
    },
    ReplayCue {
        channel: u32,
        clip_uid: String,
    },
    ReplayTransport {
        channel: u32,
        playing: bool,
        speed_milli: i32,
        seek_frame: i64,
    },
    ReplayJumpToNow {
        channel: u32,
    },
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Incoming {
    Preview,
    Program,
    Source(u64),
}

impl Incoming {
    pub fn from_u64(value: u64) -> Self {
        match value {
            0 => Self::Preview,
            u64::MAX => Self::Program,
            other => Self::Source(other),
        }
    }

    pub fn to_u64(self) -> u64 {
        match self {
            Self::Preview => 0,
            Self::Program => u64::MAX,
            Self::Source(id) => id,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SnapshotKind {
    Program,
    Preview,
    Source(u64),
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum DiscoverKind {
    Omt,
    Ndi,
    Audio,
    Uvc,
    UvcModes,
    Desktop,
}

impl DiscoverKind {
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Omt => "omt",
            Self::Ndi => "ndi",
            Self::Audio => "audio",
            Self::Uvc => "uvc",
            Self::UvcModes => "uvcModes",
            Self::Desktop => "desktop",
        }
    }

    pub fn parse(raw: &str) -> Option<Self> {
        match raw {
            "omt" => Some(Self::Omt),
            "ndi" => Some(Self::Ndi),
            "audio" => Some(Self::Audio),
            "uvc" => Some(Self::Uvc),
            "uvcModes" | "uvc-modes" | "uvc_modes" => Some(Self::UvcModes),
            "desktop" => Some(Self::Desktop),
            _ => None,
        }
    }
}

impl Command {
    pub fn is_live(&self) -> bool {
        matches!(
            self,
            Self::Preview { .. }
                | Self::Cut { .. }
                | Self::Auto { .. }
                | Self::SetMix { .. }
                | Self::OverlayAuto { .. }
                | Self::VideoPlay { .. }
                | Self::VideoLoop { .. }
                | Self::VideoSeek { .. }
                | Self::AudioSetInput { .. }
                | Self::AudioSetBus { .. }
                | Self::ReplayRecord { .. }
                | Self::ReplayMarkIn
                | Self::ReplayMarkOut { .. }
                | Self::ReplayCue { .. }
                | Self::ReplayTransport { .. }
                | Self::ReplayJumpToNow { .. }
        )
    }

    pub fn is_session(&self) -> bool {
        matches!(
            self,
            Self::ReplaceSession { .. } | Self::MutateSession { .. }
        )
    }

    pub fn requires_idempotency(&self) -> bool {
        matches!(
            self,
            Self::Cut { .. } | Self::ReplaceSession { .. } | Self::Shutdown
        )
    }

    pub fn expected_input_kind_for_path(kind: InputKind) -> bool {
        matches!(kind, InputKind::Still | InputKind::Video)
    }
}

/// Collaborative document edit. Applied against a staged clone, then replaced
/// through the same reconcile path as `ReplaceSession`.
#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(
    tag = "kind",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum SessionMutation {
    UpsertInput {
        input: Box<InputDto>,
    },
    DeleteInput {
        id: u64,
    },
    /// Reorders the input list. `ids` must name every input exactly once; vMix
    /// numbers and the host list follow this order.
    SetInputOrder {
        ids: Vec<u64>,
    },
    UpsertScene {
        scene: Box<SceneDto>,
    },
    DeleteScene {
        id: u64,
    },
    SetSceneLayers {
        #[serde(alias = "scene_id")]
        scene_id: u64,
        layers: Vec<SceneLayer>,
    },
    UpsertUnit {
        unit: Box<UnitDto>,
    },
    DeleteUnit {
        id: u64,
    },
    UpsertOverlay {
        slot: Box<OverlaySlot>,
    },
    DeleteOverlay {
        id: u64,
    },
    /// Replaces the whole overlay list, for editors that add, remove and reorder in
    /// one step. `DeleteOverlay` stays for clients that remove one slot.
    SetOverlays {
        slots: Vec<crate::session::OverlaySlot>,
    },
    SetTransitions {
        presets: Vec<crate::session::TransitionPreset>,
    },
    AddMediaInput {
        name: String,
        #[serde(alias = "media_kind")]
        media_kind: InputKind,
        #[serde(alias = "host_path")]
        host_path: String,
        #[serde(alias = "video_loop")]
        video_loop: bool,
        tags: Vec<String>,
    },
    UpsertMultiview {
        layout: Box<crate::session::MultiviewDto>,
    },
    DeleteMultiview {
        id: u64,
    },
    UpsertOutput {
        output: Box<crate::session::OutputDto>,
    },
    DeleteOutput {
        id: u64,
    },
    SetSettings {
        settings: Box<crate::session::SessionSettings>,
        outputs: Vec<crate::session::OutputDto>,
        #[serde(default)]
        headphone: Option<crate::session::HeadphoneDto>,
        #[serde(default, alias = "headphoneCopyMaster")]
        headphone_copy_monitor: Option<bool>,
        #[serde(default, alias = "next_output_id")]
        next_output_id: u64,
        #[serde(default)]
        stream_encoders: Option<Vec<crate::session::StreamEncoderDto>>,
        #[serde(default, alias = "next_stream_encoder_id")]
        next_stream_encoder_id: u64,
    },
    RelinkMedia {
        directories: Vec<String>,
    },
    CreateInput {
        input: Box<InputDto>,
    },
    CreateScene {
        scene: Box<SceneDto>,
    },
    CreateUnit {
        unit: Box<UnitDto>,
    },
    CreateMultiview {
        layout: Box<crate::session::MultiviewDto>,
    },
    AddCatalogTag {
        catalog: String,
        tag: String,
    },
    RenameCatalogTag {
        catalog: String,
        from: String,
        to: String,
    },
    DeleteCatalogTag {
        catalog: String,
        tag: String,
    },
    UpsertScenePreset {
        preset: Box<crate::session::SceneLayoutPreset>,
    },
    DeleteScenePreset {
        name: String,
    },
    UpsertReplaySettings {
        replay: Box<crate::session::replay::ReplayDto>,
    },
    /// Writes only the recording settings (drives, format, buffering, retention,
    /// angles, auto-add, enabled). Events, playlists, channels and the id counters
    /// are left alone, so a host that applies Replay Setup from a document it read
    /// a moment ago cannot clobber an event another client just marked.
    UpdateReplaySettings {
        settings: Box<crate::session::replay::ReplaySettingsDto>,
    },
    /// Writes the deck: events, playlists, the selected angle, timeline cues and
    /// which playlist each existing channel plays. Settings and the channel list
    /// stay with Replay Setup and the Replay inputs.
    ///
    /// The deck is a snapshot, so it is applied as a difference: what this deck has is
    /// written, what it never had is kept, and only the deletions it names in `edit` are
    /// made. A deck that sends no `edit` deletes nothing.
    UpdateReplayDeck {
        deck: Box<crate::session::replay::ReplayDeckDto>,
        #[serde(default)]
        edit: Option<Box<crate::session::replay::ReplayDeckEditDto>>,
    },
    /// Chooses the angle the next mark records. The deck selects it by clicking a
    /// tile; a control client selects it here.
    SetReplayActiveAngle {
        #[serde(alias = "angle_id")]
        angle_id: u32,
    },
    /// Creates the optional replay document on demand and returns its next
    /// available channel through the resulting session snapshot.
    AddReplayChannel,
    /// Removes the replay document and every Replay input it owns, returning the
    /// session to the state before Replay was added.
    DeleteReplay,
}

impl SessionMutation {
    pub fn kind_name(&self) -> &'static str {
        match self {
            Self::UpsertInput { .. } => "UpsertInput",
            Self::DeleteInput { .. } => "DeleteInput",
            Self::SetInputOrder { .. } => "SetInputOrder",
            Self::UpsertScene { .. } => "UpsertScene",
            Self::DeleteScene { .. } => "DeleteScene",
            Self::SetSceneLayers { .. } => "SetSceneLayers",
            Self::UpsertUnit { .. } => "UpsertUnit",
            Self::DeleteUnit { .. } => "DeleteUnit",
            Self::UpsertOverlay { .. } => "UpsertOverlay",
            Self::DeleteOverlay { .. } => "DeleteOverlay",
            Self::SetOverlays { .. } => "SetOverlays",
            Self::SetTransitions { .. } => "SetTransitions",
            Self::AddMediaInput { .. } => "AddMediaInput",
            Self::UpsertMultiview { .. } => "UpsertMultiview",
            Self::DeleteMultiview { .. } => "DeleteMultiview",
            Self::UpsertOutput { .. } => "UpsertOutput",
            Self::DeleteOutput { .. } => "DeleteOutput",
            Self::SetSettings { .. } => "SetSettings",
            Self::RelinkMedia { .. } => "RelinkMedia",
            Self::CreateInput { .. } => "CreateInput",
            Self::CreateScene { .. } => "CreateScene",
            Self::CreateUnit { .. } => "CreateUnit",
            Self::CreateMultiview { .. } => "CreateMultiview",
            Self::AddCatalogTag { .. } => "AddCatalogTag",
            Self::RenameCatalogTag { .. } => "RenameCatalogTag",
            Self::DeleteCatalogTag { .. } => "DeleteCatalogTag",
            Self::UpsertScenePreset { .. } => "UpsertScenePreset",
            Self::DeleteScenePreset { .. } => "DeleteScenePreset",
            Self::UpsertReplaySettings { .. } => "UpsertReplaySettings",
            Self::UpdateReplaySettings { .. } => "UpdateReplaySettings",
            Self::UpdateReplayDeck { .. } => "UpdateReplayDeck",
            Self::SetReplayActiveAngle { .. } => "SetReplayActiveAngle",
            Self::AddReplayChannel => "AddReplayChannel",
            Self::DeleteReplay => "DeleteReplay",
        }
    }
}

#[cfg(test)]
mod tests {
    use super::{DiscoverKind, SessionMutation};
    use crate::session::{OutputSourceKind, OutputTransport};

    #[test]
    fn host_set_settings_json_uses_camel_case_fields() {
        let json = r#"{
            "kind": "setSettings",
            "settings": {
                "masterFpsNum": 60000,
                "masterFpsDen": 1001,
                "internalColorFormat": "Uyvy",
                "rebarOptimization": false,
                "vmixApiEnabledValue": true,
                "rebarOptimizationEnabled": false
            },
            "outputs": [{
                "id": 100,
                "name": "eiviz-pgm",
                "transport": "Omt",
                "sourceKind": "MuProgram",
                "sourceId": 0,
                "unitId": 1,
                "useGpu": true,
                "enabled": true,
                "audioUnitId": 1,
                "skipEncodeWhenNoReceivers": true
            }, {
                "id": 101,
                "name": "eiviz-prv",
                "transport": "Omt",
                "sourceKind": "MuPreview",
                "unitId": 1,
                "useGpu": true,
                "enabled": true,
                "audioUnitId": 1
            }],
            "headphone": { "deviceKind": "None", "mapRight": 1 },
            "headphoneCopyMonitor": false,
            "nextOutputId": 102
        }"#;
        let parsed: SessionMutation = serde_json::from_str(json).expect("host setSettings JSON");
        let SessionMutation::SetSettings {
            outputs,
            headphone_copy_monitor,
            next_output_id,
            ..
        } = parsed
        else {
            panic!("expected setSettings");
        };
        assert!(!headphone_copy_monitor.unwrap());
        assert_eq!(next_output_id, 102);
        assert_eq!(outputs.len(), 2);
        assert_eq!(outputs[0].transport, OutputTransport::Omt);
        assert_eq!(outputs[0].source_kind, OutputSourceKind::MuProgram);
        assert_eq!(outputs[0].unit_id, 1);
        assert_eq!(outputs[1].source_kind, OutputSourceKind::MuPreview);
        assert_eq!(outputs[1].id, 101);
    }

    #[test]
    fn set_settings_json_may_omit_headphone_copy_master() {
        let json = r#"{
            "kind": "setSettings",
            "settings": { "masterFpsNum": 60000, "masterFpsDen": 1001 },
            "outputs": []
        }"#;
        let parsed: SessionMutation =
            serde_json::from_str(json).expect("setSettings without headphone");
        let SessionMutation::SetSettings {
            headphone_copy_monitor,
            next_output_id,
            ..
        } = parsed
        else {
            panic!("expected setSettings");
        };
        assert_eq!(headphone_copy_monitor, None);
        assert_eq!(next_output_id, 0);
    }

    #[test]
    fn upsert_overlay_json_uses_camel_case() {
        let json = r#"{
            "kind": "upsertOverlay",
            "slot": {
                "id": 4,
                "sceneGpuId": 1,
                "x": 0.62,
                "y": 0.08,
                "width": 0.32,
                "height": 0.32,
                "opacity": 1,
                "z": 0
            }
        }"#;
        let parsed: SessionMutation = serde_json::from_str(json).expect("host overlay JSON");
        let SessionMutation::UpsertOverlay { slot } = parsed else {
            panic!("expected upsertOverlay");
        };
        assert_eq!(slot.id, 4);
        assert_eq!(slot.scene_gpu_id, 1);
    }

    #[test]
    fn remote_upsert_unit_accepts_camel_case_enums() {
        let json = r#"{
            "kind": "upsertUnit",
            "unit": {
                "id": 2,
                "name": "Mixing Unit 2",
                "width": 1920,
                "height": 1080,
                "fpsNum": 60000,
                "fpsDen": 1001,
                "audio": { "deviceKind": "wasapi", "mapRight": 1 },
                "audioLink": "follow",
                "switcherSceneFilter": "all",
                "switcherSceneIds": []
            }
        }"#;
        let parsed: SessionMutation = serde_json::from_str(json).expect("Remote upsertUnit JSON");
        let SessionMutation::UpsertUnit { unit } = parsed else {
            panic!("expected upsertUnit");
        };
        assert_eq!(unit.id, 2);
        assert_eq!(unit.audio_link, crate::session::AudioLinkMode::Follow);
        assert_eq!(
            unit.switcher_scene_filter,
            crate::session::SwitcherSceneFilter::All
        );
    }

    #[test]
    fn remote_upsert_unit_accepts_independent_and_include() {
        let json = r#"{
            "kind": "upsertUnit",
            "unit": {
                "id": 3,
                "name": "Mixing Unit 3",
                "audioLink": "independent",
                "switcherSceneFilter": "include",
                "switcherSceneIds": [1, 4]
            }
        }"#;
        let parsed: SessionMutation =
            serde_json::from_str(json).expect("Remote independent unit JSON");
        let SessionMutation::UpsertUnit { unit } = parsed else {
            panic!("expected upsertUnit");
        };
        assert_eq!(unit.audio_link, crate::session::AudioLinkMode::Independent);
        assert_eq!(
            unit.switcher_scene_filter,
            crate::session::SwitcherSceneFilter::Include
        );
        assert_eq!(unit.switcher_scene_ids, vec![1, 4]);
    }

    #[test]
    fn remote_set_settings_accepts_camel_case_enums() {
        let json = r#"{
            "kind": "setSettings",
            "settings": {
                "renderer": "dx12",
                "internalColorFormat": "bgra",
                "multiviewLabelUnit": "percent",
                "multiviewLabelAnchor": "top"
            },
            "outputs": [{
                "id": 100,
                "name": "eiviz-pgm",
                "transport": "omt",
                "sourceKind": "muProgram",
                "useGpu": true,
                "enabled": true
            }],
            "headphone": { "deviceKind": "wasapi" }
        }"#;
        let parsed: SessionMutation = serde_json::from_str(json).expect("Remote setSettings JSON");
        let SessionMutation::SetSettings {
            settings,
            outputs,
            headphone,
            ..
        } = parsed
        else {
            panic!("expected setSettings");
        };
        assert_eq!(settings.renderer, crate::session::Renderer::Dx12);
        assert_eq!(
            settings.internal_color_format,
            crate::session::InternalColorFormat::Bgra
        );
        assert_eq!(
            settings.multiview_label_unit,
            crate::session::MvLabelUnit::Percent
        );
        assert_eq!(
            settings.multiview_label_anchor,
            crate::session::MvLabelAnchor::Top
        );
        assert_eq!(outputs[0].transport, crate::session::OutputTransport::Omt);
        assert_eq!(
            outputs[0].source_kind,
            crate::session::OutputSourceKind::MuProgram
        );
        assert_eq!(
            headphone.unwrap().device_kind,
            crate::session::AudioDeviceKind::Wasapi
        );
    }

    #[test]
    fn remote_upsert_input_accepts_camel_case_enums() {
        let json = r#"{
            "kind": "upsertInput",
            "input": {
                "id": 12,
                "name": "Cam",
                "kind": "ndi",
                "bandwidthSave": "notOnPreviewOrProgram",
                "omtQuality": "high",
                "ndiQualityPolicy": "alwaysReduced",
                "videoPlayWhen": "onActive",
                "videoRestartWhen": "onPreview",
                "videoPauseWhen": "onDeactivated",
                "mixSource": "muPreview"
            }
        }"#;
        let parsed: SessionMutation = serde_json::from_str(json).expect("Remote upsertInput JSON");
        let SessionMutation::UpsertInput { input } = parsed else {
            panic!("expected upsertInput");
        };
        assert_eq!(input.kind, crate::session::InputKind::NDI);
        assert_eq!(
            input.bandwidth_save,
            crate::session::BandwidthSave::NotOnPreviewOrProgram
        );
        assert_eq!(input.omt_quality, crate::session::OmtQuality::High);
        assert_eq!(
            input.ndi_quality_policy,
            crate::session::NdiQualityPolicy::AlwaysReduced
        );
        assert_eq!(
            input.video_play_when,
            crate::session::VideoPlayWhen::OnActive
        );
        assert_eq!(
            input.video_restart_when,
            crate::session::VideoTriggerWhen::OnPreview
        );
        assert_eq!(
            input.video_pause_when,
            crate::session::VideoTriggerWhen::OnDeactivated
        );
        assert_eq!(input.mix_source, crate::session::MixSource::MuPreview);
    }

    #[test]
    fn relink_media_json_uses_camel_case() {
        let parsed: SessionMutation =
            serde_json::from_str(r#"{"kind":"relinkMedia","directories":["C:\\media","/shows"]}"#)
                .expect("relinkMedia JSON");
        let SessionMutation::RelinkMedia { directories } = parsed else {
            panic!("expected relinkMedia");
        };
        assert_eq!(directories, ["C:\\media", "/shows"]);
    }

    #[test]
    fn discover_kind_parses_host_device_kinds() {
        assert_eq!(DiscoverKind::parse("omt"), Some(DiscoverKind::Omt));
        assert_eq!(DiscoverKind::parse("ndi"), Some(DiscoverKind::Ndi));
        assert_eq!(DiscoverKind::parse("uvc"), Some(DiscoverKind::Uvc));
        assert_eq!(
            DiscoverKind::parse("uvcModes"),
            Some(DiscoverKind::UvcModes)
        );
        assert_eq!(
            DiscoverKind::parse("uvc-modes"),
            Some(DiscoverKind::UvcModes)
        );
        assert_eq!(DiscoverKind::parse("audio"), Some(DiscoverKind::Audio));
        assert_eq!(DiscoverKind::parse("unknown"), None);
    }
}
