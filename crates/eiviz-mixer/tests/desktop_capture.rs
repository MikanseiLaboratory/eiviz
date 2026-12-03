//! Real desktop capture through the public ABI.
//!
//! These tests need an interactive Windows desktop with a DX12 adapter and are
//! `#[ignore]`d so CI runners (which have no capturable display) skip them. Run
//! them on a development machine with:
//!
//! `cargo test -p eiviz_mixer --test desktop_capture -- --ignored --test-threads=1`
#![cfg(windows)]

use std::ffi::CString;
use std::thread;
use std::time::{Duration, Instant};

use eiviz_mixer::{
    BACKEND_DX12, BACKEND_VULKAN, MixerSourceStatus, OK, mixer_api_configure,
    mixer_create_with_backend, mixer_desktop_enum_targets, mixer_desktop_start, mixer_destroy,
    mixer_destroy_source, mixer_last_error, mixer_source_status, mixer_tcp_configure,
    mixer_ws_configure,
};

fn last_error() -> String {
    let mut buffer = vec![0u8; 1024];
    let n = unsafe { mixer_last_error(buffer.as_mut_ptr(), buffer.len()) };
    if n <= 0 {
        return String::new();
    }
    String::from_utf8_lossy(&buffer[..n as usize]).into_owned()
}

fn create_mixer() {
    assert_eq!(
        mixer_create_with_backend(BACKEND_DX12, 0, 60_000, 1_001),
        OK,
        "create mixer: {}",
        last_error()
    );
    // These tests only need the GPU and the capture. Leaving the HTTP/TCP/WS
    // listeners on makes an interactive Windows Firewall prompt appear for the
    // test binary, which then waits behind a modal dialog.
    assert_eq!(
        unsafe { mixer_api_configure(0, 0, std::ptr::null(), std::ptr::null()) },
        OK
    );
    assert_eq!(mixer_tcp_configure(0), OK);
    assert_eq!(mixer_ws_configure(0, 0), OK);
}

fn targets() -> serde_json::Value {
    let mut buffer = vec![0u8; 1 << 18];
    let n = unsafe { mixer_desktop_enum_targets(buffer.as_mut_ptr(), buffer.len()) };
    assert!(n > 0, "enumerate desktop targets: {}", last_error());
    serde_json::from_slice(&buffer[..n as usize]).expect("desktop target JSON")
}

fn first_display() -> String {
    let targets = targets();
    targets
        .as_array()
        .and_then(|items| items.iter().find(|item| item["kind"] == "display"))
        .and_then(|item| item["id"].as_str())
        .expect("at least one display")
        .to_string()
}

#[test]
#[ignore = "requires an interactive Windows desktop with a DX12 adapter"]
fn enumerates_desktop_targets() {
    create_mixer();
    let targets = targets();
    let displays = targets
        .as_array()
        .map(|items| {
            items
                .iter()
                .filter(|item| item["kind"] == "display")
                .count()
        })
        .unwrap_or(0);
    assert!(displays >= 1, "no display in {targets}");
    for item in targets.as_array().expect("array") {
        assert!(item["id"].as_str().is_some_and(|id| !id.is_empty()));
        assert!(item["width"].as_u64().is_some());
        assert!(item["height"].as_u64().is_some());
    }
    mixer_destroy();
}

#[test]
#[ignore = "requires an interactive Windows desktop with a DX12 adapter"]
fn desktop_input_receives_gpu_frames() {
    create_mixer();
    let id = 4242;
    let target = first_display();
    let target = CString::new(target).expect("target");
    assert_eq!(
        unsafe { mixer_desktop_start(id, target.as_ptr(), 1, 60, 1, 1) },
        OK,
        "start desktop capture: {}",
        last_error()
    );

    let deadline = Instant::now() + Duration::from_secs(10);
    let mut status = MixerSourceStatus::default();
    let mut received = false;
    while Instant::now() < deadline {
        assert_eq!(unsafe { mixer_source_status(id, &mut status) }, OK);
        if status.has_video != 0 {
            received = true;
            break;
        }
        thread::sleep(Duration::from_millis(50));
    }
    assert!(received, "no desktop frame: {}", last_error());
    assert_eq!(mixer_destroy_source(id), OK);
    mixer_destroy();
}

#[test]
#[ignore = "requires an interactive Windows desktop with a DX12 adapter"]
fn window_input_receives_gpu_frames() {
    create_mixer();
    let targets = targets();
    let window = targets
        .as_array()
        .and_then(|items| {
            items
                .iter()
                .find(|item| item["kind"] == "window" && item["protected"] == false)
        })
        .map(|item| item["id"].as_str().expect("window id").to_string());
    let Some(target) = window else {
        // No ordinary top-level window is open; a display capture is covered by
        // the other test and this one has nothing to point at.
        mixer_destroy();
        return;
    };
    let id = 4343;
    let target = CString::new(target).expect("target");
    assert_eq!(
        unsafe { mixer_desktop_start(id, target.as_ptr(), 1, 60, 1, 1) },
        OK,
        "start window capture: {}",
        last_error()
    );
    let deadline = Instant::now() + Duration::from_secs(10);
    let mut status = MixerSourceStatus::default();
    let mut received = false;
    while Instant::now() < deadline {
        assert_eq!(unsafe { mixer_source_status(id, &mut status) }, OK);
        if status.has_video != 0 {
            received = true;
            break;
        }
        thread::sleep(Duration::from_millis(50));
    }
    let error = last_error();
    assert_eq!(mixer_destroy_source(id), OK);
    mixer_destroy();
    assert!(received, "no window frame: {error}");
}

#[test]
#[ignore = "requires an interactive Windows desktop with a DX12 adapter"]
fn desktop_capture_is_refused_on_the_vulkan_renderer() {
    if mixer_create_with_backend(BACKEND_VULKAN, 0, 60_000, 1_001) != OK {
        // No Vulkan adapter here. The explicit refusal is still covered by the
        // `gpu_video.is_none()` branch and by review.
        mixer_destroy();
        return;
    }
    assert_eq!(
        unsafe { mixer_api_configure(0, 0, std::ptr::null(), std::ptr::null()) },
        OK
    );
    assert_eq!(mixer_tcp_configure(0), OK);
    assert_eq!(mixer_ws_configure(0, 0), OK);
    let target = CString::new("display:0").expect("target");
    let code = unsafe { mixer_desktop_start(1, target.as_ptr(), 1, 60, 1, 1) };
    assert_ne!(code, OK, "Vulkan must not start a desktop capture");
    let error = last_error();
    assert!(
        error.contains("DX12"),
        "the refusal should name the renderer: {error}"
    );
    mixer_destroy();
}
