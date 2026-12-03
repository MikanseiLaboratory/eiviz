use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc;
use std::sync::{Arc, Mutex};
use std::thread::{self, JoinHandle};
use std::time::Duration;

use crate::upload::AudioInputStore;

use super::graph::{DEVICE_ASIO, DEVICE_COREAUDIO, DEVICE_WASAPI};
#[cfg(target_os = "macos")]
use super::info::CAPTURE_MODE_ENDPOINT_LOOPBACK;
use super::info::CAPTURE_MODE_PROCESS_LOOPBACK;

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct AudioCaptureSpec {
    pub id: u64,
    pub kind: u32,
    pub device_id: String,
    pub mode: u32,
    pub map_left: i32,
    pub map_right: i32,
    pub process_exe: String,
    pub process_aumid: String,
}

struct CaptureHandle {
    /// What the running thread was asked to capture. A second start with the same
    /// spec is the host telling the same truth twice (a session applied again, an
    /// Audio input adopted from the control API), not a request to restart it.
    spec: AudioCaptureSpec,
    stop: Arc<AtomicBool>,
    join: Option<JoinHandle<()>>,
}

impl Drop for CaptureHandle {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Relaxed);
        if let Some(join) = self.join.take() {
            crate::diag::join_timeout(join, Duration::from_secs(2), "audio-cap");
        }
    }
}

#[derive(Default)]
pub struct AudioCaptureStore {
    captures: HashMap<u64, CaptureHandle>,
}

impl AudioCaptureStore {
    pub fn start(
        &mut self,
        spec: AudioCaptureSpec,
        uploads: Arc<Mutex<AudioInputStore>>,
    ) -> Result<(), String> {
        // The host attaches every Audio input after a session replace, and the control
        // API may add one that the host then attaches on its next sync. Starting the
        // capture that is already running used to stop and reopen the device, which
        // dropped a few hundred milliseconds of sound and could fail a second time on
        // a device that only allows one opener.
        if let Some(existing) = self.captures.get(&spec.id)
            && existing.spec == spec
            && existing
                .join
                .as_ref()
                .is_none_or(|join| !join.is_finished())
        {
            return Ok(());
        }
        self.stop(spec.id);
        #[cfg(windows)]
        if spec.kind == DEVICE_ASIO {
            super::asio::start_capture(&spec, uploads)?;
            self.captures.insert(
                spec.id,
                CaptureHandle {
                    spec,
                    stop: Arc::new(AtomicBool::new(false)),
                    join: None,
                },
            );
            return Ok(());
        }
        let stop = Arc::new(AtomicBool::new(false));
        let stop_t = Arc::clone(&stop);
        let id = spec.id;
        let spec_for_handle = spec.clone();
        let (ready_tx, ready_rx) = mpsc::channel();
        // Core Audio asks for Audio Recording permission while creating a process tap.
        // The first prompt can stay up longer than the device-open timeout.
        #[cfg(target_os = "macos")]
        let ready_timeout = if spec.mode == CAPTURE_MODE_ENDPOINT_LOOPBACK
            || spec.mode == CAPTURE_MODE_PROCESS_LOOPBACK
        {
            Duration::from_secs(60)
        } else {
            Duration::from_secs(8)
        };
        #[cfg(not(target_os = "macos"))]
        let ready_timeout = Duration::from_secs(8);
        let join = thread::Builder::new()
            .name(format!("eiviz-acap-{id}"))
            .spawn(move || run_capture(spec, uploads, stop_t, Some(ready_tx)))
            .map_err(|error| error.to_string())?;
        match ready_rx.recv_timeout(ready_timeout) {
            Ok(Ok(())) => {
                self.captures.insert(
                    id,
                    CaptureHandle {
                        spec: spec_for_handle,
                        stop,
                        join: Some(join),
                    },
                );
                Ok(())
            }
            Ok(Err(error)) => {
                stop.store(true, Ordering::Relaxed);
                crate::diag::join_timeout(join, Duration::from_secs(2), "audio-cap");
                Err(error)
            }
            Err(_) => {
                stop.store(true, Ordering::Relaxed);
                crate::diag::join_timeout(join, Duration::from_secs(2), "audio-cap");
                Err("audio capture start timed out".into())
            }
        }
    }

    pub fn stop(&mut self, id: u64) {
        #[cfg(windows)]
        super::asio::stop_capture(id);
        self.captures.remove(&id);
    }

    pub fn stop_all(&mut self) {
        let ids: Vec<u64> = self.captures.keys().copied().collect();
        for id in ids {
            self.stop(id);
        }
        self.captures.clear();
    }
}

fn run_capture(
    spec: AudioCaptureSpec,
    uploads: Arc<Mutex<AudioInputStore>>,
    stop: Arc<AtomicBool>,
    ready: Option<mpsc::Sender<Result<(), String>>>,
) {
    let signaled = AtomicBool::new(false);
    let result = run_capture_inner(&spec, &uploads, &stop, ready.as_ref(), &signaled);
    if !signaled.swap(true, Ordering::Relaxed) {
        if let Some(tx) = ready {
            let _ = tx.send(result.clone());
        }
    }
    if let Err(error) = result {
        crate::diag::error(&format!("audio capture {}: {error}", spec.id));
    }
}

pub(super) fn send_ready(
    ready: Option<&mpsc::Sender<Result<(), String>>>,
    signaled: &AtomicBool,
    result: Result<(), String>,
) -> Result<(), String> {
    if !signaled.swap(true, Ordering::Relaxed) {
        if let Some(tx) = ready {
            let _ = tx.send(result.clone());
        }
    }
    result
}

fn run_capture_inner(
    spec: &AudioCaptureSpec,
    uploads: &Arc<Mutex<AudioInputStore>>,
    stop: &AtomicBool,
    ready: Option<&mpsc::Sender<Result<(), String>>>,
    signaled: &AtomicBool,
) -> Result<(), String> {
    match spec.kind {
        0 | DEVICE_WASAPI => {
            #[cfg(windows)]
            {
                return wasapi_capture(spec, uploads, stop, ready, signaled);
            }
            #[cfg(not(windows))]
            {
                return Err("WASAPI capture is only available on Windows".into());
            }
        }
        DEVICE_ASIO => Err("ASIO capture is not implemented".into()),
        DEVICE_COREAUDIO => {
            #[cfg(target_os = "macos")]
            {
                return coreaudio_capture(spec, uploads, stop, ready, signaled);
            }
            #[cfg(not(target_os = "macos"))]
            {
                Err("Core Audio capture is only available on macOS".into())
            }
        }
        other => Err(format!("unknown audio capture backend {other}")),
    }
}

#[cfg(windows)]
fn wasapi_capture(
    spec: &AudioCaptureSpec,
    uploads: &Arc<Mutex<AudioInputStore>>,
    stop: &AtomicBool,
    ready: Option<&mpsc::Sender<Result<(), String>>>,
    signaled: &AtomicBool,
) -> Result<(), String> {
    if spec.mode == CAPTURE_MODE_PROCESS_LOOPBACK {
        return super::rsac_process::run(spec, uploads, stop, ready, signaled);
    }
    // WASAPI has no Core Audio permission prompt and no macOS System Settings page:
    // a Windows capture failure must not be explained with the macOS advice.
    super::cpal_io::run_capture(spec, uploads, stop, ready, signaled)
}

#[cfg(target_os = "macos")]
fn coreaudio_capture(
    spec: &AudioCaptureSpec,
    uploads: &Arc<Mutex<AudioInputStore>>,
    stop: &AtomicBool,
    ready: Option<&mpsc::Sender<Result<(), String>>>,
    signaled: &AtomicBool,
) -> Result<(), String> {
    if spec.mode == CAPTURE_MODE_ENDPOINT_LOOPBACK || spec.mode == CAPTURE_MODE_PROCESS_LOOPBACK {
        return super::coreaudio_tap::run(spec, uploads, stop, ready, signaled);
    }
    super::cpal_io::run_capture(spec, uploads, stop, ready, signaled).map_err(|error| {
        // Only a message that actually names permissions gets the settings advice.
        // Matching every "I/O" error told operators to fix the microphone when a
        // disconnected interface or a busy device was the real cause; the Add Input
        // sheet already asks for microphone access before capture starts.
        let permission = error.contains("permission") || error.contains("not permitted");
        if permission {
            format!(
                "Core Audio input failed: {error}. Allow eiviz in System Settings > Privacy & Security > Microphone, then try again."
            )
        } else {
            error
        }
    })
}
