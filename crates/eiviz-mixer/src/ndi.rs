use crate::guard::LockExt;
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering};
use std::sync::{Arc, Mutex, OnceLock};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

use avconduit::{
    AudioFrame, ConduitError, Discovery, DiscoveryConfig, Event, Kinds, Metadata, PixelFormat,
    Receiver, ReceiverConfig, SampleFormat, Sender, SenderConfig, SourceId, SourceInfo,
    StreamQuality, VideoFrame,
};

use crate::abi::FMT_BGRA;
use crate::upload::{
    AudioPacket, CpuFormat, GpuIngest, GpuUploadRing, GpuVideoFrame, UploadStore,
    ingest_audio_live, write_slot,
};

/// The receive thread's poll interval. Short enough that a quality change and
/// audio drain do not add a frame of latency.
const RECV_POLL: Duration = Duration::from_millis(4);

/// How long a drop to the reduced stream waits, so a take or a T-bar that
/// passes over an input does not make the receiver flap between streams.
const QUALITY_DEBOUNCE: Duration = Duration::from_millis(200);

/// How long discovery waits for the first source when the caller asks for one.
const DISCOVERY_WAIT: Duration = Duration::from_secs(5);

/// How long the startup warm-up keeps the browse alive before returning.
const DISCOVERY_WARMUP: Duration = Duration::from_secs(2);

/// One discovery instance for the process: the browse stays alive, so a
/// `SourceId` learned from it stays usable.
static DISCOVERY: OnceLock<Result<Discovery, String>> = OnceLock::new();

fn discovery() -> Result<&'static Discovery, String> {
    match DISCOVERY.get_or_init(|| {
        Discovery::new(DiscoveryConfig::default())
            .map_err(|error| format!("NDI discovery: {error}"))
    }) {
        Ok(discovery) => Ok(discovery),
        Err(error) => Err(error.clone()),
    }
}

fn refresh(discovery: &Discovery) -> Result<Vec<SourceInfo>, String> {
    discovery
        .refresh()
        .map_err(|error| format!("NDI discovery refresh: {error}"))?;
    Ok(discovery.sources())
}

fn names_of(sources: &[SourceInfo]) -> Vec<String> {
    sources.iter().map(|source| source.name.clone()).collect()
}

/// Starts the browse early so the first discovery list is populated.
pub fn warm_finder() {
    let Ok(discovery) = discovery() else {
        return;
    };
    let deadline = Instant::now() + DISCOVERY_WARMUP;
    while Instant::now() < deadline {
        if refresh(discovery).is_ok_and(|sources| !sources.is_empty()) {
            return;
        }
        thread::sleep(Duration::from_millis(100));
    }
}

pub fn discover_sources() -> Result<Vec<String>, String> {
    let discovery = discovery()?;
    let deadline = Instant::now() + DISCOVERY_WAIT;
    loop {
        let sources = refresh(discovery)?;
        if !sources.is_empty() || Instant::now() >= deadline {
            return Ok(names_of(&sources));
        }
        thread::sleep(Duration::from_millis(100));
    }
}

/// Snapshot only. Control-plane discover must not block live ops for 5s.
pub fn current_source_names() -> Result<Vec<String>, String> {
    let discovery = discovery()?;
    refresh(discovery).map(|sources| names_of(&sources))
}

/// How long a connect waits for a named source to appear in discovery.
const CONNECT_DISCOVERY_WAIT: Duration = Duration::from_secs(2);

/// What a connect query resolved to.
enum Target {
    /// A source the running discovery knows about.
    Discovered(SourceId),
    /// `host:port` after the name in `name@host:port`, or the whole query when
    /// it names no source. Opening by address skips discovery.
    Address(String),
}

fn resolve_target(query: &str) -> Result<Target, String> {
    let trimmed = query.trim();
    if trimmed.is_empty() {
        return Err("NDI source name is empty".into());
    }
    let discovery = discovery()?;
    let deadline = Instant::now() + CONNECT_DISCOVERY_WAIT;
    loop {
        let sources = refresh(discovery)?;
        if let Some(source) = sources
            .iter()
            .find(|source| source.name.eq_ignore_ascii_case(trimmed))
        {
            return Ok(Target::Discovered(source.id.clone()));
        }
        let needle = trimmed.to_ascii_lowercase();
        let matches: Vec<&SourceInfo> = sources
            .iter()
            .filter(|source| source.name.to_ascii_lowercase().contains(&needle))
            .collect();
        if let [only] = matches.as_slice() {
            return Ok(Target::Discovered(only.id.clone()));
        }
        if Instant::now() >= deadline {
            break;
        }
        thread::sleep(Duration::from_millis(100));
    }
    if let Some((name, address)) = trimmed.rsplit_once('@') {
        let name = name.trim();
        let address = address.trim();
        if !name.is_empty() && !address.is_empty() {
            return Ok(Target::Address(address.to_string()));
        }
    }
    Err(format!("NDI source {trimmed:?} is not visible"))
}

/// The receive-quality policy of one input, as the internal ABI spells it.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum QualityPolicy {
    /// Full only on PGM.
    Program,
    /// Full on PGM or PVW (the default).
    ProgramPreview,
    AlwaysFull,
    AlwaysReduced,
}

impl QualityPolicy {
    fn from_abi(value: u32) -> Self {
        match value {
            crate::abi::NDI_QUALITY_PROGRAM => Self::Program,
            crate::abi::NDI_QUALITY_PROGRAM_PREVIEW => Self::ProgramPreview,
            crate::abi::NDI_QUALITY_ALWAYS_FULL => Self::AlwaysFull,
            crate::abi::NDI_QUALITY_ALWAYS_REDUCED => Self::AlwaysReduced,
            _ => Self::ProgramPreview,
        }
    }

    /// The stream this input should be asking for right now.
    fn want_full(self, on_program: bool, on_preview: bool) -> bool {
        match self {
            Self::Program => on_program,
            Self::ProgramPreview => on_program || on_preview,
            Self::AlwaysFull => true,
            Self::AlwaysReduced => false,
        }
    }
}

fn quality_label(quality: StreamQuality) -> &'static str {
    match quality {
        StreamQuality::Full => "full",
        StreamQuality::Reduced => "reduced",
    }
}

fn pts_100ns(pts: Option<Duration>) -> i64 {
    pts.map(|pts| i64::try_from(pts.as_nanos() / 100).unwrap_or(i64::MAX))
        .unwrap_or(0)
}

fn epoch_ms() -> u64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|elapsed| u64::try_from(elapsed.as_millis()).unwrap_or(u64::MAX))
        .unwrap_or(0)
}

pub struct NdiReceiver {
    stop: Arc<AtomicBool>,
    on_program: Arc<AtomicBool>,
    on_preview: Arc<AtomicBool>,
    /// Epoch millis until which the next take keeps the full stream. Set when a
    /// cut or transition is issued, before the first program frame is composed.
    boost_until_ms: Arc<AtomicU64>,
    join: Option<JoinHandle<()>>,
}

impl NdiReceiver {
    #[allow(clippy::too_many_arguments)]
    pub fn start(
        source_id: u64,
        address: String,
        uploads: Arc<Mutex<UploadStore>>,
        gpu: Option<GpuIngest>,
        frame_buffer_frames: u32,
        quality_policy: u32,
    ) -> Result<Self, String> {
        let depth = frame_buffer_frames.clamp(1, 8);
        let policy = QualityPolicy::from_abi(quality_policy);
        let target = resolve_target(&address)?;
        let config = ReceiverConfig {
            kinds: Kinds::VIDEO | Kinds::AUDIO,
            // The relay transport decodes to RGBA8; ask for it explicitly so a
            // change in the transport's native layout cannot reach ingest.
            preferred_format: Some(PixelFormat::Rgba8),
            ..ReceiverConfig::default()
        };
        let receiver = match target {
            Target::Discovered(id) => Receiver::open(id, config),
            Target::Address(address) => Receiver::open_at(&address, config),
        }
        .map_err(|error| format!("NDI receive {source_id}: {error}"))?;
        let stop = Arc::new(AtomicBool::new(false));
        let on_program = Arc::new(AtomicBool::new(false));
        let on_preview = Arc::new(AtomicBool::new(false));
        let boost_until_ms = Arc::new(AtomicU64::new(0));
        let stop_thread = Arc::clone(&stop);
        let on_program_thread = Arc::clone(&on_program);
        let on_preview_thread = Arc::clone(&on_preview);
        let boost_thread = Arc::clone(&boost_until_ms);
        let join = thread::Builder::new()
            .name(format!("eiviz-ndi-{source_id}"))
            .spawn(move || {
                receive_loop(
                    source_id,
                    receiver,
                    policy,
                    uploads,
                    gpu,
                    depth,
                    stop_thread,
                    on_program_thread,
                    on_preview_thread,
                    boost_thread,
                );
            })
            .map_err(|error| error.to_string())?;
        Ok(Self {
            stop,
            on_program,
            on_preview,
            boost_until_ms,
            join: Some(join),
        })
    }

    /// Publishes the input's PGM/PVW role to the receive thread. The thread
    /// translates the role through the input's policy and asks the open
    /// session for the matching stream.
    pub fn apply_roles(&self, on_program: bool, on_preview: bool) {
        self.on_program.store(on_program, Ordering::Relaxed);
        self.on_preview.store(on_preview, Ordering::Relaxed);
    }

    /// Keep the full stream for `duration` from now. A cut or transition calls
    /// this when it is issued so the switch starts before the first program
    /// frame, instead of waiting for the PGM role to reach the receive thread.
    pub fn boost_full(&self, duration: Duration) {
        let now = epoch_ms();
        let until = now.saturating_add(u64::try_from(duration.as_millis()).unwrap_or(u64::MAX));
        self.boost_until_ms.fetch_max(until, Ordering::Relaxed);
    }
}

impl Drop for NdiReceiver {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Relaxed);
        if let Some(join) = self.join.take() {
            crate::diag::join_timeout(join, Duration::from_secs(2), "ndi-recv");
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn receive_loop(
    source_id: u64,
    receiver: Receiver,
    policy: QualityPolicy,
    uploads: Arc<Mutex<UploadStore>>,
    gpu: Option<GpuIngest>,
    depth: u32,
    stop: Arc<AtomicBool>,
    on_program: Arc<AtomicBool>,
    on_preview: Arc<AtomicBool>,
    boost_until_ms: Arc<AtomicU64>,
) {
    {
        let mut store = uploads.lock_or_recover();
        store.ensure_playout(
            source_id,
            16,
            16,
            CpuFormat::from_abi(FMT_BGRA).expect("BGRA"),
            depth,
        );
    }
    // RGBA8 -> BGRA staging, reused for every frame. The ingest contract and
    // the CPU/GPU rings stay BGRA; only the transport's layout differs.
    let mut staging = Vec::new();
    let mut quality = receiver.requested_quality();
    let mut dropped_at: Option<Instant> = None;
    let mut last_size: Option<(u32, u32)> = None;
    let mut peer_reported = false;
    let mut metadata_logged = false;
    let mut format_error = false;
    let mut gpu_ring = GpuUploadRing::new();
    #[cfg(any(windows, target_os = "macos"))]
    let mut ingest_ring: Option<crate::rebar::FrameIngestRing> = None;
    let mut gpu_warned = false;
    let mut last_error = String::new();

    while !stop.load(Ordering::Relaxed) && !crate::diag::is_fatal() {
        let boosted = boost_until_ms.load(Ordering::Relaxed) > epoch_ms();
        let wanted = boosted
            || policy.want_full(
                on_program.load(Ordering::Relaxed),
                on_preview.load(Ordering::Relaxed),
            );
        let target = if wanted {
            dropped_at = None;
            StreamQuality::Full
        } else if dropped_at.get_or_insert_with(Instant::now).elapsed() >= QUALITY_DEBOUNCE {
            StreamQuality::Reduced
        } else {
            quality
        };
        if target != quality && (wanted || target == StreamQuality::Reduced) {
            match receiver.request_quality(target) {
                Ok(()) => {
                    quality = target;
                    crate::diag::info(&format!(
                        "eiviz ndi {source_id}: requested the {} stream (pgm={} pvw={})",
                        quality_label(target),
                        on_program.load(Ordering::Relaxed),
                        on_preview.load(Ordering::Relaxed),
                    ));
                }
                Err(ConduitError::Unsupported(what)) => {
                    quality = target;
                    crate::diag::warn(&format!(
                        "eiviz ndi {source_id}: this transport cannot change quality: {what}"
                    ));
                }
                Err(error) => {
                    // The receiver still remembers the request and asks for it
                    // again after a reconnect, so one log line is enough.
                    crate::diag::error_throttled(&format!(
                        "eiviz ndi {source_id}: quality request failed: {error}"
                    ));
                    quality = target;
                }
            }
        }

        match receiver.recv(RECV_POLL) {
            Some(Event::Video(frame)) => {
                if frame.format() != PixelFormat::Rgba8 {
                    if !format_error {
                        format_error = true;
                        crate::diag::error(&format!(
                            "eiviz ndi {source_id}: refused a {:?} picture; ingest needs RGBA8",
                            frame.format()
                        ));
                    }
                } else {
                    let size = (frame.width(), frame.height());
                    if last_size != Some(size) {
                        last_size = Some(size);
                        let statistics = receiver.statistics();
                        crate::diag::info(&format!(
                            "eiviz ndi {source_id}: requested={} received={}x{} frames={} reconnects={}",
                            quality_label(receiver.requested_quality()),
                            frame.width(),
                            frame.height(),
                            statistics.video.frames,
                            statistics.reconnects,
                        ));
                    }
                    if let Some(bgra) = rgba_to_bgra(&frame, &mut staging) {
                        ingest_video(
                            &uploads,
                            gpu.as_ref(),
                            &mut gpu_ring,
                            #[cfg(any(windows, target_os = "macos"))]
                            &mut ingest_ring,
                            &mut gpu_warned,
                            &mut last_error,
                            source_id,
                            depth,
                            bgra,
                            frame.width().max(2),
                            frame.height().max(2),
                            width_bytes(frame.width().max(2)),
                            pts_100ns(frame.pts()),
                            frame.format(),
                            frame.data().len(),
                        );
                    }
                }
            }
            Some(Event::Audio(frame)) => {
                ingest_audio_live(&uploads, source_id, to_audio(&frame));
            }
            Some(Event::Metadata(metadata)) => {
                if !metadata_logged {
                    metadata_logged = true;
                    crate::diag::info(&format!(
                        "eiviz ndi {source_id}: metadata {}",
                        metadata.text
                    ));
                }
            }
            Some(Event::State(state)) => {
                crate::diag::info(&format!("eiviz ndi {source_id}: state {state:?}"));
            }
            Some(_) => {}
            None => {}
        }
        // Drain audio that arrived beside the picture. The typed helper keeps
        // any video it sees for the next `recv`, so nothing is dropped.
        while let Some(frame) = receiver.recv_audio_timeout(Duration::ZERO) {
            ingest_audio_live(&uploads, source_id, to_audio(&frame));
        }
        if !peer_reported
            && let Some(peer) = receiver.peer_info()
            && peer.name.is_some()
        {
            peer_reported = true;
            crate::diag::info(&format!(
                "eiviz ndi {source_id}: peer {:?} program={} preview={}",
                peer.name.as_deref().unwrap_or(""),
                peer.on_program,
                peer.on_preview,
            ));
        }
    }
}

/// The frame's tightly packed BGRA copy, or `None` when the transport did not
/// deliver RGBA8.
fn rgba_to_bgra<'a>(frame: &VideoFrame, staging: &'a mut Vec<u8>) -> Option<&'a [u8]> {
    if frame.format() != PixelFormat::Rgba8 {
        return None;
    }
    let width = frame.width().max(2);
    let height = frame.height().max(2);
    let stride = width as usize * 4;
    staging.resize(stride.saturating_mul(height as usize), 0);
    crate::simd::rgba_to_bgra_rows(frame.data(), frame.stride(), staging, stride, width, height);
    Some(staging.as_slice())
}

fn width_bytes(width: u32) -> usize {
    width.max(1) as usize * 4
}

#[allow(clippy::too_many_arguments)]
fn ingest_video(
    uploads: &Mutex<UploadStore>,
    gpu: Option<&GpuIngest>,
    gpu_ring: &mut GpuUploadRing,
    #[cfg(any(windows, target_os = "macos"))] ingest_ring: &mut Option<
        crate::rebar::FrameIngestRing,
    >,
    gpu_warned: &mut bool,
    last_error: &mut String,
    source_id: u64,
    depth: u32,
    bgra: &[u8],
    width: u32,
    height: u32,
    stride: usize,
    pts: i64,
    source_format: PixelFormat,
    source_bytes: usize,
) {
    if let Some(gpu) = gpu.filter(|gpu| gpu.ndi_gpu.load(Ordering::Relaxed)) {
        // With GPU ingest enabled a failed upload drops the frame: silently switching to the
        // CPU path would change latency and load behind the operator's back.
        #[cfg(any(windows, target_os = "macos"))]
        if gpu.use_rebar.load(Ordering::Relaxed) && gpu.rebar_available {
            if ingest_ring.is_none() {
                *ingest_ring = crate::rebar::FrameIngestRing::new(&gpu.device, &gpu.queue);
            }
            let Some(ring) = ingest_ring.as_mut().filter(|ring| ring.is_live()) else {
                report_ingest_error(
                    last_error,
                    source_id,
                    "host-visible ingest ring is unavailable".into(),
                );
                return;
            };
            match ring.upload(
                bgra,
                stride,
                width as usize * 4,
                width,
                height,
                false,
                true,
                wgpu::TextureFormat::Bgra8Unorm,
                pts,
            ) {
                Ok(uploaded) => {
                    last_error.clear();
                    finish_gpu_frame(
                        uploads,
                        gpu_warned,
                        source_id,
                        depth,
                        width,
                        height,
                        source_format,
                        stride,
                        source_bytes,
                        uploaded,
                        ring.vram_bytes(),
                        "host",
                    );
                }
                Err(error) => report_ingest_error(last_error, source_id, error),
            }
            return;
        }
        match gpu_ring.upload(gpu, bgra, stride, width, height, CpuFormat::Bgra, pts) {
            Ok(uploaded) => {
                last_error.clear();
                finish_gpu_frame(
                    uploads,
                    gpu_warned,
                    source_id,
                    depth,
                    width,
                    height,
                    source_format,
                    stride,
                    source_bytes,
                    uploaded,
                    gpu_ring.vram_bytes(),
                    "queue",
                );
            }
            Err(error) => report_ingest_error(last_error, source_id, error),
        }
        return;
    }
    let (mut pixels, _, width, height) = {
        let mut store = uploads.lock_or_recover();
        match store.take_playout_buf(source_id, width, height, CpuFormat::Bgra, depth) {
            Some(ready) => ready,
            None => return,
        }
    };
    write_slot(
        &mut pixels,
        bgra,
        stride,
        width,
        height,
        CpuFormat::Bgra,
        false,
    );
    let mut store = uploads.lock_or_recover();
    store.finish_playout_cpu(source_id, pixels, pts);
}

fn report_ingest_error(last_error: &mut String, source_id: u64, error: String) {
    if crate::staging::is_exhausted(&error) || *last_error == error {
        return;
    }
    eprintln!("eiviz ndi {source_id}: gpu upload failed, frame dropped: {error}");
    *last_error = error;
}

#[allow(clippy::too_many_arguments)]
fn finish_gpu_frame(
    uploads: &Mutex<UploadStore>,
    gpu_warned: &mut bool,
    source_id: u64,
    depth: u32,
    width: u32,
    height: u32,
    source_format: PixelFormat,
    stride: usize,
    source_bytes: usize,
    uploaded: GpuVideoFrame,
    ring_vram: u64,
    path: &str,
) {
    if !*gpu_warned {
        eprintln!(
            "ndi gpu {source_id} {width}x{height} {source_format:?}->BGRA stride={stride} bytes={source_bytes} path={path}"
        );
        *gpu_warned = true;
    }
    let mut store = uploads.lock_or_recover();
    store.ensure_playout(source_id, width, height, CpuFormat::GpuRgba, depth);
    store.set_ring_vram(source_id, ring_vram);
    let _ = store.push_playout_gpu(source_id, uploaded);
}

fn to_audio(frame: &AudioFrame) -> AudioPacket {
    let channels = usize::from(frame.channels()).max(1);
    let samples = frame.samples();
    let data = frame.data();
    let mut planar = vec![0.0f32; channels.saturating_mul(samples)];
    match frame.sample_format() {
        SampleFormat::F32 => {
            for (index, bytes) in data
                .as_chunks::<4>()
                .0
                .iter()
                .take(planar.len())
                .enumerate()
            {
                planar[index] = f32::from_le_bytes(*bytes);
            }
        }
        SampleFormat::I16 => {
            for (index, bytes) in data
                .as_chunks::<2>()
                .0
                .iter()
                .take(planar.len())
                .enumerate()
            {
                planar[index] = f32::from(i16::from_le_bytes(*bytes)) / 32_768.0;
            }
        }
    }
    // `avconduit::AudioFrame` is interleaved; the mixer's audio store is planar.
    if channels > 1 {
        let mut deinterleaved = vec![0.0f32; planar.len()];
        for sample in 0..samples {
            for channel in 0..channels {
                deinterleaved[channel * samples + sample] = planar[sample * channels + channel];
            }
        }
        planar = deinterleaved;
    }
    AudioPacket {
        timestamp: pts_100ns(frame.pts()),
        sample_rate: frame.rate().max(1) as i32,
        channels: channels as i32,
        samples_per_channel: samples as i32,
        pcm_planar_f32: planar,
    }
}

pub struct NdiSender {
    sender: Sender,
    pub(crate) connections: Arc<AtomicU32>,
    pack_ms: f32,
    sdk_ms: f32,
}

impl NdiSender {
    pub fn start(name: &str) -> Result<Self, String> {
        // The default group is `public`, the same group the reference sender
        // advertises when the caller names none.
        let sender = Sender::create(name, Kinds::VIDEO | Kinds::AUDIO, SenderConfig::default())
            .map_err(|error| error.to_string())?;
        if let Err(error) = sender.set_metadata(&Metadata::new(name)) {
            crate::diag::warn(&format!("eiviz ndi send {name:?}: metadata: {error}"));
        }
        Ok(Self {
            sender,
            connections: Arc::new(AtomicU32::new(0)),
            pack_ms: 0.0,
            sdk_ms: 0.0,
        })
    }

    pub fn pump(&mut self) -> Result<bool, String> {
        // The facade reports no session count, and gating on one used to hide
        // the sender on macOS. Keep the output worker running; a send that
        // returns `Backpressure` flips the liveness counter to zero.
        Ok(true)
    }

    #[allow(clippy::too_many_arguments)]
    pub fn send_video_uyvy(
        &mut self,
        width: u32,
        height: u32,
        stride: u32,
        pts: i64,
        pixels: Arc<Vec<u8>>,
        fps_num: u32,
        fps_den: u32,
    ) -> Result<(), String> {
        if width == 0 || height == 0 || !width.is_multiple_of(2) {
            return Err(format!("NDI/avconduit needs an even width, got {width}"));
        }
        let _ = (fps_num, fps_den);
        let timed = crate::diag::profile_send();
        let t0 = timed.then(std::time::Instant::now);
        let packed = packed_uyvy(width, height, stride, pixels);
        if let Some(t0) = t0 {
            self.pack_ms = t0.elapsed().as_secs_f32() * 1000.0;
        }
        let data = into_frame_data(packed);
        let mut frame = VideoFrame::new(PixelFormat::Uyvy8, width, height, data)
            .map_err(|error| error.to_string())?;
        if pts > 0 {
            frame = frame.with_pts(Duration::from_nanos(pts as u64 * 100));
        }
        let t1 = timed.then(std::time::Instant::now);
        match self.sender.send_video(frame) {
            Ok(()) => self.connections.store(1, Ordering::Relaxed),
            Err(ConduitError::Backpressure) => self.connections.store(0, Ordering::Relaxed),
            Err(error) => return Err(error.to_string()),
        }
        if let Some(t1) = t1 {
            self.sdk_ms = t1.elapsed().as_secs_f32() * 1000.0;
        }
        Ok(())
    }

    pub fn last_send_ms(&self) -> (f32, f32) {
        (self.pack_ms, self.sdk_ms)
    }

    pub fn send_audio(&mut self, audio: &AudioPacket) -> Result<(), String> {
        if audio.samples_per_channel <= 0 || audio.pcm_planar_f32.is_empty() {
            return Ok(());
        }
        let channels = audio.channels.max(1) as usize;
        let samples = audio.samples_per_channel.max(1) as usize;
        let mut data = Vec::with_capacity(channels.saturating_mul(samples).saturating_mul(4));
        for sample in 0..samples {
            for channel in 0..channels {
                let value = audio
                    .pcm_planar_f32
                    .get(channel * samples + sample)
                    .copied()
                    .unwrap_or(0.0);
                data.extend_from_slice(&value.to_le_bytes());
            }
        }
        let mut frame = AudioFrame::new(
            audio.sample_rate.max(1) as u32,
            channels as u16,
            SampleFormat::F32,
            data.into(),
        )
        .map_err(|error| error.to_string())?;
        if audio.timestamp > 0 {
            frame = frame.with_pts(Duration::from_nanos(audio.timestamp as u64 * 100));
        }
        // The source used to send FLTP floats; the lossless payload keeps that
        // contract instead of quantising to the block-scaled 16-bit one.
        match self.sender.send_lossless_audio(frame) {
            Ok(()) | Err(ConduitError::Backpressure) => Ok(()),
            Err(error) => Err(error.to_string()),
        }
    }
}

/// avconduit frames own an `Arc<[u8]>`. Borrowing the output buffer would need
/// a copy anyway unless this frame holds the only reference, so take it when
/// possible and copy once when the output hub still shares it.
fn into_frame_data(packed: Arc<Vec<u8>>) -> Arc<[u8]> {
    match Arc::try_unwrap(packed) {
        Ok(vec) => vec.into(),
        Err(shared) => Arc::from(shared.as_slice()),
    }
}

fn packed_stride_bytes(width: u32) -> usize {
    width.max(1) as usize * 2
}

fn uyvy_is_packed(width: u32, height: u32, stride: u32, pixels: &[u8]) -> bool {
    let packed_stride = packed_stride_bytes(width);
    let src_stride = stride.max(packed_stride as u32) as usize;
    src_stride == packed_stride && pixels.len() >= packed_stride * height.max(1) as usize
}

/// Packed UYVY (stride = width*2) is sent as-is. Padded rows are copied once.
fn packed_uyvy(width: u32, height: u32, stride: u32, pixels: Arc<Vec<u8>>) -> Arc<Vec<u8>> {
    if uyvy_is_packed(width, height, stride, &pixels) {
        pixels
    } else {
        Arc::new(pack_uyvy(width, height, stride, &pixels))
    }
}

fn pack_uyvy(width: u32, height: u32, stride: u32, pixels: &[u8]) -> Vec<u8> {
    let width = width.max(1);
    let height = height.max(1);
    let packed_stride = packed_stride_bytes(width);
    let src_stride = stride.max(packed_stride as u32) as usize;
    let mut packed = vec![0u8; packed_stride * height as usize];
    crate::simd::copy_rows(
        pixels,
        src_stride,
        &mut packed,
        packed_stride,
        packed_stride,
        height as usize,
    );
    packed
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::Arc;

    #[test]
    fn packed_uyvy_reuses_arc_when_already_packed() {
        let width = 4u32;
        let height = 2u32;
        let stride = 8u32;
        let src: Arc<Vec<u8>> = Arc::new(vec![1u8; (stride * height) as usize]);
        let packed = packed_uyvy(width, height, stride, Arc::clone(&src));
        assert!(Arc::ptr_eq(&src, &packed));
    }

    #[test]
    fn packed_uyvy_copies_padded_stride() {
        let width = 4u32;
        let height = 2u32;
        let stride = 16u32;
        let mut src = vec![0u8; (stride * height) as usize];
        src[0..8].copy_from_slice(&[1, 2, 3, 4, 5, 6, 7, 8]);
        src[16..24].copy_from_slice(&[9, 10, 11, 12, 13, 14, 15, 16]);
        let src: Arc<Vec<u8>> = Arc::new(src);
        let packed = packed_uyvy(width, height, stride, Arc::clone(&src));
        assert!(!Arc::ptr_eq(&src, &packed));
        assert_eq!(
            packed.as_ref(),
            &[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]
        );
    }

    #[test]
    fn pack_uyvy_strips_padded_stride() {
        let width = 4u32;
        let height = 2u32;
        let stride = 16u32;
        let mut src = vec![0u8; (stride * height) as usize];
        src[0..8].copy_from_slice(&[1, 2, 3, 4, 5, 6, 7, 8]);
        src[16..24].copy_from_slice(&[9, 10, 11, 12, 13, 14, 15, 16]);
        let packed = pack_uyvy(width, height, stride, &src);
        assert_eq!(
            packed,
            vec![1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]
        );
    }

    #[test]
    fn rgba_frames_are_staged_as_tight_bgra() {
        let frame = VideoFrame::new(
            PixelFormat::Rgba8,
            2,
            2,
            Arc::from([
                10u8, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160,
            ]),
        )
        .expect("frame");
        let mut staging = Vec::new();
        let bgra = super::rgba_to_bgra(&frame, &mut staging).expect("RGBA8");
        assert_eq!(
            bgra,
            &[
                30, 20, 10, 40, 70, 60, 50, 80, 110, 100, 90, 120, 150, 140, 130, 160
            ]
        );
    }

    #[test]
    fn quality_policy_follows_the_tally_roles() {
        assert!(!QualityPolicy::Program.want_full(false, true));
        assert!(QualityPolicy::Program.want_full(true, false));
        assert!(QualityPolicy::ProgramPreview.want_full(false, true));
        assert!(QualityPolicy::ProgramPreview.want_full(true, false));
        assert!(!QualityPolicy::ProgramPreview.want_full(false, false));
        assert!(QualityPolicy::AlwaysFull.want_full(false, false));
        assert!(!QualityPolicy::AlwaysReduced.want_full(true, true));
    }

    #[test]
    fn audio_arrives_as_planar_f32() {
        let mut interleaved = Vec::new();
        for (left, right) in [(0.25f32, -0.25f32), (0.5, -0.5)] {
            interleaved.extend_from_slice(&left.to_le_bytes());
            interleaved.extend_from_slice(&right.to_le_bytes());
        }
        let frame = AudioFrame::new(
            48_000,
            2,
            SampleFormat::F32,
            Arc::from(interleaved.as_slice()),
        )
        .expect("audio");
        let packet = super::to_audio(&frame);
        assert_eq!(packet.channels, 2);
        assert_eq!(packet.samples_per_channel, 2);
        assert_eq!(packet.pcm_planar_f32, vec![0.25, 0.5, -0.25, -0.5]);
    }

    #[test]
    fn a_sent_uyvy_picture_and_audio_reach_a_local_receiver() {
        let name = format!("eiviz-ndi-send-{}", std::process::id());
        let mut sender = super::NdiSender::start(&name).expect("sender");
        let port = sender.sender.port().expect("relay listens on a port");
        let receiver = Receiver::open_at(
            &format!("127.0.0.1:{port}"),
            ReceiverConfig {
                preferred_format: Some(PixelFormat::Rgba8),
                ..ReceiverConfig::default()
            },
        )
        .expect("local receiver");

        let width = 4u32;
        let height = 2u32;
        let stride = width * 2;
        let pixels: Arc<Vec<u8>> = Arc::new(vec![
            128, 16, 128, 235, 128, 81, 128, 145, 128, 16, 128, 235, 128, 81, 128, 145,
        ]);
        let audio = AudioPacket {
            timestamp: 0,
            sample_rate: 48_000,
            channels: 2,
            samples_per_channel: 4,
            pcm_planar_f32: vec![0.0, 0.1, 0.2, 0.3, 0.0, -0.1, -0.2, -0.3],
        };

        let deadline = Instant::now() + Duration::from_secs(5);
        let mut picture = None;
        let mut heard_audio = false;
        while Instant::now() < deadline && (picture.is_none() || !heard_audio) {
            let _ = sender.send_video_uyvy(
                width,
                height,
                stride,
                0,
                Arc::clone(&pixels),
                60_000,
                1_001,
            );
            let _ = sender.send_audio(&audio);
            if let Some(frame) = receiver.recv_video(Duration::from_millis(20)) {
                assert_eq!(frame.format(), PixelFormat::Rgba8);
                assert_eq!((frame.width(), frame.height()), (width, height));
                picture = Some(frame);
            }
            if receiver
                .recv_audio_timeout(Duration::from_millis(1))
                .is_some()
            {
                heard_audio = true;
            }
            thread::sleep(Duration::from_millis(10));
        }
        assert!(picture.is_some(), "the sender produced no picture");
        assert!(heard_audio, "the sender produced no audio");
    }
}
