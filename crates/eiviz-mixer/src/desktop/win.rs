//! Windows desktop capture through Windows.Graphics.Capture (WGC).
//!
//! Frames stay on the GPU: WGC hands us a D3D11 texture, the capture thread
//! copies it into a shared NT-handle texture, and the wgpu DX12 device reads
//! that allocation through its keyed mutex. Nothing is read back to the CPU.
//!
//! The capture only uses documented OS APIs. It never opens the captured
//! process, injects code, or hooks the game; a window that opts out of capture
//! (`WDA_EXCLUDEFROMCAPTURE` / `WDA_MONITOR`) is reported and refused instead of
//! being bypassed.

use std::ffi::c_void;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{self, RecvTimeoutError, SyncSender};
use std::sync::{Arc, Condvar, Mutex};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

use windows::Foundation::TypedEventHandler;
use windows::Graphics::Capture::{
    Direct3D11CaptureFrame, Direct3D11CaptureFramePool, GraphicsCaptureItem, GraphicsCaptureSession,
};
use windows::Graphics::DirectX::Direct3D11::IDirect3DDevice;
use windows::Graphics::DirectX::DirectXPixelFormat;
use windows::Graphics::SizeInt32;
use windows::Win32::Foundation::{HMODULE, HWND, LPARAM, RECT};
use windows::Win32::Graphics::Direct3D::{
    D3D_DRIVER_TYPE_UNKNOWN, D3D_FEATURE_LEVEL_11_0, D3D_FEATURE_LEVEL_11_1,
};
use windows::Win32::Graphics::Direct3D11::{
    D3D11_CREATE_DEVICE_BGRA_SUPPORT, D3D11_QUERY_DESC, D3D11_QUERY_EVENT, D3D11_SDK_VERSION,
    D3D11CreateDevice, ID3D11Device, ID3D11DeviceContext, ID3D11Query, ID3D11Resource,
    ID3D11Texture2D,
};
use windows::Win32::Graphics::Dwm::{
    DWMWA_CLOAKED, DWMWA_EXTENDED_FRAME_BOUNDS, DwmGetWindowAttribute,
};
use windows::Win32::Graphics::Dxgi::{
    CreateDXGIFactory1, IDXGIAdapter, IDXGIAdapter1, IDXGIDevice, IDXGIFactory1,
};
use windows::Win32::Graphics::Gdi::{
    EnumDisplayMonitors, GetMonitorInfoW, HDC, HMONITOR, MONITORINFOEXW,
};
use windows::Win32::System::Threading::GetCurrentProcessId;
use windows::Win32::System::WinRT::Direct3D11::{
    CreateDirect3D11DeviceFromDXGIDevice, IDirect3DDxgiInterfaceAccess,
};
use windows::Win32::System::WinRT::Graphics::Capture::IGraphicsCaptureItemInterop;
use windows::Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize, RoUninitialize};
use windows::Win32::UI::HiDpi::{
    DPI_AWARENESS_CONTEXT, DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2, SetThreadDpiAwarenessContext,
};
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GetWindowDisplayAffinity, GetWindowTextLengthW, GetWindowTextW,
    GetWindowThreadProcessId, IsIconic, IsWindowVisible, MONITORINFOF_PRIMARY,
    WDA_EXCLUDEFROMCAPTURE, WDA_MONITOR,
};
use windows::core::{BOOL, IInspectable, Interface, factory};

use crate::convert::VideoGpuRing;
use crate::dxgi::GpuVideoContext;
use crate::guard::LockExt;
use crate::upload::{CpuFormat, GpuVideoFrame, UploadStore};

use super::{DesktopTarget, Selector};

const BUFFERS: i32 = 2;
/// Poll interval for a minimized window, which WGC reports with no event.
const MINIMIZE_POLL: Duration = Duration::from_millis(250);
const START_TIMEOUT: Duration = Duration::from_secs(8);

/// A display or window the picker can offer.
pub fn enumerate_targets() -> Vec<DesktopTarget> {
    let _dpi = DpiContext::enter();
    let mut targets = displays();
    targets.extend(windows());
    targets
}

struct DpiContext(DPI_AWARENESS_CONTEXT);

impl DpiContext {
    fn enter() -> Self {
        let previous =
            unsafe { SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2) };
        Self(previous)
    }
}

impl Drop for DpiContext {
    fn drop(&mut self) {
        unsafe {
            SetThreadDpiAwarenessContext(self.0);
        }
    }
}

struct Monitor {
    handle: HMONITOR,
    name: String,
    rect: RECT,
    primary: bool,
}

/// Monitors with the primary display first, then left to right. The order is
/// the `display:<index>` a session stores, so it must stay stable between the
/// picker and the capture.
fn monitors() -> Vec<Monitor> {
    let mut handles = Vec::new();
    unsafe {
        let _ = EnumDisplayMonitors(
            None,
            None,
            Some(collect_monitor),
            LPARAM((&mut handles as *mut Vec<HMONITOR>) as isize),
        );
    }
    let mut monitors: Vec<Monitor> = handles
        .into_iter()
        .filter_map(|handle| {
            let mut info = MONITORINFOEXW::default();
            info.monitorInfo.cbSize = std::mem::size_of::<MONITORINFOEXW>() as u32;
            unsafe { GetMonitorInfoW(handle, &mut info.monitorInfo) }
                .ok()
                .ok()?;
            let length = info
                .szDevice
                .iter()
                .position(|&c| c == 0)
                .unwrap_or(info.szDevice.len());
            Some(Monitor {
                handle,
                name: String::from_utf16_lossy(&info.szDevice[..length]),
                rect: info.monitorInfo.rcMonitor,
                primary: info.monitorInfo.dwFlags & MONITORINFOF_PRIMARY != 0,
            })
        })
        .collect();
    monitors.sort_by_key(|monitor| (!monitor.primary, monitor.rect.left, monitor.rect.top));
    monitors
}

unsafe extern "system" fn collect_monitor(
    monitor: HMONITOR,
    _: HDC,
    _: *mut RECT,
    data: LPARAM,
) -> BOOL {
    unsafe { &mut *(data.0 as *mut Vec<HMONITOR>) }.push(monitor);
    true.into()
}

fn displays() -> Vec<DesktopTarget> {
    monitors()
        .into_iter()
        .enumerate()
        .map(|(index, monitor)| DesktopTarget {
            kind: "display",
            id: format!("display:{index}"),
            name: monitor.name,
            width: (monitor.rect.right - monitor.rect.left).max(0) as u32,
            height: (monitor.rect.bottom - monitor.rect.top).max(0) as u32,
            primary: monitor.primary,
            index: index as u32,
            protected: false,
        })
        .collect()
}

fn windows() -> Vec<DesktopTarget> {
    let _dpi = DpiContext::enter();
    let mut handles = Vec::new();
    unsafe {
        let _ = EnumWindows(
            Some(collect_window),
            LPARAM((&mut handles as *mut Vec<HWND>) as isize),
        );
    }
    let own_process = unsafe { GetCurrentProcessId() };
    let mut targets = Vec::new();
    for handle in handles {
        if unsafe { IsIconic(handle) }.as_bool() {
            continue;
        }
        let mut process_id = 0u32;
        // The PID is only compared with our own to avoid mirroring the mixer's
        // own windows. We deliberately never open the captured process.
        unsafe { GetWindowThreadProcessId(handle, Some(&mut process_id)) };
        if process_id == own_process {
            continue;
        }
        let mut cloaked = 0u32;
        let mut bounds = RECT::default();
        unsafe {
            if DwmGetWindowAttribute(
                handle,
                DWMWA_CLOAKED,
                (&mut cloaked as *mut u32).cast(),
                std::mem::size_of_val(&cloaked) as u32,
            )
            .is_err()
                || cloaked != 0
                || DwmGetWindowAttribute(
                    handle,
                    DWMWA_EXTENDED_FRAME_BOUNDS,
                    (&mut bounds as *mut RECT).cast(),
                    std::mem::size_of_val(&bounds) as u32,
                )
                .is_err()
            {
                continue;
            }
        }
        let width = (bounds.right - bounds.left).max(0) as u32;
        let height = (bounds.bottom - bounds.top).max(0) as u32;
        if width < 2 || height < 2 {
            continue;
        }
        let length = unsafe { GetWindowTextLengthW(handle) };
        if length <= 0 {
            continue;
        }
        let mut title = vec![0u16; length as usize + 1];
        let copied = unsafe { GetWindowTextW(handle, &mut title) }.max(0) as usize;
        if copied == 0 {
            continue;
        }
        let mut affinity = 0u32;
        let protected = unsafe { GetWindowDisplayAffinity(handle, &mut affinity) }.is_ok()
            && (affinity == WDA_EXCLUDEFROMCAPTURE.0 || affinity == WDA_MONITOR.0);
        targets.push(DesktopTarget {
            kind: "window",
            id: format!("window:{}", handle.0 as usize),
            name: String::from_utf16_lossy(&title[..copied]),
            width,
            height,
            primary: false,
            index: 0,
            protected,
        });
    }
    targets
}

unsafe extern "system" fn collect_window(handle: HWND, data: LPARAM) -> BOOL {
    if unsafe { IsWindowVisible(handle) }.as_bool() {
        unsafe { &mut *(data.0 as *mut Vec<HWND>) }.push(handle);
    }
    true.into()
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Event {
    Stop,
    Closed,
    Frame,
    Deadline,
}

#[derive(Default)]
struct Events {
    stop: bool,
    closed: bool,
    frame: bool,
}

/// Wakes the capture thread for a frame, a closed target, or a stop request.
#[derive(Default)]
struct Signal {
    state: Mutex<Events>,
    wake: Condvar,
}

impl Signal {
    fn notify(&self, event: Event) {
        let mut state = self.state.lock_or_recover();
        match event {
            Event::Stop => state.stop = true,
            Event::Closed => state.closed = true,
            Event::Frame => state.frame = true,
            Event::Deadline => {}
        }
        drop(state);
        self.wake.notify_all();
    }

    fn wait(&self, deadline: Option<Instant>) -> Event {
        let mut state = self.state.lock_or_recover();
        loop {
            if state.stop {
                return Event::Stop;
            }
            if state.closed {
                return Event::Closed;
            }
            if state.frame {
                state.frame = false;
                return Event::Frame;
            }
            state = match deadline {
                Some(deadline) => {
                    let now = Instant::now();
                    if now >= deadline {
                        return Event::Deadline;
                    }
                    self.wake
                        .wait_timeout(state, deadline - now)
                        .unwrap_or_else(|poison| poison.into_inner())
                        .0
                }
                None => self
                    .wake
                    .wait(state)
                    .unwrap_or_else(|poison| poison.into_inner()),
            };
        }
    }
}

/// Caps the rate WGC changes are submitted at. A display that refreshes at
/// 240 Hz still reaches the compose clock at the configured rate.
struct Pace {
    interval: Duration,
    next: Instant,
}

impl Pace {
    fn new(interval: Duration, now: Instant) -> Self {
        Self {
            interval,
            next: now,
        }
    }

    fn deadline(&self) -> Instant {
        self.next
    }

    fn take(&mut self, now: Instant) -> bool {
        if now < self.next {
            return false;
        }
        self.next = now + self.interval;
        true
    }
}

struct Captured(Direct3D11CaptureFrame);

impl Drop for Captured {
    fn drop(&mut self) {
        let _ = self.0.Close();
    }
}

struct Apartment;

impl Apartment {
    fn new() -> Result<Self, String> {
        unsafe { RoInitialize(RO_INIT_MULTITHREADED) }
            .map_err(|error| format!("initialize WinRT: {error}"))?;
        Ok(Self)
    }
}

impl Drop for Apartment {
    fn drop(&mut self) {
        unsafe { RoUninitialize() };
    }
}

struct CaptureDevice {
    device: ID3D11Device,
    context: ID3D11DeviceContext,
}

/// Creates a capture device on the same adapter as the wgpu DX12 device. A
/// shared texture cannot be opened on another adapter, so a mismatch is an
/// error rather than a quiet fallback.
fn create_capture_device(gpu: &GpuVideoContext) -> Result<CaptureDevice, String> {
    let luid = unsafe {
        let hal = gpu
            .device
            .as_hal::<wgpu::hal::api::Dx12>()
            .ok_or("desktop capture requires the DX12 renderer")?;
        hal.raw_device().GetAdapterLuid()
    };
    let factory: IDXGIFactory1 =
        unsafe { CreateDXGIFactory1() }.map_err(|error| format!("create DXGI factory: {error}"))?;
    let mut index = 0u32;
    let mut adapter: Option<IDXGIAdapter1> = None;
    loop {
        match unsafe { factory.EnumAdapters1(index) } {
            Ok(candidate) => {
                let desc = unsafe { candidate.GetDesc1() }.map_err(|error| error.to_string())?;
                if desc.AdapterLuid.LowPart == luid.LowPart
                    && desc.AdapterLuid.HighPart == luid.HighPart
                {
                    adapter = Some(candidate);
                    break;
                }
                index += 1;
            }
            Err(_) => break,
        }
    }
    let adapter = adapter.ok_or("no D3D11 adapter matches the wgpu DX12 device")?;
    let adapter: IDXGIAdapter = adapter
        .cast()
        .map_err(|error| format!("cast capture adapter: {error}"))?;
    let levels = [D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0];
    let mut device = None;
    let mut context = None;
    unsafe {
        D3D11CreateDevice(
            Some(&adapter),
            D3D_DRIVER_TYPE_UNKNOWN,
            HMODULE::default(),
            D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            Some(&levels[..]),
            D3D11_SDK_VERSION,
            Some(&mut device),
            None,
            Some(&mut context),
        )
        .map_err(|error| format!("create capture D3D11 device: {error}"))?;
    }
    Ok(CaptureDevice {
        device: device.ok_or("D3D11CreateDevice returned no device")?,
        context: context.ok_or("D3D11CreateDevice returned no context")?,
    })
}

struct SharedSurface {
    texture: ID3D11Texture2D,
    resource: windows::Win32::Graphics::Direct3D12::ID3D12Resource,
}

struct Capture {
    item: GraphicsCaptureItem,
    pool: Direct3D11CaptureFramePool,
    session: Option<GraphicsCaptureSession>,
    device: ID3D11Device,
    context: ID3D11DeviceContext,
    winrt: IDirect3DDevice,
    event_query: ID3D11Query,
    signal: Arc<Signal>,
    gpu: GpuVideoContext,
    uploads: Arc<Mutex<UploadStore>>,
    id: u64,
    depth: u32,
    size: (u32, u32),
    surfaces: Vec<SharedSurface>,
    surface_index: usize,
    ring: VideoGpuRing,
    frame_token: Option<i64>,
    closed_token: Option<i64>,
    window: Option<HWND>,
}

impl Capture {
    fn new(
        id: u64,
        selector: Selector,
        cursor: bool,
        depth: u32,
        uploads: Arc<Mutex<UploadStore>>,
        gpu: GpuVideoContext,
        signal: Arc<Signal>,
        ready: &mut Option<SyncSender<Result<(), String>>>,
    ) -> Result<Self, String> {
        let _dpi = DpiContext::enter();
        if !GraphicsCaptureSession::IsSupported()
            .map_err(|error| format!("query WGC support: {error}"))?
        {
            return Err("desktop capture requires Windows 10 2004 (build 19041) or newer".into());
        }
        let interop: IGraphicsCaptureItemInterop =
            factory::<GraphicsCaptureItem, IGraphicsCaptureItemInterop>()
                .map_err(|error| format!("create WGC item factory: {error}"))?;
        let (item, window) = create_item(selector, &interop)?;
        let size = item
            .Size()
            .map_err(|error| format!("read WGC item size: {error}"))?;
        if size.Width < 2 || size.Height < 2 {
            return Err("the capture target has no capturable area".into());
        }
        let CaptureDevice { device, context } = create_capture_device(&gpu)?;
        let dxgi: IDXGIDevice = device
            .cast()
            .map_err(|error| format!("query capture DXGI device: {error}"))?;
        let inspectable: IInspectable = unsafe { CreateDirect3D11DeviceFromDXGIDevice(&dxgi) }
            .map_err(|error| format!("create WinRT D3D device: {error}"))?;
        let winrt: IDirect3DDevice = inspectable
            .cast()
            .map_err(|error| format!("cast WinRT D3D device: {error}"))?;
        let pool = Direct3D11CaptureFramePool::CreateFreeThreaded(
            &winrt,
            DirectXPixelFormat::B8G8R8A8UIntNormalized,
            BUFFERS,
            size,
        )
        .map_err(|error| format!("create WGC frame pool: {error}"))?;
        let frame_token = pool
            .FrameArrived(
                &TypedEventHandler::<Direct3D11CaptureFramePool, IInspectable>::new({
                    let signal = Arc::clone(&signal);
                    move |_, _| {
                        signal.notify(Event::Frame);
                        Ok(())
                    }
                }),
            )
            .map_err(|error| format!("register WGC frames: {error}"))?;
        let closed_token = item
            .Closed(
                &TypedEventHandler::<GraphicsCaptureItem, IInspectable>::new({
                    let signal = Arc::clone(&signal);
                    move |_, _| {
                        signal.notify(Event::Closed);
                        Ok(())
                    }
                }),
            )
            .map_err(|error| format!("register WGC closed: {error}"))?;
        let session = pool
            .CreateCaptureSession(&item)
            .map_err(|error| format!("create WGC session: {error}"))?;
        session
            .SetIsCursorCaptureEnabled(cursor)
            .map_err(|error| format!("configure WGC cursor: {error}"))?;
        // Borderless capture is a Windows 11 capability. A refusal only leaves
        // the OS-drawn border in place; it does not change what is captured.
        let _ = session.SetIsBorderRequired(false);
        let mut event_query = None;
        unsafe {
            device
                .CreateQuery(
                    &D3D11_QUERY_DESC {
                        Query: D3D11_QUERY_EVENT,
                        MiscFlags: 0,
                    },
                    Some(&mut event_query),
                )
                .map_err(|error| format!("create D3D11 event query: {error}"))?;
        }
        let capture = Self {
            item,
            pool,
            session: Some(session),
            device,
            context,
            winrt,
            event_query: event_query.ok_or("CreateQuery returned no query")?,
            signal,
            gpu,
            uploads,
            id,
            depth: depth.clamp(1, 8),
            size: (size.Width as u32, size.Height as u32),
            surfaces: Vec::new(),
            surface_index: 0,
            ring: VideoGpuRing::new(depth.clamp(1, 8).max(3)),
            frame_token: Some(frame_token),
            closed_token: Some(closed_token),
            window,
        };
        capture
            .session
            .as_ref()
            .ok_or("WGC session is missing")?
            .StartCapture()
            .map_err(|error| format!("start WGC: {error}"))?;
        send_ready(ready, Ok(()));
        Ok(capture)
    }

    fn run(&mut self, interval: Duration, stop: &AtomicBool) -> Result<(), String> {
        let mut pending: Option<Captured> = None;
        let mut pace = Pace::new(interval, Instant::now());
        loop {
            if stop.load(Ordering::Relaxed) {
                return Ok(());
            }
            let now = Instant::now();
            let mut deadline = pace.deadline();
            if self.window.is_some() {
                deadline = deadline.min(now + MINIMIZE_POLL);
            }
            match self.signal.wait(Some(deadline)) {
                Event::Stop => return Ok(()),
                Event::Closed => return Err("the desktop capture target closed".into()),
                Event::Frame | Event::Deadline => {}
            }
            // Keep only the newest frame; an older one must not delay the one
            // the compose clock can use now.
            while let Some(frame) = self.next_frame()? {
                pending = Some(Captured(frame));
            }
            let Some(frame) = pending.take() else {
                continue;
            };
            if self
                .window
                .is_some_and(|window| unsafe { IsIconic(window) }.as_bool())
            {
                // A minimized window keeps the last picture on screen.
                continue;
            }
            let content = frame
                .0
                .ContentSize()
                .map_err(|error| format!("read WGC content size: {error}"))?;
            if content.Width < 2 || content.Height < 2 {
                continue;
            }
            let size = (content.Width as u32, content.Height as u32);
            if size != self.size {
                self.recreate(size)?;
                continue;
            }
            let now = Instant::now();
            if !pace.take(now) {
                // Keep the newest change until its slot. Dropping it would lose
                // a change on a display that goes static between two slots.
                pending = Some(frame);
                continue;
            }
            self.import(&frame)?;
        }
    }

    fn next_frame(&self) -> Result<Option<Direct3D11CaptureFrame>, String> {
        let mut frame = std::ptr::null_mut();
        unsafe {
            (self.pool.vtable().TryGetNextFrame)(self.pool.as_raw(), &mut frame)
                .ok()
                .map_err(|error| format!("read WGC frame: {error}"))?;
        }
        if frame.is_null() {
            return Ok(None);
        }
        Ok(Some(unsafe { Direct3D11CaptureFrame::from_raw(frame) }))
    }

    fn recreate(&mut self, size: (u32, u32)) -> Result<(), String> {
        self.pool
            .Recreate(
                &self.winrt,
                DirectXPixelFormat::B8G8R8A8UIntNormalized,
                BUFFERS,
                SizeInt32 {
                    Width: size.0 as i32,
                    Height: size.1 as i32,
                },
            )
            .map_err(|error| format!("resize WGC frame pool: {error}"))?;
        self.size = size;
        self.surfaces.clear();
        self.surface_index = 0;
        self.ring = VideoGpuRing::new(self.depth.max(3));
        Ok(())
    }

    fn ensure_surfaces(&mut self) -> Result<(), String> {
        if !self.surfaces.is_empty() {
            return Ok(());
        }
        for _ in 0..BUFFERS {
            let (texture, resource) =
                self.gpu
                    .dxgi
                    .create_shared_bgra(&self.device, self.size.0, self.size.1)?;
            self.surfaces.push(SharedSurface { texture, resource });
        }
        Ok(())
    }

    fn import(&mut self, frame: &Captured) -> Result<(), String> {
        self.ensure_surfaces()?;
        let surface_access = frame
            .0
            .Surface()
            .map_err(|error| format!("read WGC surface: {error}"))?;
        let access: IDirect3DDxgiInterfaceAccess = surface_access
            .cast()
            .map_err(|error| format!("query WGC surface: {error}"))?;
        let source: ID3D11Texture2D = unsafe { access.GetInterface() }
            .map_err(|error| format!("read WGC texture: {error}"))?;
        let index = self.surface_index % self.surfaces.len();
        self.surface_index = (index + 1) % self.surfaces.len();
        let (width, height) = self.size;
        let destination: ID3D11Resource = self.surfaces[index]
            .texture
            .cast()
            .map_err(|error| error.to_string())?;
        let source: ID3D11Resource = source.cast().map_err(|error| error.to_string())?;
        unsafe {
            self.context.CopyResource(&destination, &source);
            self.context.End(&self.event_query);
            self.context.Flush();
        }
        self.wait_for_copy()?;
        let pts = frame
            .0
            .SystemRelativeTime()
            .map(|time| time.Duration)
            .unwrap_or(0);
        let gpu_frame = self.gpu.dxgi.import_shared_bgra(
            &self.gpu,
            &mut self.ring,
            &self.surfaces[index].resource,
            width,
            height,
            pts,
        )?;
        self.push(gpu_frame);
        Ok(())
    }

    /// The wgpu copy must not read the shared texture until the D3D11 copy has
    /// completed, so wait for the event query before handing it over. The next
    /// frame's `copy_bgra` also completes before it returns, which keeps the
    /// producer and consumer from ever touching the allocation together.
    fn wait_for_copy(&self) -> Result<(), String> {
        let mut spins = 0u32;
        loop {
            let result = unsafe {
                (self.context.vtable().GetData)(
                    self.context.as_raw(),
                    self.event_query.as_raw(),
                    std::ptr::null_mut(),
                    0,
                    0,
                )
            };
            if result.is_err() {
                return Err(format!("wait for desktop copy: {result}"));
            }
            if result.0 != 1 {
                return Ok(());
            }
            spins = spins.wrapping_add(1);
            if spins > 200_000 {
                return Err("the desktop copy did not complete".into());
            }
            if spins < 16 {
                std::hint::spin_loop();
            } else {
                thread::yield_now();
            }
        }
    }

    fn push(&self, frame: GpuVideoFrame) {
        let mut uploads = self.uploads.lock_or_recover();
        uploads.ensure_playout(
            self.id,
            frame.width.max(2),
            frame.height.max(2),
            CpuFormat::GpuRgba,
            self.depth,
        );
        uploads.set_ring_vram(self.id, self.ring.vram_bytes());
        let _ = uploads.push_playout_gpu(self.id, frame);
    }
}

impl Drop for Capture {
    fn drop(&mut self) {
        if let Some(token) = self.frame_token.take() {
            let _ = self.pool.RemoveFrameArrived(token);
        }
        if let Some(token) = self.closed_token.take() {
            let _ = self.item.RemoveClosed(token);
        }
        if let Some(session) = self.session.take() {
            let _ = session.Close();
        }
        let _ = self.pool.Close();
    }
}

fn create_item(
    selector: Selector,
    interop: &IGraphicsCaptureItemInterop,
) -> Result<(GraphicsCaptureItem, Option<HWND>), String> {
    match selector {
        Selector::Display(index) => {
            let monitors = monitors();
            let monitor = monitors
                .get(index as usize)
                .ok_or_else(|| format!("no display at index {index}"))?;
            let item: GraphicsCaptureItem = unsafe { interop.CreateForMonitor(monitor.handle) }
                .map_err(|error| format!("create display capture: {error}"))?;
            Ok((item, None))
        }
        Selector::Window(handle) => {
            let window = HWND(handle as *mut c_void);
            if unsafe { IsIconic(window) }.as_bool() {
                return Err("cannot start desktop capture from a minimized window".into());
            }
            let mut affinity = 0u32;
            if unsafe { GetWindowDisplayAffinity(window, &mut affinity) }.is_ok()
                && (affinity == WDA_EXCLUDEFROMCAPTURE.0 || affinity == WDA_MONITOR.0)
            {
                return Err("this window is protected from capture".into());
            }
            let item: GraphicsCaptureItem = unsafe { interop.CreateForWindow(window) }
                .map_err(|error| format!("create window capture: {error}"))?;
            Ok((item, Some(window)))
        }
    }
}

pub struct DesktopPump {
    stop: Arc<AtomicBool>,
    signal: Arc<Signal>,
    error: Arc<Mutex<String>>,
    closed: Arc<AtomicBool>,
    join: Option<JoinHandle<()>>,
}

impl DesktopPump {
    #[allow(clippy::too_many_arguments)]
    pub fn start(
        id: u64,
        target: &str,
        cursor: bool,
        fps_num: u32,
        fps_den: u32,
        depth: u32,
        uploads: Arc<Mutex<UploadStore>>,
        gpu: GpuVideoContext,
    ) -> Result<Self, String> {
        let selector = super::parse_selector(target)?;
        let stop = Arc::new(AtomicBool::new(false));
        let signal = Arc::new(Signal::default());
        let error = Arc::new(Mutex::new(String::new()));
        let closed = Arc::new(AtomicBool::new(false));
        let (ready_tx, ready_rx) = mpsc::sync_channel(1);
        let stop_thread = Arc::clone(&stop);
        let signal_thread = Arc::clone(&signal);
        let error_thread = Arc::clone(&error);
        let closed_thread = Arc::clone(&closed);
        let interval = fps_interval(fps_num, fps_den);
        let join = thread::Builder::new()
            .name(format!("eiviz-desktop-{id}"))
            .spawn(move || {
                let mut ready = Some(ready_tx);
                let result = run(
                    id,
                    selector,
                    cursor,
                    interval,
                    depth,
                    uploads,
                    gpu,
                    Arc::clone(&signal_thread),
                    Arc::clone(&stop_thread),
                    &mut ready,
                );
                if let Some(tx) = ready.take() {
                    let _ = tx.send(result.as_ref().map(|_| ()).map_err(Clone::clone));
                }
                if let Err(failure) = &result {
                    *error_thread.lock_or_recover() = failure.clone();
                    closed_thread.store(true, Ordering::Relaxed);
                }
            })
            .map_err(|failure| format!("start desktop capture thread: {failure}"))?;
        match ready_rx.recv_timeout(START_TIMEOUT) {
            Ok(Ok(())) => Ok(Self {
                stop,
                signal,
                error,
                closed,
                join: Some(join),
            }),
            Ok(Err(failure)) => {
                stop.store(true, Ordering::Relaxed);
                signal.notify(Event::Stop);
                let _ = crate::diag::join_timeout(join, Duration::from_secs(2), "desktop-start");
                Err(failure)
            }
            Err(RecvTimeoutError::Timeout) => {
                stop.store(true, Ordering::Relaxed);
                signal.notify(Event::Stop);
                let _ = crate::diag::join_timeout(join, Duration::from_secs(2), "desktop-start");
                Err("desktop capture did not start in time".into())
            }
            Err(RecvTimeoutError::Disconnected) => {
                let _ = crate::diag::join_timeout(join, Duration::from_secs(2), "desktop-start");
                Err("desktop capture thread stopped before it was ready".into())
            }
        }
    }

    pub fn error(&self) -> String {
        self.error.lock_or_recover().clone()
    }

    pub fn connected(&self) -> bool {
        !self.closed.load(Ordering::Relaxed)
    }
}

impl Drop for DesktopPump {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Relaxed);
        self.signal.notify(Event::Stop);
        if let Some(join) = self.join.take() {
            let _ = crate::diag::join_timeout(join, Duration::from_secs(2), "desktop-capture");
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn run(
    id: u64,
    selector: Selector,
    cursor: bool,
    interval: Duration,
    depth: u32,
    uploads: Arc<Mutex<UploadStore>>,
    gpu: GpuVideoContext,
    signal: Arc<Signal>,
    stop: Arc<AtomicBool>,
    ready: &mut Option<SyncSender<Result<(), String>>>,
) -> Result<(), String> {
    let _apartment = Apartment::new()?;
    let mut capture = Capture::new(id, selector, cursor, depth, uploads, gpu, signal, ready)?;
    capture.run(interval, &stop)
}

fn send_ready(ready: &mut Option<SyncSender<Result<(), String>>>, value: Result<(), String>) {
    if let Some(tx) = ready.take() {
        let _ = tx.send(value);
    }
}

fn fps_interval(fps_num: u32, fps_den: u32) -> Duration {
    let rate = if fps_num == 0 || fps_den == 0 {
        60.0
    } else {
        fps_num as f64 / fps_den as f64
    };
    Duration::from_secs_f64(1.0 / rate.clamp(1.0, 240.0)).max(Duration::from_millis(1))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn frame_interval_uses_the_master_rate_when_unset() {
        assert_eq!(fps_interval(0, 0), Duration::from_secs_f64(1.0 / 60.0));
        assert_eq!(fps_interval(30, 1), Duration::from_secs_f64(1.0 / 30.0));
        assert_eq!(
            fps_interval(60_000, 1_001),
            Duration::from_secs_f64(1_001.0 / 60_000.0)
        );
    }

    #[test]
    fn pace_submits_at_most_once_per_interval() {
        let now = Instant::now();
        let mut pace = Pace::new(Duration::from_millis(20), now);
        assert!(pace.take(now));
        let sent = (1..=50)
            .map(|step| now + Duration::from_millis(4 * step))
            .filter(|at| pace.take(*at))
            .count();
        assert_eq!(sent, 10);
    }

    /// Real WGC capture into the upload store. `mixer_create` is process-global,
    /// so this drives the device and the capture module directly instead.
    #[test]
    #[ignore = "requires an interactive Windows desktop with a DX12 adapter"]
    fn captures_the_primary_display_into_the_upload_store() {
        let device = crate::device::GpuDevice::with_backend(crate::device::BackendRequest::Dx12)
            .expect("DX12 device");
        let gpu = GpuVideoContext::new(&device).expect("GPU video context");
        let uploads = Arc::new(Mutex::new(UploadStore::default()));
        let pump = DesktopPump::start(4242, "display:0", true, 60, 1, 1, Arc::clone(&uploads), gpu)
            .expect("start desktop capture");
        let deadline = Instant::now() + Duration::from_secs(10);
        while Instant::now() < deadline {
            if uploads.lock_or_recover().has_video_frame(4242) {
                break;
            }
            thread::sleep(Duration::from_millis(50));
        }
        let received = uploads.lock_or_recover().has_video_frame(4242);
        let error = pump.error();
        assert!(received, "no desktop frame arrived: {error}");
        assert!(error.is_empty(), "capture reported {error}");
        drop(pump);
    }
}
