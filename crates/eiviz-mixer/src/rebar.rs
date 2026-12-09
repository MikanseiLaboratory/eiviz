//! Fast CPU→VRAM uploads and the [`FrameUploader`] mouth used by compose / NDI.
//!
//! wgpu's `queue.write_texture` stages through system memory. When the OS exposes
//! `D3D12_HEAP_TYPE_GPU_UPLOAD` (ReBAR on a discrete GPU, or UMA), Metal shared
//! textures, or Vulkan `DEVICE_LOCAL | HOST_VISIBLE`, CPU writes go straight into
//! VRAM. The default path then copies VRAM→VRAM into the compose texture.
//! Experimental direct-sample binds the upload-heap texture instead (Metal).

use crate::device::GpuDevice;

const LEGACY_BAR_BYTES: u64 = 256 * 1024 * 1024;
const MAX_STAGING_SLOTS: usize = 6;
#[cfg(target_os = "macos")]
const UMA_SLOTS: usize = 3;
#[cfg(target_os = "macos")]
const UMA_INGEST_MAX_SLOTS: usize = 6;

#[derive(Clone, Copy, Debug)]
pub struct RebarSnapshot {
    pub available: bool,
    pub uma: bool,
    pub gpu_upload_heaps: bool,
    pub bar_bytes: u64,
    pub vram_bytes: u64,
    pub adapter: [u8; 128],
}

impl RebarSnapshot {
    pub fn unavailable(adapter: &str) -> Self {
        let mut name = [0u8; 128];
        copy_cstr(&mut name, adapter);
        Self {
            available: false,
            uma: false,
            gpu_upload_heaps: false,
            bar_bytes: 0,
            vram_bytes: 0,
            adapter: name,
        }
    }
}

pub fn probe(device: &GpuDevice) -> RebarSnapshot {
    probe_impl(device)
}

fn copy_cstr(dest: &mut [u8], text: &str) {
    let bytes = text.as_bytes();
    let n = bytes.len().min(dest.len().saturating_sub(1));
    dest[..n].copy_from_slice(&bytes[..n]);
}

#[cfg(target_os = "macos")]
fn probe_impl(device: &GpuDevice) -> RebarSnapshot {
    macos_probe(device)
}

#[cfg(not(any(windows, target_os = "macos")))]
fn probe_impl(device: &GpuDevice) -> RebarSnapshot {
    crate::vk_upload::probe(device)
}

#[cfg(target_os = "macos")]
fn macos_probe(device: &GpuDevice) -> RebarSnapshot {
    let info = device.adapter.get_info();
    let mut adapter = [0u8; 128];
    copy_cstr(&mut adapter, &info.name);
    let Some((uma, vram)) = (unsafe {
        device.device.as_hal::<wgpu::hal::api::Metal>().map(|hal| {
            use objc2_metal::MTLDevice;
            let raw = hal.raw_device();
            (raw.hasUnifiedMemory(), raw.recommendedMaxWorkingSetSize())
        })
    }) else {
        return RebarSnapshot::unavailable(&info.name);
    };
    // Intel iGPUs (Iris Plus, UHD, etc.) also report hasUnifiedMemory, but the
    // Shared-texture direct-sample path is for Apple Silicon only.
    let apple = cfg!(target_arch = "aarch64") && uma;
    RebarSnapshot {
        available: apple,
        uma: apple,
        gpu_upload_heaps: false,
        bar_bytes: if apple { vram.max(1) } else { 0 },
        vram_bytes: vram,
        adapter,
    }
}

#[cfg(windows)]
fn probe_impl(device: &GpuDevice) -> RebarSnapshot {
    match device.adapter.get_info().backend {
        wgpu::Backend::Vulkan => crate::vk_upload::probe(device),
        wgpu::Backend::Dx12 => windows_probe(device),
        _ => RebarSnapshot::unavailable(&device.adapter.get_info().name),
    }
}

#[cfg(windows)]
fn windows_probe(device: &GpuDevice) -> RebarSnapshot {
    use windows::Win32::Graphics::Direct3D12::{
        D3D12_FEATURE_ARCHITECTURE1, D3D12_FEATURE_D3D12_OPTIONS16,
        D3D12_FEATURE_DATA_ARCHITECTURE1, D3D12_FEATURE_DATA_D3D12_OPTIONS16,
    };

    let info = device.adapter.get_info();
    let mut adapter = [0u8; 128];
    copy_cstr(&mut adapter, &info.name);

    let Some((gpu_upload, uma)) = (unsafe {
        device.device.as_hal::<wgpu::hal::api::Dx12>().map(|hal| {
            let raw = hal.raw_device();
            let mut opts = D3D12_FEATURE_DATA_D3D12_OPTIONS16::default();
            let gpu_upload = raw
                .CheckFeatureSupport(
                    D3D12_FEATURE_D3D12_OPTIONS16,
                    std::ptr::from_mut(&mut opts).cast(),
                    u32::try_from(std::mem::size_of::<D3D12_FEATURE_DATA_D3D12_OPTIONS16>())
                        .unwrap_or(0),
                )
                .is_ok()
                && opts.GPUUploadHeapSupported.as_bool();
            let mut arch = D3D12_FEATURE_DATA_ARCHITECTURE1::default();
            let uma = raw
                .CheckFeatureSupport(
                    D3D12_FEATURE_ARCHITECTURE1,
                    std::ptr::from_mut(&mut arch).cast(),
                    u32::try_from(std::mem::size_of::<D3D12_FEATURE_DATA_ARCHITECTURE1>())
                        .unwrap_or(0),
                )
                .is_ok()
                && arch.UMA.as_bool();
            (gpu_upload, uma)
        })
    }) else {
        let mut snap = RebarSnapshot::unavailable(&info.name);
        snap.bar_bytes = LEGACY_BAR_BYTES;
        return snap;
    };

    let vram_bytes = dxgi_vram(info.device);
    // Discrete GPU + GPU upload heaps ⇒ the full framebuffer is CPU-visible (ReBAR).
    let available = gpu_upload && !uma;
    let bar_bytes = if gpu_upload {
        vram_bytes.max(1)
    } else if uma {
        vram_bytes
    } else {
        LEGACY_BAR_BYTES
    };

    RebarSnapshot {
        available,
        uma,
        gpu_upload_heaps: gpu_upload,
        bar_bytes,
        vram_bytes,
        adapter,
    }
}

#[cfg(windows)]
fn dxgi_vram(device_id: u32) -> u64 {
    use windows::Win32::Graphics::Dxgi::{CreateDXGIFactory1, IDXGIFactory1};

    let Ok(factory) = (unsafe { CreateDXGIFactory1::<IDXGIFactory1>() }) else {
        return 0;
    };
    let mut i = 0;
    loop {
        let Ok(adapter) = (unsafe { factory.EnumAdapters1(i) }) else {
            break;
        };
        i += 1;
        let Ok(desc) = (unsafe { adapter.GetDesc1() }) else {
            continue;
        };
        let _ = adapter;
        if desc.DeviceId == device_id {
            return desc.DedicatedVideoMemory as u64;
        }
    }
    0
}

/// Process GPU memory on this adapter (dedicated + shared), matching Task Manager.
#[cfg(windows)]
pub fn adapter_usage_bytes(device: &wgpu::Device) -> u64 {
    use std::sync::Mutex;
    use std::time::{Duration, Instant};
    use windows::Win32::Foundation::LUID;
    use windows::Win32::Graphics::Dxgi::{CreateDXGIFactory1, IDXGIAdapter3, IDXGIFactory1};
    use windows::core::Interface;

    struct Cache {
        luid: LUID,
        adapter: IDXGIAdapter3,
        last: Instant,
        usage: u64,
    }

    static CACHE: Mutex<Option<Cache>> = Mutex::new(None);

    let Some(luid) = (unsafe {
        device
            .as_hal::<wgpu::hal::api::Dx12>()
            .map(|hal| hal.raw_device().GetAdapterLuid())
    }) else {
        return 0;
    };

    let mut guard = CACHE.lock().unwrap_or_else(|error| error.into_inner());
    let same = guard.as_ref().is_some_and(|cache| {
        cache.luid.LowPart == luid.LowPart && cache.luid.HighPart == luid.HighPart
    });
    if same {
        if let Some(cache) = guard.as_mut() {
            if cache.last.elapsed() < Duration::from_millis(500) {
                return cache.usage;
            }
            let usage = query_usage(&cache.adapter);
            cache.usage = usage;
            cache.last = Instant::now();
            return usage;
        }
    }

    let Ok(factory) = (unsafe { CreateDXGIFactory1::<IDXGIFactory1>() }) else {
        return 0;
    };
    let mut i = 0;
    loop {
        let Ok(adapter) = (unsafe { factory.EnumAdapters1(i) }) else {
            break;
        };
        i += 1;
        let Ok(desc) = (unsafe { adapter.GetDesc1() }) else {
            continue;
        };
        if desc.AdapterLuid.LowPart != luid.LowPart || desc.AdapterLuid.HighPart != luid.HighPart {
            continue;
        }
        let Ok(adapter3) = adapter.cast::<IDXGIAdapter3>() else {
            continue;
        };
        let usage = query_usage(&adapter3);
        *guard = Some(Cache {
            luid,
            adapter: adapter3,
            last: Instant::now(),
            usage,
        });
        return usage;
    }
    0
}

#[cfg(windows)]
fn query_usage(adapter: &windows::Win32::Graphics::Dxgi::IDXGIAdapter3) -> u64 {
    use windows::Win32::Graphics::Dxgi::{
        DXGI_MEMORY_SEGMENT_GROUP_LOCAL, DXGI_MEMORY_SEGMENT_GROUP_NON_LOCAL,
    };
    let mut local = Default::default();
    let mut shared = Default::default();
    let _ = unsafe { adapter.QueryVideoMemoryInfo(0, DXGI_MEMORY_SEGMENT_GROUP_LOCAL, &mut local) };
    let _ = unsafe {
        adapter.QueryVideoMemoryInfo(0, DXGI_MEMORY_SEGMENT_GROUP_NON_LOCAL, &mut shared)
    };
    local.CurrentUsage.saturating_add(shared.CurrentUsage)
}

#[cfg(not(windows))]
pub fn adapter_usage_bytes(_device: &wgpu::Device) -> u64 {
    0
}

#[cfg(windows)]
type StagingKey = (u32, u32, wgpu::TextureFormat);

/// Compose-side uploader: CPU writes into a GPU_UPLOAD heap buffer, then a buffer→texture copy
/// moves the pixels into the source texture. Buffers are pooled per frame size and only reused
/// once the GPU has finished the copy that reads them, so any number of sources can upload in
/// one frame without overwriting each other.
#[cfg(windows)]
pub struct RebarUploader {
    d3d: windows::Win32::Graphics::Direct3D12::ID3D12Device,
    pool: crate::staging::StagingPool<StagingKey, StagingBuffer>,
    pending: Option<wgpu::CommandEncoder>,
}

#[cfg(windows)]
struct StagingBuffer {
    resource: windows::Win32::Graphics::Direct3D12::ID3D12Resource,
    buffer: wgpu::Buffer,
    row_pitch: u32,
}

#[cfg(windows)]
impl RebarUploader {
    pub fn new(device: &GpuDevice) -> Option<Self> {
        let d3d = unsafe {
            device
                .device
                .as_hal::<wgpu::hal::api::Dx12>()
                .map(|hal| hal.raw_device().clone())
        }?;
        Some(Self {
            d3d,
            pool: crate::staging::StagingPool::new(MAX_STAGING_SLOTS),
            pending: None,
        })
    }

    pub fn upload(
        &mut self,
        device: &GpuDevice,
        dest: &wgpu::Texture,
        data: &[u8],
        row_bytes: u32,
        height: u32,
        tex_width: u32,
        format: wgpu::TextureFormat,
    ) -> Result<(), String> {
        let key = (tex_width.max(1), height.max(1), format);
        let Self { d3d, pool, pending } = self;
        let index = pool.acquire(
            &device.device,
            key,
            || create_staging_buffer(d3d, &device.device, key.0, key.1, format),
            || {
                pending
                    .take()
                    .map(|encoder| device.submit(Some(encoder.finish())))
            },
        )?;
        let slot = pool.slot(key, index).ok_or("staging slot missing")?;
        write_mapped(&slot.resource, data, row_bytes, key.1, slot.row_pitch)?;
        let encoder = pending.get_or_insert_with(|| {
            device
                .device
                .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                    label: Some("rebar upload"),
                })
        });
        encoder.copy_buffer_to_texture(
            wgpu::TexelCopyBufferInfo {
                buffer: &slot.buffer,
                layout: wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(slot.row_pitch),
                    rows_per_image: Some(key.1),
                },
            },
            dest.as_image_copy(),
            wgpu::Extent3d {
                width: key.0,
                height: key.1,
                depth_or_array_layers: 1,
            },
        );
        pool.mark_pending(key, index);
        Ok(())
    }

    pub fn flush(&mut self, device: &GpuDevice) {
        if let Some(encoder) = self.pending.take() {
            let index = device.submit(Some(encoder.finish()));
            self.pool.arm_pending(&index);
        }
        self.pool.end_frame();
    }
}

#[cfg(windows)]
pub struct RebarIngestRing {
    d3d: windows::Win32::Graphics::Direct3D12::ID3D12Device,
    device: wgpu::Device,
    queue: wgpu::Queue,
    slots: Vec<IngestSlot>,
    dead: bool,
}

#[cfg(windows)]
struct IngestSlot {
    staging: StagingBuffer,
    fence: crate::staging::Fence,
    lease: crate::upload::FrameLease,
    dest: wgpu::Texture,
    dest_view: wgpu::TextureView,
    width: u32,
    height: u32,
    format: wgpu::TextureFormat,
}

#[cfg(windows)]
impl RebarIngestRing {
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue) -> Option<Self> {
        let d3d = unsafe {
            device
                .as_hal::<wgpu::hal::api::Dx12>()
                .map(|hal| hal.raw_device().clone())
        }?;
        Some(Self {
            d3d,
            device: device.clone(),
            queue: queue.clone(),
            slots: Vec::new(),
            dead: false,
        })
    }

    pub fn is_live(&self) -> bool {
        !self.dead
    }

    pub fn vram_bytes(&self) -> u64 {
        self.slots
            .iter()
            .map(|slot| crate::upload::texture_bytes(&slot.dest) + slot.staging.buffer.size())
            .sum()
    }

    pub fn upload(
        &mut self,
        data: &[u8],
        stride: usize,
        row_bytes: usize,
        width: u32,
        height: u32,
        packed: bool,
        bgra: bool,
        format: wgpu::TextureFormat,
        pts: i64,
    ) -> Result<crate::upload::GpuVideoFrame, String> {
        if self.dead {
            return Err("rebar ingest disabled".into());
        }
        match self.upload_inner(
            data, stride, row_bytes, width, height, packed, bgra, format, pts,
        ) {
            Ok(frame) => Ok(frame),
            Err(error) => {
                if !crate::staging::is_exhausted(&error) {
                    self.dead = true;
                }
                Err(error)
            }
        }
    }

    fn upload_inner(
        &mut self,
        data: &[u8],
        stride: usize,
        row_bytes: usize,
        width: u32,
        height: u32,
        packed: bool,
        bgra: bool,
        format: wgpu::TextureFormat,
        pts: i64,
    ) -> Result<crate::upload::GpuVideoFrame, String> {
        let tex_w = if packed {
            (width / 2).max(1)
        } else {
            width.max(1)
        };
        let tex_h = height.max(1);
        let slot_i = self.acquire(tex_w, tex_h, format)?;
        let (resource, pitch, buffer, dest, dest_view, lease) = {
            let slot = &self.slots[slot_i];
            (
                slot.staging.resource.clone(),
                slot.staging.row_pitch,
                slot.staging.buffer.clone(),
                slot.dest.clone(),
                slot.dest_view.clone(),
                std::sync::Arc::clone(&slot.lease),
            )
        };
        write_mapped_strided(&resource, data, stride, row_bytes, tex_h, pitch)?;
        let mut encoder = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("eiviz ndi rebar"),
            });
        encoder.copy_buffer_to_texture(
            wgpu::TexelCopyBufferInfo {
                buffer: &buffer,
                layout: wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(pitch),
                    rows_per_image: Some(tex_h),
                },
            },
            dest.as_image_copy(),
            wgpu::Extent3d {
                width: tex_w,
                height: tex_h,
                depth_or_array_layers: 1,
            },
        );
        let index = {
            let _guard = crate::device::lock_gpu_queue();
            self.queue.submit(Some(encoder.finish()))
        };
        self.slots[slot_i].fence.arm(index);
        Ok(crate::upload::GpuVideoFrame {
            pts,
            width,
            height,
            packed,
            bgra,
            texture: dest,
            view: dest_view,
            lease: Some(lease),
        })
    }

    /// A slot is free once its texture is no longer referenced by any frame and the GPU has
    /// finished the copy that reads its staging buffer.
    fn acquire(
        &mut self,
        width: u32,
        height: u32,
        format: wgpu::TextureFormat,
    ) -> Result<usize, String> {
        if self
            .slots
            .iter()
            .any(|slot| slot.width != width || slot.height != height || slot.format != format)
        {
            self.slots.clear();
        }
        let device = &self.device;
        if let Some(index) = self.slots.iter().position(|slot| {
            std::sync::Arc::strong_count(&slot.lease) == 1 && slot.fence.is_idle(device)
        }) {
            return Ok(index);
        }
        if self.slots.len() < MAX_STAGING_SLOTS {
            self.slots.push(create_ingest_slot(
                &self.d3d,
                &self.device,
                width,
                height,
                format,
            )?);
            return Ok(self.slots.len() - 1);
        }
        Err(format!(
            "{}: all {} slots are still in use",
            crate::staging::EXHAUSTED,
            self.slots.len()
        ))
    }
}

#[cfg(windows)]
fn create_ingest_slot(
    d3d: &windows::Win32::Graphics::Direct3D12::ID3D12Device,
    device: &wgpu::Device,
    width: u32,
    height: u32,
    format: wgpu::TextureFormat,
) -> Result<IngestSlot, String> {
    let staging = create_staging_buffer(d3d, device, width, height, format)?;
    let dest = device.create_texture(&wgpu::TextureDescriptor {
        label: Some("eiviz ndi rebar dest"),
        size: wgpu::Extent3d {
            width: width.max(1),
            height: height.max(1),
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: 1,
        dimension: wgpu::TextureDimension::D2,
        format,
        usage: wgpu::TextureUsages::TEXTURE_BINDING
            | wgpu::TextureUsages::COPY_DST
            | wgpu::TextureUsages::COPY_SRC,
        view_formats: &[],
    });
    let dest_view = dest.create_view(&Default::default());
    Ok(IngestSlot {
        staging,
        fence: crate::staging::Fence::default(),
        lease: std::sync::Arc::new(()),
        dest,
        dest_view,
        width,
        height,
        format,
    })
}

/// A GPU_UPLOAD heap buffer sized for one frame, imported into wgpu as a `COPY_SRC` buffer.
/// Row pitch comes from the footprint of the equivalent texture so `copy_buffer_to_texture`
/// sees a layout D3D12 accepts.
#[cfg(windows)]
fn create_staging_buffer(
    d3d: &windows::Win32::Graphics::Direct3D12::ID3D12Device,
    device: &wgpu::Device,
    width: u32,
    height: u32,
    format: wgpu::TextureFormat,
) -> Result<StagingBuffer, String> {
    use windows::Win32::Graphics::Direct3D12::{
        D3D12_HEAP_FLAG_NONE, D3D12_HEAP_PROPERTIES, D3D12_HEAP_TYPE_GPU_UPLOAD,
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT, D3D12_RESOURCE_DESC, D3D12_RESOURCE_DIMENSION_BUFFER,
        D3D12_RESOURCE_DIMENSION_TEXTURE2D, D3D12_RESOURCE_STATE_COMMON,
        D3D12_TEXTURE_LAYOUT_ROW_MAJOR, D3D12_TEXTURE_LAYOUT_UNKNOWN, ID3D12Resource,
    };
    use windows::Win32::Graphics::Dxgi::Common::{
        DXGI_FORMAT_B8G8R8A8_UNORM, DXGI_FORMAT_R8G8B8A8_UNORM, DXGI_SAMPLE_DESC,
    };

    let dxgi = match format {
        wgpu::TextureFormat::Bgra8Unorm => DXGI_FORMAT_B8G8R8A8_UNORM,
        _ => DXGI_FORMAT_R8G8B8A8_UNORM,
    };
    let tex_desc = D3D12_RESOURCE_DESC {
        Dimension: D3D12_RESOURCE_DIMENSION_TEXTURE2D,
        Alignment: 0,
        Width: u64::from(width.max(1)),
        Height: height.max(1),
        DepthOrArraySize: 1,
        MipLevels: 1,
        Format: dxgi,
        SampleDesc: DXGI_SAMPLE_DESC {
            Count: 1,
            Quality: 0,
        },
        Layout: D3D12_TEXTURE_LAYOUT_UNKNOWN,
        Flags: Default::default(),
    };
    let mut layout = D3D12_PLACED_SUBRESOURCE_FOOTPRINT::default();
    let mut total = 0u64;
    unsafe {
        d3d.GetCopyableFootprints(
            &tex_desc,
            0,
            1,
            0,
            Some(std::ptr::from_mut(&mut layout)),
            None,
            None,
            Some(std::ptr::from_mut(&mut total)),
        );
    }
    let row_pitch = layout.Footprint.RowPitch.max(256);
    let bytes = total.max(u64::from(row_pitch) * u64::from(height.max(1)));
    let buf_desc = D3D12_RESOURCE_DESC {
        Dimension: D3D12_RESOURCE_DIMENSION_BUFFER,
        Alignment: 0,
        Width: bytes.max(256),
        Height: 1,
        DepthOrArraySize: 1,
        MipLevels: 1,
        Format: Default::default(),
        SampleDesc: DXGI_SAMPLE_DESC {
            Count: 1,
            Quality: 0,
        },
        Layout: D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
        Flags: Default::default(),
    };
    let heap = D3D12_HEAP_PROPERTIES {
        Type: D3D12_HEAP_TYPE_GPU_UPLOAD,
        ..Default::default()
    };
    let mut resource = None;
    unsafe {
        d3d.CreateCommittedResource::<ID3D12Resource>(
            &heap,
            D3D12_HEAP_FLAG_NONE,
            &buf_desc,
            D3D12_RESOURCE_STATE_COMMON,
            None,
            &mut resource,
        )
        .map_err(|e| format!("GPU upload buffer: {e}"))?;
    }
    let resource = resource.ok_or("GPU upload heap buffer")?;
    let hal = unsafe { wgpu::hal::dx12::Device::buffer_from_raw(resource.clone(), bytes.max(256)) };
    let buffer = unsafe {
        device.create_buffer_from_hal::<wgpu::hal::api::Dx12>(
            hal,
            &wgpu::BufferDescriptor {
                label: Some("eiviz rebar staging"),
                size: bytes.max(256),
                usage: wgpu::BufferUsages::COPY_SRC,
                mapped_at_creation: false,
            },
        )
    };
    Ok(StagingBuffer {
        resource,
        buffer,
        row_pitch,
    })
}

#[cfg(windows)]
fn write_mapped(
    resource: &windows::Win32::Graphics::Direct3D12::ID3D12Resource,
    data: &[u8],
    row_bytes: u32,
    height: u32,
    row_pitch: u32,
) -> Result<(), String> {
    write_mapped_strided(
        resource,
        data,
        row_bytes as usize,
        row_bytes as usize,
        height,
        row_pitch,
    )
}

#[cfg(windows)]
fn write_mapped_strided(
    resource: &windows::Win32::Graphics::Direct3D12::ID3D12Resource,
    data: &[u8],
    stride: usize,
    row_bytes: usize,
    height: u32,
    row_pitch: u32,
) -> Result<(), String> {
    let pitch = row_pitch as usize;
    let row = row_bytes;
    unsafe {
        use windows::Win32::Graphics::Direct3D12::D3D12_RANGE;
        let mut ptr = std::ptr::null_mut();
        let no_read = D3D12_RANGE { Begin: 0, End: 0 };
        resource
            .Map(0, Some(&no_read), Some(std::ptr::from_mut(&mut ptr)))
            .map_err(|e| e.to_string())?;
        if ptr.is_null() {
            resource.Unmap(0, None);
            return Err("GPU upload heap Map returned null".into());
        }
        let dest_bytes = ptr.cast::<u8>();
        if stride == row && row == pitch {
            let n = row.saturating_mul(height as usize).min(data.len());
            if n > 0 {
                std::ptr::copy_nonoverlapping(data.as_ptr(), dest_bytes, n);
            }
        } else {
            for y in 0..height as usize {
                let src = y * stride;
                let dst = y * pitch;
                let n = row.min(data.len().saturating_sub(src)).min(pitch);
                if n > 0 {
                    std::ptr::copy_nonoverlapping(data.as_ptr().add(src), dest_bytes.add(dst), n);
                }
            }
        }
        let written = D3D12_RANGE {
            Begin: 0,
            End: pitch.saturating_mul(height as usize),
        };
        resource.Unmap(0, Some(&written));
    }
    Ok(())
}

#[cfg(target_os = "macos")]
pub struct UmaUploader {
    mtl: objc2::rc::Retained<objc2::runtime::ProtocolObject<dyn objc2_metal::MTLDevice>>,
    device: wgpu::Device,
    rings: std::collections::HashMap<u64, UmaRing>,
}

#[cfg(target_os = "macos")]
struct UmaRing {
    slots: Vec<UmaSlot>,
    next: usize,
}

#[cfg(target_os = "macos")]
struct UmaSlot {
    raw: objc2::rc::Retained<objc2::runtime::ProtocolObject<dyn objc2_metal::MTLTexture>>,
    imported: wgpu::Texture,
    view: wgpu::TextureView,
    width: u32,
    height: u32,
    format: wgpu::TextureFormat,
    lease: crate::upload::FrameLease,
}

#[cfg(target_os = "macos")]
impl UmaUploader {
    pub fn new(device: &GpuDevice) -> Option<Self> {
        Self::from_device(&device.device)
    }

    pub fn from_device(device: &wgpu::Device) -> Option<Self> {
        let mtl = unsafe {
            device
                .as_hal::<wgpu::hal::api::Metal>()
                .map(|hal| hal.raw_device().clone())
        }?;
        Some(Self {
            mtl,
            device: device.clone(),
            rings: std::collections::HashMap::new(),
        })
    }

    pub fn retain(&mut self, needed: &std::collections::HashSet<u64>) {
        self.rings.retain(|id, _| needed.contains(id));
    }

    pub fn clear(&mut self) {
        self.rings.clear();
    }

    pub fn upload_direct(
        &mut self,
        device: &wgpu::Device,
        source_id: u64,
        data: &[u8],
        row_bytes: u32,
        height: u32,
        tex_width: u32,
        format: wgpu::TextureFormat,
    ) -> Result<(wgpu::Texture, wgpu::TextureView, crate::upload::FrameLease), String> {
        self.upload_direct_strided(
            device, source_id, data, row_bytes, row_bytes, height, tex_width, format,
        )
    }

    /// [`Self::upload_direct`] for a source whose rows are padded: `source_stride`
    /// is the distance between rows in `data`, `row_bytes` the bytes a row holds.
    #[allow(clippy::too_many_arguments)]
    fn upload_direct_strided(
        &mut self,
        device: &wgpu::Device,
        source_id: u64,
        data: &[u8],
        row_bytes: u32,
        source_stride: u32,
        height: u32,
        tex_width: u32,
        format: wgpu::TextureFormat,
    ) -> Result<(wgpu::Texture, wgpu::TextureView, crate::upload::FrameLease), String> {
        let (slot_i, lease) = self.ensure_slot(device, source_id, tex_width, height, format)?;
        let raw = self
            .rings
            .get(&source_id)
            .and_then(|ring| ring.slots.get(slot_i))
            .map(|slot| slot.raw.clone())
            .ok_or("uma ring")?;
        write_shared(&raw, data, row_bytes, height, tex_width, source_stride)?;
        let (texture, view) = {
            let slot = self
                .rings
                .get(&source_id)
                .and_then(|ring| ring.slots.get(slot_i))
                .ok_or("uma ring")?;
            (slot.imported.clone(), slot.view.clone())
        };
        if let Some(ring) = self.rings.get_mut(&source_id) {
            ring.next = (slot_i + 1) % ring.slots.len().max(1);
        }
        Ok((texture, view, lease))
    }

    fn ensure_slot(
        &mut self,
        device: &wgpu::Device,
        source_id: u64,
        width: u32,
        height: u32,
        format: wgpu::TextureFormat,
    ) -> Result<(usize, crate::upload::FrameLease), String> {
        let matching = self.rings.get(&source_id).is_some_and(|ring| {
            ring.slots.first().is_some_and(|slot| {
                slot.width == width && slot.height == height && slot.format == format
            })
        });
        if matching {
            let ring = self.rings.get_mut(&source_id).ok_or("uma ring")?;
            let len = ring.slots.len();
            for offset in 0..len {
                let index = (ring.next + offset) % len;
                if std::sync::Arc::strong_count(&ring.slots[index].lease) == 1 {
                    ring.next = (index + 1) % len;
                    return Ok((index, std::sync::Arc::clone(&ring.slots[index].lease)));
                }
            }
            if ring.slots.len() >= UMA_INGEST_MAX_SLOTS {
                return Err("unified-memory ingest ring exhausted".into());
            }
        } else {
            self.rings.remove(&source_id);
        }
        if matching {
            let slot = self.create_slot(device, width, height, format)?;
            let lease = std::sync::Arc::clone(&slot.lease);
            let ring = self.rings.get_mut(&source_id).ok_or("uma ring")?;
            ring.slots.push(slot);
            let index = ring.slots.len() - 1;
            ring.next = 0;
            Ok((index, lease))
        } else {
            let mut ring = UmaRing {
                slots: Vec::new(),
                next: 0,
            };
            while ring.slots.len() < UMA_SLOTS {
                ring.slots
                    .push(self.create_slot(device, width, height, format)?);
            }
            let lease = std::sync::Arc::clone(&ring.slots[0].lease);
            self.rings.insert(source_id, ring);
            Ok((0, lease))
        }
    }

    fn create_slot(
        &self,
        device: &wgpu::Device,
        width: u32,
        height: u32,
        format: wgpu::TextureFormat,
    ) -> Result<UmaSlot, String> {
        use objc2_metal::{
            MTLDevice, MTLPixelFormat, MTLStorageMode, MTLTextureDescriptor, MTLTextureType,
            MTLTextureUsage,
        };

        let pixel = match format {
            wgpu::TextureFormat::Bgra8Unorm => MTLPixelFormat::BGRA8Unorm,
            _ => MTLPixelFormat::RGBA8Unorm,
        };
        let desc = unsafe {
            MTLTextureDescriptor::texture2DDescriptorWithPixelFormat_width_height_mipmapped(
                pixel,
                width.max(1) as _,
                height.max(1) as _,
                false,
            )
        };
        desc.setStorageMode(MTLStorageMode::Shared);
        desc.setUsage(MTLTextureUsage::ShaderRead);
        let raw = self
            .mtl
            .newTextureWithDescriptor(&desc)
            .ok_or("unified-memory texture")?;
        let extent = wgpu::Extent3d {
            width: width.max(1),
            height: height.max(1),
            depth_or_array_layers: 1,
        };
        let hal = unsafe {
            wgpu::hal::metal::Device::texture_from_raw(
                raw.clone(),
                format,
                MTLTextureType::Type2D,
                1,
                1,
                wgpu::hal::CopyExtent {
                    width: extent.width,
                    height: extent.height,
                    depth: 1,
                },
                None,
            )
        };
        let imported = unsafe {
            device.create_texture_from_hal::<wgpu::hal::api::Metal>(
                hal,
                &wgpu::TextureDescriptor {
                    label: Some("eiviz uma shared"),
                    size: extent,
                    mip_level_count: 1,
                    sample_count: 1,
                    dimension: wgpu::TextureDimension::D2,
                    format,
                    usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_SRC,
                    view_formats: &[],
                },
                wgpu::TextureUses::RESOURCE | wgpu::TextureUses::COPY_SRC,
            )
        };
        let view = imported.create_view(&Default::default());
        Ok(UmaSlot {
            raw,
            imported,
            view,
            width,
            height,
            format,
            lease: std::sync::Arc::new(()),
        })
    }

    pub fn vram_bytes(&self) -> u64 {
        self.rings
            .values()
            .flat_map(|ring| ring.slots.iter())
            .map(|slot| crate::upload::texture_bytes(&slot.imported))
            .sum()
    }

    pub fn upload_ingest(
        &mut self,
        data: &[u8],
        stride: usize,
        row_bytes: usize,
        width: u32,
        height: u32,
        packed: bool,
        bgra: bool,
        format: wgpu::TextureFormat,
        pts: i64,
    ) -> Result<crate::upload::GpuVideoFrame, String> {
        let tex_width = if packed {
            (width / 2).max(1)
        } else {
            width.max(1)
        };
        let device = self.device.clone();
        // NDI may hand us a padded line stride. replaceRegion takes the *source*
        // pitch, so the stride belongs there; using the packed row size would skew
        // every row by the padding.
        let (texture, view, lease) = self.upload_direct_strided(
            &device,
            0,
            data,
            row_bytes as u32,
            stride as u32,
            height,
            tex_width,
            format,
        )?;
        Ok(crate::upload::GpuVideoFrame {
            pts,
            width,
            height,
            packed,
            bgra,
            texture,
            view,
            lease: Some(lease),
        })
    }
}

#[cfg(target_os = "macos")]
fn write_shared(
    texture: &objc2::runtime::ProtocolObject<dyn objc2_metal::MTLTexture>,
    data: &[u8],
    row_bytes: u32,
    height: u32,
    tex_width: u32,
    source_stride: u32,
) -> Result<(), String> {
    use objc2_metal::{MTLOrigin, MTLRegion, MTLSize, MTLTexture};

    let Some(ptr) = std::ptr::NonNull::new(data.as_ptr() as *mut std::ffi::c_void) else {
        return Err("empty uma upload".into());
    };
    let region = MTLRegion {
        origin: MTLOrigin { x: 0, y: 0, z: 0 },
        size: MTLSize {
            width: tex_width.max(1) as _,
            height: height.max(1) as _,
            depth: 1,
        },
    };
    unsafe {
        let pitch = source_stride.max(row_bytes);
        texture.replaceRegion_mipmapLevel_withBytes_bytesPerRow(region, 0, ptr, pitch as _);
    }
    Ok(())
}

/// Compose / NDI mouth for DX12 ReBAR, Metal UMA, and Vulkan host-visible.
pub enum FrameUploader {
    #[cfg(windows)]
    Rebar(RebarUploader),
    #[cfg(target_os = "macos")]
    Uma(UmaUploader),
    #[cfg(any(windows, target_os = "linux"))]
    Vulkan(crate::vk_upload::VulkanUploader),
}

impl FrameUploader {
    pub fn new(device: &GpuDevice) -> Option<Self> {
        match device.adapter.get_info().backend {
            #[cfg(windows)]
            wgpu::Backend::Dx12 => RebarUploader::new(device).map(Self::Rebar),
            #[cfg(target_os = "macos")]
            wgpu::Backend::Metal => UmaUploader::new(device).map(Self::Uma),
            #[cfg(any(windows, target_os = "linux"))]
            wgpu::Backend::Vulkan => {
                crate::vk_upload::VulkanUploader::new(device).map(Self::Vulkan)
            }
            _ => None,
        }
    }

    /// True when the backend has no staged copy path and the plain `queue.write_texture`
    /// is its designed upload route (Metal unified memory).
    pub fn uses_queue_write(&self) -> bool {
        match self {
            #[cfg(target_os = "macos")]
            Self::Uma(_) => true,
            #[allow(unreachable_patterns)]
            _ => false,
        }
    }

    pub fn upload(
        &mut self,
        device: &GpuDevice,
        dest: &wgpu::Texture,
        data: &[u8],
        row_bytes: u32,
        height: u32,
        tex_width: u32,
        format: wgpu::TextureFormat,
    ) -> Result<(), String> {
        match self {
            #[cfg(windows)]
            Self::Rebar(uploader) => {
                uploader.upload(device, dest, data, row_bytes, height, tex_width, format)
            }
            #[cfg(target_os = "macos")]
            Self::Uma(_) => Err("uma uploads through queue.write_texture".into()),
            #[cfg(any(windows, target_os = "linux"))]
            Self::Vulkan(uploader) => {
                uploader.upload(device, dest, data, row_bytes, height, tex_width, format)
            }
        }
    }

    pub fn flush(&mut self, device: &GpuDevice) {
        match self {
            #[cfg(windows)]
            Self::Rebar(uploader) => uploader.flush(device),
            #[cfg(target_os = "macos")]
            Self::Uma(_) => {}
            #[cfg(any(windows, target_os = "linux"))]
            Self::Vulkan(uploader) => uploader.flush(device),
        }
    }

    pub fn retain_direct(&mut self, needed: &std::collections::HashSet<u64>, direct: bool) {
        #[cfg(target_os = "macos")]
        if let Self::Uma(uploader) = self {
            if direct {
                uploader.retain(needed);
            } else {
                uploader.clear();
            }
        }
        #[cfg(not(target_os = "macos"))]
        let _ = (needed, direct);
    }

    pub fn upload_direct(
        &mut self,
        device: &GpuDevice,
        source_id: u64,
        data: &[u8],
        row_bytes: u32,
        height: u32,
        tex_width: u32,
        format: wgpu::TextureFormat,
    ) -> Option<Result<(wgpu::Texture, wgpu::TextureView, crate::upload::FrameLease), String>> {
        #[cfg(target_os = "macos")]
        if let Self::Uma(uploader) = self {
            return Some(uploader.upload_direct(
                &device.device,
                source_id,
                data,
                row_bytes,
                height,
                tex_width,
                format,
            ));
        }
        #[cfg(not(target_os = "macos"))]
        let _ = (
            device, source_id, data, row_bytes, height, tex_width, format,
        );
        None
    }
}

/// NDI ingest-thread host-visible ring. DX12 ReBAR, Metal UMA, or Vulkan.
#[cfg(any(windows, target_os = "macos"))]
pub enum FrameIngestRing {
    #[cfg(windows)]
    Rebar(RebarIngestRing),
    #[cfg(windows)]
    Vulkan(crate::vk_upload::VulkanIngestRing),
    #[cfg(target_os = "macos")]
    Uma(UmaUploader),
}

#[cfg(any(windows, target_os = "macos"))]
impl FrameIngestRing {
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue) -> Option<Self> {
        #[cfg(windows)]
        {
            if let Some(ring) = RebarIngestRing::new(device, queue) {
                return Some(Self::Rebar(ring));
            }
            if let Some(ring) = crate::vk_upload::VulkanIngestRing::new(device, queue) {
                return Some(Self::Vulkan(ring));
            }
        }
        #[cfg(target_os = "macos")]
        {
            let _ = queue;
            return UmaUploader::from_device(device).map(Self::Uma);
        }
        #[cfg(windows)]
        {
            None
        }
    }

    pub fn is_live(&self) -> bool {
        match self {
            #[cfg(windows)]
            Self::Rebar(ring) => ring.is_live(),
            #[cfg(windows)]
            Self::Vulkan(ring) => ring.is_live(),
            #[cfg(target_os = "macos")]
            Self::Uma(_) => true,
        }
    }

    pub fn vram_bytes(&self) -> u64 {
        match self {
            #[cfg(windows)]
            Self::Rebar(ring) => ring.vram_bytes(),
            #[cfg(windows)]
            Self::Vulkan(ring) => ring.vram_bytes(),
            #[cfg(target_os = "macos")]
            Self::Uma(ring) => ring.vram_bytes(),
        }
    }

    pub fn upload(
        &mut self,
        data: &[u8],
        stride: usize,
        row_bytes: usize,
        width: u32,
        height: u32,
        packed: bool,
        bgra: bool,
        format: wgpu::TextureFormat,
        pts: i64,
    ) -> Result<crate::upload::GpuVideoFrame, String> {
        match self {
            #[cfg(windows)]
            Self::Rebar(ring) => ring.upload(
                data, stride, row_bytes, width, height, packed, bgra, format, pts,
            ),
            #[cfg(windows)]
            Self::Vulkan(ring) => ring.upload(
                data, stride, row_bytes, width, height, packed, bgra, format, pts,
            ),
            #[cfg(target_os = "macos")]
            Self::Uma(ring) => ring.upload_ingest(
                data, stride, row_bytes, width, height, packed, bgra, format, pts,
            ),
        }
    }
}

#[cfg(all(test, target_os = "macos"))]
mod tests {
    use super::*;
    use crate::device::{BackendRequest, GpuDevice};

    #[test]
    fn uma_ingest_honours_a_padded_line_stride() {
        use objc2_metal::{MTLOrigin, MTLRegion, MTLSize, MTLTexture};
        let gpu = GpuDevice::with_backend(BackendRequest::Metal).expect("Metal device");
        let mut uploader = UmaUploader::from_device(&gpu.device).expect("UMA uploader");
        let width = 8u32;
        let height = 4u32;
        let row_bytes = width as usize * 4;
        // A sender is allowed to pad its rows; replaceRegion takes the source pitch,
        // so a padded source must not be read as if it were packed.
        let stride = row_bytes + 12;
        let mut data = vec![0xA5u8; stride * height as usize];
        for y in 0..height as usize {
            for x in 0..row_bytes {
                data[y * stride + x] = (y * 32 + x) as u8;
            }
        }
        uploader
            .upload_ingest(
                &data,
                stride,
                row_bytes,
                width,
                height,
                false,
                true,
                wgpu::TextureFormat::Bgra8Unorm,
                0,
            )
            .expect("padded upload");
        let raw = uploader
            .rings
            .get(&0)
            .and_then(|ring| ring.slots.first())
            .map(|slot| slot.raw.clone())
            .expect("slot");
        let mut out = vec![0u8; row_bytes * height as usize];
        let region = MTLRegion {
            origin: MTLOrigin { x: 0, y: 0, z: 0 },
            size: MTLSize {
                width: width as usize,
                height: height as usize,
                depth: 1,
            },
        };
        unsafe {
            let bytes = std::ptr::NonNull::new(out.as_mut_ptr().cast::<std::ffi::c_void>())
                .expect("output buffer");
            raw.getBytes_bytesPerRow_fromRegion_mipmapLevel(bytes, row_bytes, region, 0);
        }
        for y in 0..height as usize {
            assert_eq!(
                &out[y * row_bytes..(y + 1) * row_bytes],
                &data[y * stride..y * stride + row_bytes],
                "row {y} was read without the source stride"
            );
        }
    }

    #[test]
    fn uma_ingest_ring_grows_only_while_frames_are_held() {
        let gpu = GpuDevice::with_backend(BackendRequest::Metal).expect("Metal device");
        let mut ring = FrameIngestRing::new(&gpu.device, &gpu.queue).expect("UMA ingest ring");
        assert!(ring.is_live());
        let data = vec![0x40u8; 128 * 128 * 4];
        let upload = |ring: &mut FrameIngestRing| {
            ring.upload(
                &data,
                128 * 4,
                128 * 4,
                128,
                128,
                false,
                true,
                wgpu::TextureFormat::Bgra8Unorm,
                0,
            )
        };
        let mut held = Vec::new();
        for index in 0..UMA_INGEST_MAX_SLOTS {
            held.push(upload(&mut ring).unwrap_or_else(|error| {
                panic!("upload {index} failed: {error}");
            }));
        }
        assert!(
            upload(&mut ring).is_err(),
            "the ring must refuse to overwrite a frame still in use"
        );
        drop(held);
        upload(&mut ring).expect("a released slot is reusable");
    }
}
