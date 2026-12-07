#ifndef EIVIZ_MIXER_H
#define EIVIZ_MIXER_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define EIVIZ_OK 0
#define EIVIZ_ERR_BUFFER_TOO_SMALL 6
#define EIVIZ_ERR_NOT_SUPPORTED_PLAN 7

#define EIVIZ_SRC_COLOR 1ull
#define EIVIZ_SRC_BARS 2ull
#define EIVIZ_SRC_BLACK 3ull
#define EIVIZ_SRC_BLUE 4ull
#define EIVIZ_INCOMING_PREVIEW 0ull
#define EIVIZ_INCOMING_PROGRAM 0xffffffffffffffffull

#define EIVIZ_OUTPUT_PROGRAM 0u
#define EIVIZ_OUTPUT_PREVIEW 1u
#define EIVIZ_OUTPUT_MULTIVIEW 2u
#define EIVIZ_OUTPUT_SOURCE 3u

#define EIVIZ_SCENE_BASE 0x00010000ull
#define EIVIZ_MULTIVIEW_BASE 0x00020000ull
#define EIVIZ_LABEL_BASE 0x00030000ull
#define EIVIZ_AUDIO_BUS_PEAK_BASE 0x00040000ull
#define EIVIZ_AUDIO_HEADPHONE_PEAK 0x0004FFFFull
#define EIVIZ_MU_SOURCE_FLAG 0x8000000000000000ull
#define EIVIZ_MU_BUS_PREVIEW 0x1000000000000000ull
#define EIVIZ_MU_ID_MASK 0x0FFFFFFFFFFFFFFFull

#define EIVIZ_NATIVE_WIN32_HWND 1u
#define EIVIZ_NATIVE_APPKIT_NSVIEW 2u
/* WinUI 3 SwapChainPanel (IInspectable*). Windows/DX12 only: the surface is a
   composition swapchain, so it can only be created on the panel's UI thread. */
#define EIVIZ_NATIVE_DX12_SWAPCHAIN_PANEL 3u

#define EIVIZ_TRANSITION_CUT 0u
#define EIVIZ_TRANSITION_FADE 1u
#define EIVIZ_TRANSITION_DIP 2u
#define EIVIZ_TRANSITION_WIPE 3u
#define EIVIZ_TRANSITION_SLIDE 4u
#define EIVIZ_TRANSITION_PUSH 5u
#define EIVIZ_TRANSITION_IRIS 6u
#define EIVIZ_TRANSITION_BLINDS 7u
#define EIVIZ_TRANSITION_ZOOM 8u
#define EIVIZ_TRANSITION_ADDITIVE 9u
#define EIVIZ_TRANSITION_CUBE 10u
#define EIVIZ_TRANSITION_CROSS_ZOOM 11u
#define EIVIZ_TRANSITION_FLY_ROTATE 12u
#define EIVIZ_TRANSITION_BARN_DOOR 13u
#define EIVIZ_TRANSITION_CLOCK 14u
#define EIVIZ_TRANSITION_LOREZ 15u
#define EIVIZ_TRANSITION_METAMIX 16u
#define EIVIZ_TRANSITION_TILE 17u
#define EIVIZ_TRANSITION_FLIP 18u
#define EIVIZ_TRANSITION_GLITCH 19u
#define EIVIZ_TRANSITION_SWIRL 20u
#define EIVIZ_TRANSITION_LUMA_MORPH 21u
#define EIVIZ_TRANSITION_PARTS 22u
#define EIVIZ_TRANSITION_STATIC 23u
#define EIVIZ_TRANSITION_SHIFT_RGB 24u
#define EIVIZ_TRANSITION_DISPLACE 25u
#define EIVIZ_TRANSITION_RIPPLE 26u
#define EIVIZ_TRANSITION_GRID_DISSOLVE 27u
#define EIVIZ_TRANSITION_CUBE_ZOOM 28u
#define EIVIZ_TRANSITION_PAGE_CURL 29u
#define EIVIZ_TRANSITION_KALEIDOSCOPE 30u
#define EIVIZ_TRANSITION_POLAR 31u
#define EIVIZ_TRANSITION_FILM_BURN 32u
#define EIVIZ_TRANSITION_ZOOM_BLUR 33u
#define EIVIZ_TRANSITION_MULTITASK 34u
#define EIVIZ_TRANSITION_HEART 35u
#define EIVIZ_TRANSITION_DIAMOND 36u
#define EIVIZ_TRANSITION_STAR 37u
#define EIVIZ_TRANSITION_ROLLER_DOOR 38u
#define EIVIZ_TRANSITION_PIXEL_SORT 39u
#define EIVIZ_TRANSITION_DATAMOSH 40u
#define EIVIZ_TRANSITION_VISUAL_DISSOLVE 41u
#define EIVIZ_TRANSITION_OPTICAL_FLOW 42u
#define EIVIZ_TRANSITION_BLOOM 43u
#define EIVIZ_TRANSITION_CUSTOM 50u
#define EIVIZ_TRANSITION_STINGER 100u

#define EIVIZ_DURATION_FRAMES 0u
#define EIVIZ_DURATION_MS 1u
#define EIVIZ_EASING_LINEAR 0u
#define EIVIZ_EASING_IN 1u
#define EIVIZ_EASING_OUT 2u
#define EIVIZ_EASING_IN_OUT 3u
#define EIVIZ_EASING_SMOOTHSTEP 4u
#define EIVIZ_EASING_BEZIER 5u
#define EIVIZ_EASING_HOLD 6u
#define EIVIZ_SCENE_SEQ_PLAY 1u
#define EIVIZ_SCENE_SEQ_REVERSE 2u
#define EIVIZ_SCENE_SEQ_STOP 3u
#define EIVIZ_DIR_LEFT 0u
#define EIVIZ_DIR_RIGHT 1u
#define EIVIZ_DIR_UP 2u
#define EIVIZ_DIR_DOWN 3u

#define EIVIZ_FMT_UYVY 0u
#define EIVIZ_FMT_BGRA 1u
#define EIVIZ_FMT_RGBA 3u

#define EIVIZ_OUT_OMT 0u
#define EIVIZ_OUT_NDI 1u
#define EIVIZ_OUT_DECKLINK 2u
#define EIVIZ_OUT_RTMP 3u

typedef struct EivizCapabilities {
    uint32_t plan;
    uint32_t mixing_unit_limit;
    uint32_t decklink_input_limit;
    uint32_t decklink_output_limit;
    uint32_t rtmp_max_width;
    uint32_t rtmp_max_height;
    uint32_t rtmp_max_fps_num;
    uint32_t rtmp_max_fps_den;
    uint32_t recording;
    uint32_t srt;
    uint32_t hardware_encode;
    uint32_t decklink_linked;
    uint32_t rtmp_linked;
    uint32_t replay_angle_limit;
    uint32_t replay_channel_limit;
    uint32_t replay_linked;
    // Bit n is ON when stream encoder code n can start: 1 OpenH264,
    // 2 VideoToolbox, 4 MediaFoundation.
    uint32_t stream_encoder_mask;
} EivizCapabilities;

typedef struct EivizReplayStats {
    uint32_t state;
    uint32_t stop_reason;
    uint32_t severity;
    uint32_t issues;
    uint64_t recording_frame;
    uint64_t first_frame;
    uint64_t last_frame;
    uint64_t free_bytes;
    uint64_t reserve_bytes;
    uint64_t write_rate_bps;
    uint64_t write_rate_instant_bps;
    uint64_t estimate_rate_bps;
    uint32_t remaining_secs;
    uint32_t remaining_is_estimate;
    uint64_t frames_written;
    uint64_t frames_dropped;
    uint32_t frames_dropped_recent;
    uint32_t angle_count;
    uint32_t channel_count;
    uint64_t mark_in_frame;
    uint32_t mark_in_valid;
    /* Frames the readback handed to the recorder. */
    uint64_t frames_offered;
    /* Frames handed to the readback. */
    uint64_t frames_pushed;
    /* Frames stored as the sender encoded them (passthrough angles). */
    uint64_t encoded_frames;
    /* Encoded frames the store refused. */
    uint64_t encoded_dropped;
} EivizReplayStats;

/* One channel as the mixer reports it, so a host shows what is on air rather than what it
   last asked for. `playing` is 1 or 0. */
typedef struct EivizReplayChannelState {
    uint32_t channel_index;
    uint64_t source_id;
    uint32_t playing;
    int32_t speed_milli;
    uint64_t position_frame;
    uint64_t in_frame;
    uint64_t out_frame;
    uint32_t angle_id;
    uint64_t clip_uid_hash;
    uint64_t substituted_frames;
    uint32_t decode_ms_avg_milli;
    uint64_t decode_misses;
} EivizReplayChannelState;

/* Free space and a bitrate estimate for a prospective recording. */
typedef struct EivizReplayEstimateIn {
    uint32_t width;
    uint32_t height;
    uint32_t fps_num;
    uint32_t fps_den;
    uint32_t profile;
    uint32_t angle_count;
    const uint8_t *path;
    size_t path_len;
    uint64_t reserve_bytes;
} EivizReplayEstimateIn;

typedef struct EivizReplayEstimateOut {
    uint64_t free_bytes;
    uint64_t estimate_rate_bps;
    uint32_t remaining_secs;
    uint32_t path_writable;
} EivizReplayEstimateOut;

typedef struct EivizReplayAngleStats {
    uint32_t angle_id;
    uint64_t scene_gpu_id;
    uint32_t encode_ms_avg_milli;
    uint32_t encode_ms_max_milli;
    uint32_t encode_queue_len;
    uint32_t encode_queue_cap;
    uint64_t write_buffer_bytes;
    uint64_t write_buffer_cap;
    uint32_t write_latency_p95_ms;
    uint64_t frames_written;
    uint64_t dropped_readback;
    uint64_t dropped_encode;
    uint64_t dropped_write;
    uint64_t bytes_written;
    uint32_t segments;
} EivizReplayAngleStats;

typedef struct EivizLicenseStatus {
    uint32_t state;
    uint32_t plan;
    int64_t expires_at;
} EivizLicenseStatus;

#define EIVIZ_SRC_KIND_SCENE 0u
#define EIVIZ_SRC_KIND_MU_PREVIEW 1u
#define EIVIZ_SRC_KIND_MU_PROGRAM 2u
#define EIVIZ_SRC_KIND_MU_MULTIVIEW 3u
#define EIVIZ_SRC_KIND_INPUT 4u

#define EIVIZ_GEN_SOLID 0u
#define EIVIZ_GEN_BARS 1u

#define EIVIZ_SAVE_ALWAYS_LOW 0u
#define EIVIZ_SAVE_NOT_ON_PROGRAM 1u
#define EIVIZ_SAVE_NOT_ON_PREVIEW_OR_PROGRAM 2u
#define EIVIZ_SAVE_ALWAYS_FULL 3u
#define EIVIZ_SAVE_FLAG_MULTIVIEW 1u

typedef struct EivizRect {
    float x;
    float y;
    float width;
    float height;
} EivizRect;

typedef struct EivizCurve {
    uint32_t kind;
    float x1;
    float y1;
    float x2;
    float y2;
} EivizCurve;

typedef struct EivizOverlayDesc {
    uint64_t source_id;
    EivizRect rect;
    EivizRect crop;
    float opacity;
    int32_t z;
    uint32_t audio_follow;
    uint32_t hidden;
    const char *label;
    uint64_t layer_id;
} EivizOverlayDesc;

typedef struct EivizMotion {
    uint32_t duration_frames;
    uint32_t easing;
    float x1;
    float y1;
    float x2;
    float y2;
    uint32_t has_bezier;
} EivizMotion;

typedef struct EivizSceneCamera {
    float x;
    float y;
    float zoom;
} EivizSceneCamera;

typedef struct EivizSceneStateDesc {
    uint64_t id;
    const EivizOverlayDesc *layers;
    uint32_t layer_count;
    EivizMotion enter;
    EivizSceneCamera camera;
    uint32_t has_camera;
} EivizSceneStateDesc;

typedef struct EivizSequenceStepDesc {
    uint64_t state_id;
    EivizMotion motion;
    uint32_t has_motion;
    uint32_t hold_frames;
    /* Replay channel this step cues. Ignored when replay_active is zero. */
    uint32_t replay_channel;
    /* Non-zero when the step asks Replay to do something. */
    uint32_t replay_active;
    /* Start playing as soon as the step is reached. */
    uint32_t replay_play;
    /* Clip to cue; empty means the newest clip on the channel. */
    const uint8_t *replay_clip;
    size_t replay_clip_len;
} EivizSequenceStepDesc;

typedef struct EivizSceneSequenceDesc {
    uint64_t id;
    const EivizSequenceStepDesc *steps;
    uint32_t step_count;
} EivizSceneSequenceDesc;

typedef struct EivizReachedLayer {
    uint64_t layer_id;
    uint64_t state_id;
} EivizReachedLayer;

typedef struct EivizActiveMove {
    uint64_t move_id;
    uint64_t state_id;
    uint64_t sequence_id;
    float progress;
    uint32_t layer_count;
} EivizActiveMove;

typedef struct EivizActiveSequence {
    uint64_t sequence_id;
    uint32_t step_index;
    uint32_t reverse;
    uint32_t holding;
} EivizActiveSequence;

typedef struct EivizUnitState {
    uint64_t program_source;
    uint64_t preview_source;
    float mix;
    uint32_t transition_kind;
    uint32_t mv_slot_count;
    uint64_t mv_slots[16];
    uint32_t transition_easing;
    uint32_t transition_direction;
    uint32_t keep_preview;
    uint32_t pad;
    float dip_r;
    float dip_g;
    float dip_b;
    float dip_a;
    uint64_t incoming_source;
    float softness;
    float param;
} EivizUnitState;

typedef struct EivizVideoInfo {
    uint32_t playing;
    uint32_t is_file;
    int64_t position_hns;
    int64_t duration_hns;
} EivizVideoInfo;

typedef struct EivizSourceStatus {
    uint32_t connected;
    uint32_t has_video;
} EivizSourceStatus;

typedef struct EivizVideoCaptureInfo {
    uint8_t id[512];
    uint8_t name[256];
} EivizVideoCaptureInfo;

typedef struct EivizVideoCaptureMode {
    uint32_t width;
    uint32_t height;
    uint32_t fps_num;
    uint32_t fps_den;
    uint32_t format;
} EivizVideoCaptureMode;

typedef struct EivizAudioPeak {
    uint64_t source_id;
    float left;
    float right;
} EivizAudioPeak;

typedef struct EivizMixerStats {
    float render_ms;
    float frame_budget_ms;
    uint64_t ram_bytes;
    uint64_t vram_bytes;
    uint64_t compose_vram_bytes;
    uint64_t delay_vram_bytes;
    uint64_t surface_lost;
    /* Appended after the first layout; a host built against the smaller struct
       never reads them. The skip rate between two samples is what says the show
       missed frames — the raw render time can carry a vsync wait every Fifo
       present pays even while things are healthy. */
    uint64_t frames_rendered;
    uint64_t frames_skipped;
} EivizMixerStats;

typedef struct EivizMixerRuntimeStats {
    uint64_t uptime_ms;
    uint64_t render_skipped;
    /// Frames composed since start. Its growth rate is the master frame rate.
    uint64_t frames_rendered;
    uint64_t input_queue_dropped;
    uint32_t output_omt;
    uint32_t output_ndi;
    uint32_t output_decklink;
    uint32_t output_omt_subscribed;
    uint32_t output_ndi_connections;
    uint32_t stream_slow;
    uint32_t stream_lag_ms;
    uint32_t stream_fps_milli;
    uint32_t stream_target_fps_milli;
    uint64_t stream_dropped;
} EivizMixerRuntimeStats;

typedef struct EivizInputRuntimeStats {
    uint64_t source_id;
    uint64_t uptime_ms;
    uint64_t queue_dropped;
} EivizInputRuntimeStats;

typedef struct EivizOutputRuntimeStats {
    uint64_t output_id;
    uint32_t transport;
    uint64_t uptime_ms;
    uint32_t connections;
    uint32_t enabled;
} EivizOutputRuntimeStats;

typedef struct EivizMixerRebarInfo {
    uint32_t available;
    uint32_t active;
    uint32_t uma;
    uint32_t gpu_upload_heaps;
    uint64_t bar_bytes;
    uint64_t vram_bytes;
    uint8_t adapter[128];
} EivizMixerRebarInfo;

typedef struct EivizSourceUsage {
    uint64_t source_id;
    uint32_t width;
    uint32_t height;
    uint64_t ram_bytes;
    uint64_t vram_bytes;
    float gpu_pct;
} EivizSourceUsage;

typedef struct EivizAudioDeviceInfo {
    uint32_t kind;
    uint32_t channels;
    uint8_t id[256];
    uint8_t name[256];
    uint32_t direction;
    uint32_t caps;
} EivizAudioDeviceInfo;

typedef struct EivizAudioBusInfo {
    uint64_t id;
    uint32_t device_kind;
    int32_t map_left;
    int32_t map_right;
    float gain;
    uint32_t mute;
    uint8_t device_id[256];
} EivizAudioBusInfo;

uint32_t mixer_ping(void);
int32_t mixer_pro_prepare(const char *path);
int32_t mixer_pro_copy_error(uint8_t *out, size_t cap);
int32_t mixer_create(uint64_t adapter_luid, uint32_t fps_num, uint32_t fps_den);
int32_t mixer_create_with_backend(uint32_t backend, uint64_t adapter_luid, uint32_t fps_num, uint32_t fps_den);
uint32_t mixer_backend(void);
void mixer_destroy(void);
int32_t mixer_create_unit(uint64_t unit_id, uint32_t width, uint32_t height);
int32_t mixer_destroy_unit(uint64_t unit_id);
int32_t mixer_unit_configure(uint64_t unit_id, uint32_t width, uint32_t height, uint32_t fps_num, uint32_t fps_den);
int32_t mixer_define_scene(uint64_t scene_id, uint32_t width, uint32_t height, uint32_t count, const EivizOverlayDesc *layers);
int32_t mixer_scene_camera_define(uint64_t scene_id, EivizSceneCamera camera);
int32_t mixer_scene_show_pose(uint64_t scene_id, uint32_t count, const EivizOverlayDesc *layers, EivizSceneCamera camera, uint32_t has_camera, uint64_t state_id);
int32_t mixer_scene_states_define(uint64_t scene_id, const EivizSceneStateDesc *states, uint32_t count);
int32_t mixer_scene_sequences_define(uint64_t scene_id, const EivizSceneSequenceDesc *sequences, uint32_t count);
int32_t mixer_scene_go_to(uint64_t scene_id, uint64_t state_id);
int32_t mixer_scene_sequence(uint64_t scene_id, uint64_t sequence_id, uint32_t op);
int32_t mixer_scene_anim_state(
    uint64_t scene_id,
    EivizReachedLayer *reached,
    uint32_t reached_cap,
    uint32_t *reached_count,
    EivizActiveMove *moves,
    uint32_t moves_cap,
    uint32_t *moves_count,
    EivizActiveSequence *sequences,
    uint32_t sequences_cap,
    uint32_t *sequences_count,
    uint64_t *camera_state);
int32_t mixer_destroy_scene(uint64_t scene_id);
int32_t mixer_define_generator(uint64_t id, uint32_t kind, float r, float g, float b, float a, uint32_t scroll);
int32_t mixer_define_mix_input(uint64_t id, uint64_t target_id, uint32_t source_kind, uint32_t delay);
int32_t mixer_generator_set_tone(uint64_t id, float hz, float level_dbfs);
int32_t mixer_unit_attach_native(uint64_t unit_id, uint32_t kind, uint32_t native_kind, intptr_t handle, uint32_t width, uint32_t height);
int32_t mixer_unit_resize_native(uint64_t unit_id, uint32_t kind, uint32_t native_kind, intptr_t handle, uint32_t width, uint32_t height);
/* Detach is teardown, so it always reports the surface as gone: a surface the mixer
   never attached, and a mixer that has already been destroyed, both return EIVIZ_OK.
   Hosts call this from window-close and view-teardown code, where there is nowhere
   for an error to go. A surface kind this OS cannot use is still an argument error. */
int32_t mixer_unit_detach_native(uint64_t unit_id, uint32_t kind, uint32_t native_kind, intptr_t handle);
int32_t mixer_attach_monitor_native(uint64_t monitor_id, uint64_t source_id, uint32_t native_kind, intptr_t handle, uint32_t width, uint32_t height);
int32_t mixer_resize_monitor(uint64_t monitor_id, uint32_t width, uint32_t height);
/* Same contract as mixer_unit_detach_native. */
int32_t mixer_detach_monitor(uint64_t monitor_id);
int32_t mixer_monitor_set_source(uint64_t monitor_id, uint64_t source_id);
int32_t mixer_unit_set_state(uint64_t unit_id, const EivizUnitState *state);
int32_t mixer_unit_set_overlays(uint64_t unit_id, const EivizOverlayDesc *overlays, uint32_t count);
int32_t mixer_unit_get_state(uint64_t unit_id, EivizUnitState *out);
int32_t mixer_unit_cut(uint64_t unit_id, uint32_t swap, uint64_t incoming_source);
int32_t mixer_unit_auto(uint64_t unit_id, uint32_t kind, uint32_t duration_frames, uint32_t swap, uint32_t keep_preview, const EivizCurve *curve, uint32_t direction, float dip_r, float dip_g, float dip_b, float dip_a, uint64_t incoming_source, float softness, float param);
int32_t mixer_unit_overlay_auto(uint64_t unit_id, uint32_t target_enabled, uint32_t duration_frames, const EivizOverlayDesc *desc, const EivizCurve *curve);
int32_t mixer_unit_set_custom_wgsl(uint64_t unit_id, const char *wgsl);
int32_t mixer_validate_custom_wgsl(const char *wgsl);
int32_t mixer_register_source(uint64_t id, uint32_t width, uint32_t height, uint32_t format);
int32_t mixer_push_frame(uint64_t id, const uint8_t *ptr, uint32_t stride, uint32_t height, int64_t pts);
int32_t mixer_push_audio(uint64_t id, int32_t sample_rate, int32_t channels, uint32_t frames, int64_t pts, const float *planar);
int32_t mixer_load_still(uint64_t id, const char *path);
int32_t mixer_video_start(uint64_t id, const char *path, uint32_t capture, uint32_t format, uint32_t width, uint32_t height, uint32_t fps_num, uint32_t fps_den, uint32_t frame_buffer_frames);
int32_t mixer_video_start_ex(uint64_t id, const char *path, uint32_t capture, uint32_t format, uint32_t width, uint32_t height, uint32_t fps_num, uint32_t fps_den, uint32_t frame_buffer_frames, uint32_t decode_path);
int32_t mixer_video_enum_captures(EivizVideoCaptureInfo *out, uint32_t cap);
int32_t mixer_video_enum_capture_modes(const char *device_id, EivizVideoCaptureMode *out, uint32_t cap);
int32_t mixer_video_set_playing(uint64_t id, uint32_t playing);
int32_t mixer_video_set_loop(uint64_t id, uint32_t looping);
int32_t mixer_video_seek(uint64_t id, int64_t hns);
int32_t mixer_video_copy_info(uint64_t id, EivizVideoInfo *out);
int32_t mixer_desktop_enum_targets(uint8_t *out, size_t cap);
int32_t mixer_desktop_start(uint64_t id, const char *target, uint32_t cursor, uint32_t fps_num, uint32_t fps_den, uint32_t frame_buffer_frames);
int32_t mixer_source_status(uint64_t id, EivizSourceStatus *out);
int32_t mixer_source_copy_error(uint64_t id, uint8_t *out, size_t cap);
int32_t mixer_omt_connect(uint64_t id, const char *address, uint32_t use_gpu, uint32_t frame_buffer_frames, uint32_t quality, uint32_t decode_exact);
int32_t mixer_ndi_connect(uint64_t id, const char *address, uint32_t frame_buffer_frames, uint32_t quality_policy);
int32_t mixer_set_live_save(uint64_t id, uint32_t mode, uint32_t flags);
int32_t mixer_omt_set_quality(uint64_t id, uint32_t quality);
int32_t mixer_omt_start_send(uint64_t unit_id, const char *name);
int32_t mixer_output_add(uint64_t output_id, uint32_t transport, const char *name, uint32_t source_kind, uint64_t source_id, uint64_t unit_id, uint32_t use_gpu, uint64_t audio_bus_id, uint32_t skip_idle_encode, uint32_t width, uint32_t height, uint32_t fps_num, uint32_t fps_den);
int32_t mixer_output_add_ex(uint64_t output_id, uint32_t transport, const char *name, uint32_t source_kind, uint64_t source_id, uint64_t unit_id, uint32_t use_gpu, uint64_t audio_bus_id, uint32_t skip_idle_encode, uint32_t width, uint32_t height, uint32_t fps_num, uint32_t fps_den, const char *config_json);
int32_t mixer_capabilities(EivizCapabilities *out);
int32_t mixer_replay_copy_stats(EivizReplayStats *stats, void *angles, uint32_t cap);
int32_t mixer_replay_record(uint32_t on);
int32_t mixer_replay_mark_in(uint64_t *out_frame);
int32_t mixer_replay_copy_recording_uuid(uint8_t *out, size_t cap);
int32_t mixer_replay_mark_out(uint64_t *out_in, uint64_t *out_out, uint8_t *uuid, size_t cap);
int32_t mixer_replay_configure(const char *json);
int32_t mixer_replay_channel_cue(uint32_t channel, uint32_t angle_id, uint64_t in_frame, uint64_t out_frame, const char *recording_uuid);
int32_t mixer_replay_channel_transport(uint32_t channel, uint32_t playing, int32_t speed_milli, int64_t seek_frame);
int32_t mixer_replay_channel_jump_to_now(uint32_t channel);
/* Relative step inside the clip on air, in frames. */
int32_t mixer_replay_channel_step(uint32_t channel, int32_t delta);
/* Loops the channel's playlist at its end. */
int32_t mixer_replay_loop(uint32_t channel, uint32_t on);
/* Keeps the last clip running into the recording past its out point, instead of stopping
   there. Not looping: the last clip is held and the timecode climbs through what followed. */
int32_t mixer_replay_hold_last(uint32_t channel, uint32_t on);
int32_t mixer_replay_chase(uint32_t channel, uint32_t on);
/* Keeps a scratch/whole-recording playback following newly recorded frames instead of
   stopping at the out point it was cued with. Playlist clips keep their cut point. */
int32_t mixer_replay_chase(uint32_t channel, uint32_t on);
/* Per-channel live state, so a host shows what the mixer is doing rather than what it
   last asked for. Returns how many entries were written. */
int32_t mixer_replay_copy_channels(EivizReplayChannelState *out, uint32_t cap);
/* Free space and a bitrate estimate for a prospective recording. */
int32_t mixer_replay_estimate(const EivizReplayEstimateIn *input, EivizReplayEstimateOut *out);
/* Waveform: buckets per second, how many an angle has, and how to read them. */
uint32_t mixer_replay_peak_rate(void);
uint32_t mixer_replay_peak_count(uint32_t angle_id, uint32_t *dropped);
int32_t mixer_replay_copy_peaks(uint32_t angle_id, uint32_t from, float *min_out, float *max_out, uint32_t cap);
uint32_t mixer_replay_peak_count_recording(const char *uuid, uint32_t angle_id, uint32_t *dropped);
int32_t mixer_replay_copy_peaks_recording(const char *uuid, uint32_t angle_id, uint32_t from, float *min_out, float *max_out, uint32_t cap);
/* Export. Range reports the recorded frames of one angle; progress is JSON. */
int32_t mixer_replay_angle_range(uint32_t angle_id, uint64_t *first, uint64_t *last);
int32_t mixer_replay_copy_proxy(uint32_t angle_id, uint64_t frame, uint8_t *pixels, size_t cap, uint32_t *width, uint32_t *height, uint32_t *stride);
int32_t mixer_replay_export_start(const char *json);
int32_t mixer_replay_export_progress(uint8_t *out, size_t cap, size_t *written);
int32_t mixer_replay_export_cancel(void);
int32_t mixer_license_install(const char *ticket);
int32_t mixer_license_status(EivizLicenseStatus *out, uint8_t *ticket_id, size_t cap);
int32_t mixer_license_clear(void);
int32_t mixer_license_email(uint8_t *out, size_t cap);
int32_t mixer_machine_fingerprint(uint8_t *out, size_t cap);
int32_t mixer_secret_set(const char *name, const char *value);
int32_t mixer_decklink_connect(uint64_t id, const char *device, const char *mode, uint32_t frame_buffer_frames);
int32_t mixer_decklink_enum_devices(uint8_t *out, size_t cap);
int32_t mixer_decklink_enum_modes(const char *device, uint8_t *out, size_t cap);
int32_t mixer_snapshot(uint64_t unit_id, uint32_t kind, const char *path);
int32_t mixer_output_remove(uint64_t output_id);
int32_t mixer_omt_discover(uint8_t *out, size_t cap);
int32_t mixer_ndi_discover(uint8_t *out, size_t cap);
int32_t mixer_destroy_source(uint64_t id);
int32_t mixer_flush_audio(uint64_t id);
int32_t mixer_bind_multiview(uint64_t scene_id, uint64_t preview_unit, uint64_t program_unit);
int32_t mixer_copy_follow_audio(float *out, uint32_t cap);
int32_t mixer_copy_audio_peaks(EivizAudioPeak *out, uint32_t cap);
int32_t mixer_copy_source_usage(EivizSourceUsage *out, uint32_t cap);
int32_t mixer_copy_stats(EivizMixerStats *out);
int32_t mixer_copy_runtime_stats(EivizMixerRuntimeStats *out);
int32_t mixer_reset_metrics(void);
int32_t mixer_copy_input_stats(EivizInputRuntimeStats *out, uint32_t cap);
int32_t mixer_copy_output_stats(EivizOutputRuntimeStats *out, uint32_t cap);
int32_t mixer_copy_rebar_info(EivizMixerRebarInfo *out);
int32_t mixer_set_rebar_optimization(uint32_t enabled);
int32_t mixer_set_ndi_gpu_upload(uint32_t enabled);
int32_t mixer_set_bus_colors(uint8_t prv_r, uint8_t prv_g, uint8_t prv_b, uint8_t pgm_r, uint8_t pgm_g, uint8_t pgm_b, uint8_t in_r, uint8_t in_g, uint8_t in_b);
int32_t mixer_set_mv_label(uint64_t scene_id, float size, uint32_t percent, uint32_t top);
int32_t mixer_set_frame_buffer(uint32_t frames);
int32_t mixer_set_monitor_present_interval(uint64_t monitor_id, uint32_t frames);
int32_t mixer_thumb_set(uint64_t source_id, uint32_t width, uint32_t height, uint32_t interval);
int32_t mixer_thumb_read(uint64_t source_id, uint8_t *buf, size_t cap, uint32_t *out_w, uint32_t *out_h, uint32_t *out_stride);
int32_t mixer_last_error(uint8_t *out, size_t cap);
int32_t mixer_take_fatal(uint8_t *out, size_t cap);
int32_t mixer_session_load(const char *path, uint8_t *out, size_t cap);
int32_t mixer_session_has_assets(const char *path);
int32_t mixer_session_import(const char *export_path, const char *session_dest, const char *media_dir, uint8_t *out, size_t cap);
/// Revision of the control session, so the host can notice external edits.
uint64_t mixer_session_revision(void);

/// Copies the control session document as JSON. Returns the byte count, or -1 when
/// the buffer is too small.
int32_t mixer_session_copy_json(uint8_t *out, size_t cap);

int32_t mixer_session_current_path(uint8_t *out, size_t cap);
int32_t mixer_session_save(const char *path, const uint8_t *json, size_t len);
int32_t mixer_session_export(const char *path, const uint8_t *json, size_t len);
int32_t mixer_session_canonicalize(const uint8_t *json, size_t len, uint8_t *out, size_t cap);
int32_t mixer_session_clear_current(void);
int32_t mixer_session_history(const char *path, uint8_t *out, size_t cap);
int32_t mixer_session_load_rev(const char *path, uint32_t index, uint8_t *out, size_t cap);
int32_t mixer_session_publish(const uint8_t *json, size_t len);
int32_t mixer_session_replace(const uint8_t *json, size_t len, uint64_t expected_revision);
/* Applies one session mutation (`{"kind": "..."}`). The core applies it to the live
   document, so an edit another window made in the meantime is kept. */
int32_t mixer_session_mutate(const uint8_t *json, size_t len);
/* Adds an input whose source the host already started. The document is updated and
   published without reconciling, so capture devices are not restarted. */
int32_t mixer_session_register_input(const uint8_t *json, size_t len);
int32_t mixer_poll_events(uint64_t after, uint8_t *out, size_t cap);
int32_t mixer_api_configure(uint32_t enabled, uint32_t port, const char *user, const char *pass);
int32_t mixer_api_listen_owner(uint8_t *out, size_t cap);
int32_t mixer_tcp_configure(uint32_t enabled);
int32_t mixer_tcp_listen_owner(uint8_t *out, size_t cap);
int32_t mixer_ws_configure(uint32_t enabled, uint32_t port);
int32_t mixer_ws_configure_bind(uint32_t enabled, const char *host, uint32_t port);
int32_t mixer_ws_configure_owned(uint32_t enabled, const char *host, uint32_t port, const char *token, const char *max_role, const char *media_directory);
int32_t mixer_ws_listen_owner(uint8_t *out, size_t cap);
int32_t mixer_copy_snapshot(uint8_t *out, size_t cap);
int32_t mixer_audio_unit_bus_set(uint64_t unit_id, uint32_t device_kind, const char *device_id, int32_t map_left, int32_t map_right);
int32_t mixer_audio_headphone_set(uint32_t device_kind, const char *device_id, int32_t map_left, int32_t map_right);
int32_t mixer_audio_unit_bus_get(uint64_t unit_id, EivizAudioBusInfo *out);
int32_t mixer_audio_set_input(uint64_t id, const uint64_t *units, uint32_t count, float gain, uint32_t mute);
int32_t mixer_audio_set_bus_gain(uint64_t id, float gain, uint32_t mute);
int32_t mixer_audio_set_unit_link(uint64_t unit_id, uint32_t mode);
int32_t mixer_audio_set_headphone_cue(uint64_t unit_id);
int32_t mixer_audio_set_headphone_listen(uint32_t kind, uint64_t id);
int32_t mixer_audio_set_headphone_copy_monitor(uint32_t enabled);
int32_t mixer_audio_enum_devices(uint32_t kind, EivizAudioDeviceInfo *out, uint32_t cap);
int32_t mixer_audio_device_channels(uint32_t kind, const char *device_id);
int32_t mixer_audio_device_io_channels(uint32_t kind, const char *device_id, int32_t *inputs, int32_t *outputs);
int32_t mixer_audio_process_list(uint8_t *out, size_t cap);

// Measures the replay encoder and the target drive, and writes the capacity as
// JSON. Returns EIVIZ_ERR_BUFFER_TOO_SMALL when `cap` is too small; `written` still
// receives the size the caller needs, so it can retry with that buffer.
int32_t mixer_bench_capacity(
    const uint8_t *path,
    size_t path_len,
    uint32_t width,
    uint32_t height,
    uint8_t *out,
    size_t cap,
    size_t *written);
// Stream encoder API. RTMP is not an Output; it is an encoder plus destinations.
int32_t mixer_stream_encoder_add(
    uint64_t encoder_id, uint32_t source_kind, uint64_t source_id, uint64_t unit_id,
    uint64_t audio_unit_id, uint32_t width, uint32_t height, uint32_t fps_num,
    uint32_t fps_den, uint32_t video_bitrate, uint32_t audio_bitrate, uint32_t keyint,
    uint32_t video_only, uint32_t encoder_threads, uint32_t buffer_ms, uint32_t encoder,
    uint32_t complexity, uint32_t ref_frames, uint32_t cabac, uint32_t deblock,
    uint32_t background_detection, uint32_t adaptive_quant, uint32_t scene_change,
    uint32_t audio_delay_ms, const char *encoder_device);
int32_t mixer_stream_encoder_remove(uint64_t encoder_id);
// Encoder devices a kind can build, as a JSON array of {"name","hardware"}.
// encoder_kind: 0 OpenH264, 1 VideoToolbox, 2 MediaFoundation. Writes the
// required byte count to *needed and returns ERR_BUFFER_TOO_SMALL when cap is
// too small (a null buffer with cap 0 asks for the size only).
int32_t mixer_stream_encoder_devices(
    uint32_t encoder_kind, uint8_t *out, size_t cap, size_t *needed);
int32_t mixer_stream_destination_add(
    uint64_t encoder_id, uint64_t destination_id, const char *url, const char *secret_ref);
int32_t mixer_stream_destination_remove(uint64_t encoder_id, uint64_t destination_id);
int32_t mixer_stream_destination_stats(
    uint64_t encoder_id, uint64_t destination_id, uint32_t *connected,
    uint64_t *video_frames, uint64_t *dropped, uint32_t *bitrate,
    uint32_t *encoder_threads, uint32_t *media_lag_ms, uint32_t *sent_fps_milli,
    uint8_t *message, size_t message_cap);

int32_t mixer_audio_capture_start(uint64_t id, uint32_t kind, const char *device_id, uint32_t mode, int32_t map_left, int32_t map_right, const char *process_exe, const char *process_aumid);
int32_t mixer_audio_capture_stop(uint64_t id);

#ifdef __cplusplus
}
#endif

#endif
