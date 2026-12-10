//! Desktop capture targets and selectors, shared by the C ABI and the session
//! reconciler.
//!
//! A selection is a string so a session file and the ABI carry the same value:
//! `display:<index>` for a monitor and `window:<HWND>` for a top-level window.
//! The capture itself is Windows-only; other platforms report an empty target
//! list and refuse to start.

use serde::Serialize;

/// What a captured source is.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Selector {
    Display(u32),
    Window(usize),
}

/// One row of the target picker. The host formats the label; the capture only
/// needs `id`.
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct DesktopTarget {
    /// `display` or `window`.
    pub kind: &'static str,
    pub id: String,
    pub name: String,
    pub width: u32,
    pub height: u32,
    pub primary: bool,
    /// Position in the display list, zero based. Windows use zero.
    pub index: u32,
    /// The window opts out of capture (`WDA_EXCLUDEFROMCAPTURE` / `WDA_MONITOR`).
    pub protected: bool,
}

/// Parses a saved target. Both forms are strict: a malformed selector is an
/// error rather than a silent fallback to the primary display.
pub fn parse_selector(raw: &str) -> Result<Selector, String> {
    let raw = raw.trim();
    if let Some(rest) = raw.strip_prefix("display:") {
        let index = rest
            .parse::<u32>()
            .map_err(|_| format!("invalid desktop display selector {raw:?}"))?;
        return Ok(Selector::Display(index));
    }
    if let Some(rest) = raw.strip_prefix("window:") {
        let handle = rest
            .parse::<usize>()
            .map_err(|_| format!("invalid desktop window selector {raw:?}"))?;
        if handle == 0 {
            return Err("a desktop window handle cannot be null".into());
        }
        return Ok(Selector::Window(handle));
    }
    Err(format!(
        "desktop target must be display:<index> or window:<HWND>, got {raw:?}"
    ))
}

/// Every capturable target on this machine. Empty where capture is unavailable.
pub fn targets() -> Vec<DesktopTarget> {
    #[cfg(windows)]
    {
        win::enumerate_targets()
    }
    #[cfg(not(windows))]
    {
        Vec::new()
    }
}

/// JSON form handed to hosts over the C ABI and the control API.
pub fn targets_json() -> String {
    serde_json::to_string(&targets()).unwrap_or_else(|_| "[]".to_string())
}

#[cfg(windows)]
pub mod win;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn selectors_round_trip_their_prefix() {
        assert_eq!(parse_selector("display:0").unwrap(), Selector::Display(0));
        assert_eq!(parse_selector("display:3").unwrap(), Selector::Display(3));
        assert_eq!(
            parse_selector("window:1234").unwrap(),
            Selector::Window(1234)
        );
        assert_eq!(parse_selector(" window:1 ").unwrap(), Selector::Window(1));
    }

    #[test]
    fn malformed_selectors_are_refused() {
        for raw in [
            "",
            "0",
            "display:",
            "display:-1",
            "window:",
            "window:0",
            "window:-1",
            "screen:1",
        ] {
            assert!(parse_selector(raw).is_err(), "{raw:?} must be refused");
        }
    }

    #[test]
    fn targets_json_is_an_array_even_when_capture_is_unavailable() {
        let json = targets_json();
        assert!(json.starts_with('[') && json.ends_with(']'), "{json}");
    }
}
