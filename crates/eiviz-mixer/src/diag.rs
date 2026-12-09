use std::collections::HashMap;
use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock, mpsc};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

const MAX_LOG_BYTES: u64 = 2 * 1024 * 1024;
const SLOW_LOCK_MS: u128 = 20;

static INIT: OnceLock<()> = OnceLock::new();
static LOG: Mutex<Option<std::fs::File>> = Mutex::new(None);
static HTTP_LOG: Mutex<Option<std::fs::File>> = Mutex::new(None);
static PROFILE_SEND: OnceLock<bool> = OnceLock::new();
static READBACK_US: AtomicU64 = AtomicU64::new(0);
static READBACK_N: AtomicU64 = AtomicU64::new(0);

pub fn init() {
    INIT.get_or_init(|| {
        install_panic_hook();
        #[cfg(windows)]
        install_unhandled_exception_filter();
        if let Ok(mut slot) = LOG.lock() {
            *slot = open_log();
        }
        write("INFO", "diag init");
    });
}

pub fn info(message: &str) {
    init();
    write("INFO", message);
}

/// Set `EIVIZ_PROFILE_SEND=1` before launch to log NDI pack/SDK and GPU
/// readback averages about once a second.
pub fn profile_send() -> bool {
    *PROFILE_SEND.get_or_init(|| {
        let on = std::env::var("EIVIZ_PROFILE_SEND")
            .map(|v| v != "0" && !v.is_empty())
            .unwrap_or(false);
        if on {
            info("profile send timings on (EIVIZ_PROFILE_SEND)");
        }
        on
    })
}

pub fn add_readback(elapsed: Duration) {
    if !profile_send() {
        return;
    }
    READBACK_US.fetch_add(elapsed.as_micros() as u64, Ordering::Relaxed);
    READBACK_N.fetch_add(1, Ordering::Relaxed);
}

pub fn take_readback_avg_ms() -> Option<f32> {
    let n = READBACK_N.swap(0, Ordering::Relaxed);
    if n == 0 {
        return None;
    }
    let us = READBACK_US.swap(0, Ordering::Relaxed);
    Some(us as f32 / n as f32 / 1000.0)
}

pub fn warn(message: &str) {
    init();
    write("WARN", message);
}

pub fn error(message: &str) {
    init();
    write("ERROR", message);
}

/// Live send failures can repeat every audio packet. Keep the first line
/// and a heartbeat so the log stays readable.
pub fn warn_throttled(key: &str, message: &str) {
    const WINDOW: Duration = Duration::from_secs(5);
    static LAST: OnceLock<Mutex<HashMap<String, Instant>>> = OnceLock::new();
    let map = LAST.get_or_init(|| Mutex::new(HashMap::new()));
    if let Ok(mut last) = map.lock() {
        if let Some(prev) = last.get(key)
            && prev.elapsed() < WINDOW
        {
            return;
        }
        last.insert(key.to_string(), Instant::now());
    }
    warn(message);
}

pub fn error_throttled(message: &str) {
    const WINDOW: Duration = Duration::from_secs(2);
    static LAST: OnceLock<Mutex<HashMap<String, Instant>>> = OnceLock::new();
    let map = LAST.get_or_init(|| Mutex::new(HashMap::new()));
    if let Ok(mut last) = map.lock() {
        if let Some(prev) = last.get(message)
            && prev.elapsed() < WINDOW
        {
            return;
        }
        last.insert(message.to_string(), Instant::now());
    }
    error(message);
}

pub fn http_info(message: &str) {
    init();
    write_http("INFO", message);
}

pub fn http_warn(message: &str) {
    init();
    write_http("WARN", message);
}

pub fn http_error(message: &str) {
    init();
    write_http("ERROR", message);
}

pub fn log_dir() -> PathBuf {
    if let Ok(dir) = std::env::var("LOCALAPPDATA") {
        if !dir.is_empty() {
            return PathBuf::from(dir).join("eiviz");
        }
    }
    if let Ok(home) = std::env::var("HOME") {
        let mac = PathBuf::from(&home)
            .join("Library")
            .join("Logs")
            .join("eiviz");
        if cfg!(target_os = "macos") || mac.parent().is_some_and(|p| p.exists()) {
            return mac;
        }
        return PathBuf::from(home).join(".eiviz");
    }
    std::env::current_exe()
        .ok()
        .and_then(|exe| exe.parent().map(|dir| dir.to_path_buf()))
        .unwrap_or_else(|| PathBuf::from("."))
}

pub fn join_timeout(handle: JoinHandle<()>, timeout: Duration, name: &str) -> bool {
    let (tx, rx) = mpsc::channel();
    let join_name = format!("eiviz-join-{name}");
    if thread::Builder::new()
        .name(join_name)
        .spawn(move || {
            let _ = handle.join();
            let _ = tx.send(());
        })
        .is_err()
    {
        warn(&format!("{name} join helper failed to spawn"));
        return false;
    }
    if rx.recv_timeout(timeout).is_err() {
        warn(&format!(
            "{name} join timed out after {}ms",
            timeout.as_millis()
        ));
        false
    } else {
        true
    }
}

pub fn lock_held<T>(name: &str, start: Instant, result: T) -> T {
    let ms = start.elapsed().as_millis();
    if ms >= SLOW_LOCK_MS {
        warn(&format!("{name} held {ms}ms"));
    }
    result
}

fn write(level: &str, message: &str) {
    let line = format!("{} {level} {message}\n", timestamp());
    write_stderr(&line);
    let Ok(mut slot) = LOG.lock() else {
        return;
    };
    if slot.is_none() {
        *slot = open_log();
    }
    if let Some(file) = slot.as_mut() {
        let _ = file.write_all(line.as_bytes());
        let _ = file.flush();
    }
}

/// Writes a diagnostic line to stderr without letting a closed or broken stream
/// abort the mixer. `eprint!` panics when the write fails, and the panic hook logs
/// through this same path: when the host launched the app with stderr redirected
/// to a file it could not write (or the reader went away), the first `diag init`
/// line panicked, the hook panicked again inside `write`, and the process aborted
/// before it could boot.
fn write_stderr(line: &str) {
    write_stderr_to(std::io::stderr().lock(), line);
}

fn write_stderr_to(mut sink: impl Write, line: &str) {
    let _ = sink.write_all(line.as_bytes());
    let _ = sink.flush();
}

fn timestamp() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0)
}

fn write_http(level: &str, message: &str) {
    write(level, message);
    let line = format!("{} {level} {message}\n", timestamp());
    let Ok(mut slot) = HTTP_LOG.lock() else {
        return;
    };
    if slot.is_none() {
        *slot = open_named_log("eiviz-mixer-http.log");
    }
    if let Some(file) = slot.as_mut() {
        let _ = file.write_all(line.as_bytes());
        let _ = file.flush();
    }
}

fn open_log() -> Option<std::fs::File> {
    open_named_log("eiviz-mixer.log")
}

fn open_named_log(name: &str) -> Option<std::fs::File> {
    let dir = log_dir();
    fs::create_dir_all(&dir).ok()?;
    let path = dir.join(name);
    if let Ok(meta) = fs::metadata(&path) {
        if meta.len() >= MAX_LOG_BYTES {
            let old = dir.join(format!("{name}.old"));
            let _ = fs::remove_file(&old);
            let _ = fs::rename(&path, old);
        }
    }
    OpenOptions::new().create(true).append(true).open(path).ok()
}

fn install_panic_hook() {
    let previous = std::panic::take_hook();
    std::panic::set_hook(Box::new(move |info| {
        let payload = info
            .payload()
            .downcast_ref::<&str>()
            .copied()
            .or_else(|| info.payload().downcast_ref::<String>().map(String::as_str))
            .unwrap_or("panic");
        let location = info
            .location()
            .map(|loc| format!("{}:{}", loc.file(), loc.line()))
            .unwrap_or_else(|| "unknown".into());
        write("ERROR", &format!("panic at {location}: {payload}"));
        write_crash(&format!("panic at {location}: {payload}"));
        previous(info);
    }));
}

fn write_crash(message: &str) {
    let dir = log_dir();
    let _ = fs::create_dir_all(&dir);
    if let Ok(mut file) = OpenOptions::new()
        .create(true)
        .append(true)
        .open(dir.join("eiviz-crash.log"))
    {
        let _ = writeln!(file, "{} ERROR {message}", timestamp());
    }
}

/// `EXCEPTION_RECORD` as Win32 lays it out. Only the fields the log line needs are
/// read, but the offsets are fixed by the OS, so the rest stays listed.
#[cfg(windows)]
#[repr(C)]
#[allow(dead_code)]
struct ExceptionRecord {
    code: u32,
    flags: u32,
    record: *mut core::ffi::c_void,
    address: *mut core::ffi::c_void,
    number_parameters: u32,
    information: [usize; 15],
}

#[cfg(windows)]
#[repr(C)]
#[allow(dead_code)]
struct ExceptionPointers {
    record: *mut ExceptionRecord,
    context: *mut core::ffi::c_void,
}

/// The faults an operator can tell apart without a debugger. Everything else keeps its
/// hex code, which is still enough to search for.
#[cfg(windows)]
fn exception_kind(code: u32) -> &'static str {
    match code {
        0xC000_0005 => "access violation",
        0xC000_001D => "illegal instruction",
        0xC000_008C => "array bounds exceeded",
        0xC000_0094 => "integer divide by zero",
        0xC000_00FD | 0xC000_0409 => "stack overflow",
        0xC000_0135 => "privileged instruction",
        0xE043_4352 => "CLR exception",
        0xE06D_7363 => "C++ exception",
        _ => "fault",
    }
}

/// Names the crash in the log. The code and the faulting address are what separate a
/// driver fault from our own bad pointer, and the old line said neither, so every
/// native crash read the same: "native unhandled exception".
#[cfg(windows)]
unsafe fn describe_unhandled_exception(info: *mut core::ffi::c_void) -> String {
    const UNKNOWN: &str = "native unhandled exception";
    if info.is_null() {
        return UNKNOWN.to_string();
    }
    // SAFETY: the filter is handed EXCEPTION_POINTERS* for the duration of the call.
    let record = unsafe { (*(info as *const ExceptionPointers)).record };
    if record.is_null() {
        return UNKNOWN.to_string();
    }
    // SAFETY: the record belongs to the same EXCEPTION_POINTERS, which is still live.
    let code = unsafe { (*record).code };
    // SAFETY: as above.
    let address = unsafe { (*record).address } as usize;
    format!(
        "{UNKNOWN} code=0x{code:08X} ({}) address=0x{address:x}",
        exception_kind(code)
    )
}

#[cfg(windows)]
fn install_unhandled_exception_filter() {
    unsafe extern "system" {
        fn SetUnhandledExceptionFilter(
            handler: Option<unsafe extern "system" fn(*mut core::ffi::c_void) -> i32>,
        ) -> Option<unsafe extern "system" fn(*mut core::ffi::c_void) -> i32>;
    }
    unsafe {
        SetUnhandledExceptionFilter(Some(on_unhandled_exception));
    }
}

#[cfg(windows)]
unsafe extern "system" fn on_unhandled_exception(info: *mut core::ffi::c_void) -> i32 {
    // SAFETY: EXCEPTION_POINTERS* is valid only inside this call, which is where it is read.
    write_crash(&unsafe { describe_unhandled_exception(info) });
    0
}

static SURFACE_LOST: AtomicU64 = AtomicU64::new(0);
static RENDER_SKIPPED: AtomicU64 = AtomicU64::new(0);
static FRAMES_RENDERED: AtomicU64 = AtomicU64::new(0);
static FATAL: AtomicBool = AtomicBool::new(false);
static FATAL_TAKEN: AtomicBool = AtomicBool::new(false);
static FATAL_MSG: Mutex<String> = Mutex::new(String::new());

pub fn note_surface_lost() {
    SURFACE_LOST.fetch_add(1, Ordering::Relaxed);
}

pub fn surface_lost() -> u64 {
    SURFACE_LOST.load(Ordering::Relaxed)
}

pub fn add_render_skipped(count: u64) {
    if count > 0 {
        RENDER_SKIPPED.fetch_add(count, Ordering::Relaxed);
    }
}

pub fn render_skipped() -> u64 {
    RENDER_SKIPPED.load(Ordering::Relaxed)
}

/// Counts composed frames. The rate this grows at is the master frame rate, which is
/// what an operator needs to know when a preview looks slow: it says whether the mixer
/// is behind or only the window.
pub fn note_frame_rendered() {
    FRAMES_RENDERED.fetch_add(1, Ordering::Relaxed);
}

/// Resets the counters an operator reads in the resource window. Live state
/// (fatal flag, error text) is deliberately not cleared.
pub fn reset_metrics() {
    SURFACE_LOST.store(0, Ordering::Relaxed);
    RENDER_SKIPPED.store(0, Ordering::Relaxed);
    FRAMES_RENDERED.store(0, Ordering::Relaxed);
}

pub fn frames_rendered() -> u64 {
    FRAMES_RENDERED.load(Ordering::Relaxed)
}

pub fn mark_fatal(message: impl Into<String>) {
    let message = message.into();
    error(&message);
    write_crash(&message);
    if let Ok(mut slot) = FATAL_MSG.lock() {
        if slot.is_empty() {
            *slot = message;
        }
    }
    FATAL.store(true, Ordering::Release);
}

pub fn is_fatal() -> bool {
    FATAL.load(Ordering::Acquire)
}

pub fn reset_generation() {
    FATAL.store(false, Ordering::Release);
    FATAL_TAKEN.store(false, Ordering::Release);
    if let Ok(mut slot) = FATAL_MSG.lock() {
        slot.clear();
    }
}

/// First caller receives the message. Later callers get `None` so the host
/// shows the fatal dialog only once. The fatal flag itself stays set.
pub fn take_fatal() -> Option<String> {
    if !FATAL.load(Ordering::Acquire) {
        return None;
    }
    if FATAL_TAKEN.swap(true, Ordering::AcqRel) {
        return None;
    }
    FATAL_MSG
        .lock()
        .ok()
        .map(|slot| slot.clone())
        .filter(|msg| !msg.is_empty())
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A stderr whose reader has gone away: every write fails.
    struct BrokenStderr;

    impl Write for BrokenStderr {
        fn write(&mut self, _buffer: &[u8]) -> std::io::Result<usize> {
            Err(std::io::Error::new(
                std::io::ErrorKind::BrokenPipe,
                "closed",
            ))
        }

        fn flush(&mut self) -> std::io::Result<()> {
            Err(std::io::Error::new(
                std::io::ErrorKind::BrokenPipe,
                "closed",
            ))
        }
    }

    #[test]
    fn a_broken_stderr_does_not_panic() {
        write_stderr_to(BrokenStderr, "diag init\n");
    }

    /// A crash line has to say which fault it was. Everything that is not a known code
    /// keeps the hex so it can still be searched for, and a missing record still logs.
    #[cfg(windows)]
    #[test]
    fn describes_a_native_fault_by_code_and_address() {
        let mut record = ExceptionRecord {
            code: 0xC000_0005,
            flags: 0,
            record: std::ptr::null_mut(),
            address: 0x1234 as *mut core::ffi::c_void,
            number_parameters: 0,
            information: [0; 15],
        };
        let mut pointers = ExceptionPointers {
            record: &mut record,
            context: std::ptr::null_mut(),
        };
        let info = &mut pointers as *mut ExceptionPointers as *mut core::ffi::c_void;
        // SAFETY: `info` points at a live EXCEPTION_POINTERS built just above.
        let described = unsafe { describe_unhandled_exception(info) };
        assert_eq!(
            described,
            "native unhandled exception code=0xC0000005 (access violation) address=0x1234"
        );

        assert_eq!(exception_kind(0xC000_00FD), "stack overflow");
        assert_eq!(exception_kind(0xDEAD_BEEF), "fault");
        // SAFETY: a null info pointer is what the filter gets when the OS has no record.
        assert_eq!(
            unsafe { describe_unhandled_exception(std::ptr::null_mut()) },
            "native unhandled exception"
        );
    }
}
