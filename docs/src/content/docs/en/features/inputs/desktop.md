---
title: Desktop Capture
description: Capturing a Windows display or window as an Input
---

A Windows display or a top-level window as an Input. Frames stay on the GPU; nothing is
read back to the CPU. See [Inputs](/en/concepts/inputs/) for where Inputs sit in a session.

## Requirements

- Windows 10 version 2004 (build 19041) or newer
- The DX12 renderer (Settings → renderer)
- At least one capturable display or window

Desktop capture is not available on macOS or Linux. A session written on Windows still
opens there; the Input stays black and the host says why.

## Add one

1. Open **Add Input**.
2. Pick **Desktop**.
3. Choose a display or a window from the list.
4. Decide whether the cursor is drawn, the capture rate, and the frame buffer, then OK.

## Settings

- **Cursor** — draw the operating-system cursor into the picture.
- **Capture rate** — 60 / 30 / 25 / 24 fps. A display refreshing faster still reaches the
  compose clock at this cap.
- **Frame buffer (1–8)** — absorbs jitter on this source.

## Limits

- A window is stored by its window handle. Closing the window invalidates the target, so
  pick it again. A display is stored by its position in the list, with the primary display
  first.
- A window that opts out of screen capture (`WDA_EXCLUDEFROMCAPTURE` / `WDA_MONITOR`) is
  listed as **protected from capture** and cannot be started. The protection is never
  bypassed.
- Minimized windows are not listed. Minimizing while capturing keeps the last picture.
- Changing a display resolution or a window size recreates the capture.
- The secure desktop (UAC) and DRM-protected video can be black.
- An HDR display arrives as SDR tone-mapped BGRA.
- Audio is not included. Use an **Audio** Input for a microphone or loopback.
- The OS-drawn capture border can remain on Windows versions before Windows 11.

## Games and anti-cheat

Desktop capture uses only the documented OS API (Windows.Graphics.Capture). It does not
open the captured process, inject a DLL, hook an API, draw an overlay, or send input. A
game's own capture protection is respected.

It is still an external capture, like OBS: detection or blocking by an anti-cheat cannot be
guaranteed. A game that forbids capture shows black or fails at start. eiviz does not
disguise itself to evade anti-cheat. Follow each game's terms and the vendor's guidance.

## Session

The document stores `"kind": "Desktop"`, `pathOrAddress` as `display:<index>` or
`window:<HWND>`, `desktopCursor`, `captureFpsNum/Den`, and `frameBufferFrames`.

## Remote

When an Input is added from eiviz Remote, the list shows the **server's** displays and
windows.
