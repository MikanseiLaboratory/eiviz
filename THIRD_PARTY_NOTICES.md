# Third-party notices

eiviz original source is licensed under the PolyForm Shield License 1.0.0.
See `LICENSE` and `NOTICE`.

This file covers components that eiviz uses but does **not** relicense.
Those components stay under their own terms. Permissive licenses (MIT,
Apache-2.0, Zlib) allow use inside a more restrictive application as long
as copyright and permission notices are preserved.

## Direct Rust dependencies (`crates/eiviz-mixer/Cargo.toml`)

| Crate | License | Source |
| --- | --- | --- |
| avconduit | MIT OR Apache-2.0 | https://github.com/MikanseiLaboratory/avconduit |
| bytemuck | MIT OR Apache-2.0 | https://crates.io/crates/bytemuck |
| cpal | Apache-2.0 | https://crates.io/crates/cpal |
| gpu-video | MIT | https://github.com/software-mansion/smelter |
| image | MIT OR Apache-2.0 | https://crates.io/crates/image |
| openmediatransport | MIT | https://github.com/MikanseiLaboratory/openmediatransport-rs |
| pollster | Apache-2.0 OR MIT | https://crates.io/crates/pollster |
| raw-window-handle | MIT OR Apache-2.0 OR Zlib | https://crates.io/crates/raw-window-handle |
| rsac | MIT OR Apache-2.0 | https://github.com/Codeseys-Labs/rust-crossplat-audio-capture |
| thiserror | MIT OR Apache-2.0 | https://crates.io/crates/thiserror |
| vmx | MIT | https://github.com/MikanseiLaboratory/vmx-rs |
| wgpu | MIT OR Apache-2.0 | https://crates.io/crates/wgpu |
| windows | MIT OR Apache-2.0 | https://crates.io/crates/windows |

Transitive crates pulled by the above (for example naga, png, parking_lot)
are also MIT and/or Apache-2.0. Full versions are pinned in `Cargo.lock`.

Official Open Media Transport libraries that those git crates independently
reimplement (`libomtnet`, `libomt`, `libvmx`) are MIT as well. They are not
copied into this repository.

## Host (C# / WinUI 3)

The host targets .NET on Windows and uses WinUI 3 from the Windows App SDK,
plus the Windows Community Toolkit (MIT) for its DockPanel, GridSplitter and
WrapPanel controls. Those platform components are distributed by Microsoft and
the .NET Foundation under their own terms (typically MIT). This repository does
not vendor the .NET runtime or the Windows App SDK; the self-contained build
copies them from the NuGet packages at build time.

## ASIO trademark

eiviz talks to installed ASIO drivers through the public COM `IASIO`
interface. It does not redistribute Steinberg's ASIO SDK.

ASIO is a trademark of Steinberg Media Technologies GmbH. Using the ASIO
name or shipping an ASIO-enabled **commercial** product may require a
separate arrangement with Steinberg. That is independent of this
repository's PolyForm Shield terms.

## NDI®

eiviz's NDI I/O is implemented by
[avconduit](https://github.com/MikanseiLaboratory/avconduit) (MIT OR
Apache-2.0), a pure-Rust library. The mixer links no NDI SDK or vendor runtime,
and this repository does not relicense the protocol or the SDK.

NDI® is a registered trademark of Vizrt NDI AB. See https://ndi.video/.

## Binary releases

A binary build includes compiled third-party code. Keep this file, `LICENSE`,
and `NOTICE` next to the executable (or in the release archive) so MIT and
Apache-2.0 notice requirements stay satisfied.
