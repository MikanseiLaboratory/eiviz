use crate::guard::LockExt;
use std::sync::{Arc, Mutex};

use windows::Win32::Foundation::CloseHandle;
use windows::Win32::Graphics::Direct3D::{
    D3D_FEATURE_LEVEL, D3D_FEATURE_LEVEL_11_0, D3D_FEATURE_LEVEL_11_1,
};
use windows::Win32::Graphics::Direct3D11::{
    D3D11_BIND_RENDER_TARGET, D3D11_BIND_SHADER_RESOURCE, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
    D3D11_CREATE_DEVICE_VIDEO_SUPPORT, D3D11_RESOURCE_MISC_SHARED,
    D3D11_RESOURCE_MISC_SHARED_NTHANDLE, D3D11_TEXTURE2D_DESC, D3D11_USAGE_DEFAULT, ID3D11Device,
    ID3D11DeviceContext, ID3D11Multithread, ID3D11Resource, ID3D11Texture2D,
};
use windows::Win32::Graphics::Direct3D11on12::{D3D11On12CreateDevice, ID3D11On12Device2};
use windows::Win32::Graphics::Direct3D12::{
    D3D12_COMMAND_LIST_TYPE_DIRECT, D3D12_COMMAND_QUEUE_DESC, ID3D12CommandQueue, ID3D12Device,
    ID3D12Resource,
};
use windows::Win32::Graphics::Dxgi::Common::{
    DXGI_FORMAT_B8G8R8A8_UNORM, DXGI_FORMAT_B8G8R8A8_UNORM_SRGB, DXGI_FORMAT_NV12,
    DXGI_FORMAT_R8G8B8A8_UNORM,
};
use windows::Win32::Graphics::Dxgi::{
    DXGI_SHARED_RESOURCE_READ, DXGI_SHARED_RESOURCE_WRITE, IDXGIResource1,
};
use windows::Win32::Media::MediaFoundation::{
    IMFDXGIBuffer, IMFDXGIDeviceManager, IMFSample, MFCreateDXGIDeviceManager,
};
use windows::core::{IUnknown, Interface, PCWSTR};

use crate::convert::Nv12Converter;
use crate::device::GpuDevice;

pub struct DxgiVideo {
    context: Mutex<ID3D11DeviceContext>,
    on12: ID3D11On12Device2,
    queue_wgpu: ID3D12CommandQueue,
    device12: ID3D12Device,
    pub manager: IMFDXGIDeviceManager,
}

/// COM video objects: D3D11 multithread protection is on, and the DXGI device
/// manager is the MF-supported way to share the decoder device across threads.
unsafe impl Send for DxgiVideo {}
unsafe impl Sync for DxgiVideo {}

#[derive(Clone)]
pub struct GpuVideoContext {
    pub device: wgpu::Device,
    pub queue: wgpu::Queue,
    pub dxgi: Arc<DxgiVideo>,
    pub convert: Arc<Nv12Converter>,
}

impl GpuVideoContext {
    pub fn new(gpu: &GpuDevice) -> Result<Self, String> {
        let dxgi = DxgiVideo::new(&gpu.device)?;
        let convert = Nv12Converter::new(&gpu.device);
        Ok(Self {
            device: gpu.device.clone(),
            queue: gpu.queue.clone(),
            dxgi: Arc::new(dxgi),
            convert: Arc::new(convert),
        })
    }
}

struct ReturnGuard<'a> {
    on12: &'a ID3D11On12Device2,
    resource: ID3D11Resource,
}

impl Drop for ReturnGuard<'_> {
    fn drop(&mut self) {
        unsafe {
            let _ = self.on12.ReturnUnderlyingResource(
                &self.resource,
                0,
                std::ptr::null(),
                std::ptr::null(),
            );
        }
    }
}

impl DxgiVideo {
    pub fn new(device: &wgpu::Device) -> Result<Self, String> {
        let (device12, queue_wgpu) = unsafe {
            let hal = device
                .as_hal::<wgpu::hal::api::Dx12>()
                .ok_or("DX12 device is required")?;
            (hal.raw_device().clone(), hal.raw_queue().clone())
        };
        let queue_11on12: ID3D12CommandQueue = unsafe {
            device12
                .CreateCommandQueue(&D3D12_COMMAND_QUEUE_DESC {
                    Type: D3D12_COMMAND_LIST_TYPE_DIRECT,
                    ..Default::default()
                })
                .map_err(|e| e.to_string())?
        };
        let flags_video = (D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT).0;
        let flags_basic = D3D11_CREATE_DEVICE_BGRA_SUPPORT.0;
        let levels = [D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0];
        let queue_unknown: IUnknown = queue_11on12.cast().map_err(|e| e.to_string())?;
        let queues = [Some(queue_unknown)];
        let mut d3d11 = None;
        let mut context = None;
        let mut chosen = D3D_FEATURE_LEVEL::default();
        // WARP / VMs (GitHub-hosted runners) reject VIDEO_SUPPORT (DXGI_ERROR_UNSUPPORTED).
        // Compose and OMT still work without DXVA; file/UVC GPU import can fall back to CPU.
        unsafe {
            if let Err(error) = D3D11On12CreateDevice(
                &device12,
                flags_video,
                Some(&levels),
                Some(&queues),
                0,
                Some(&mut d3d11),
                Some(&mut context),
                Some(&mut chosen),
            ) {
                eprintln!("eiviz dxgi video: {error}; retrying without video support");
                d3d11 = None;
                context = None;
                chosen = D3D_FEATURE_LEVEL::default();
                D3D11On12CreateDevice(
                    &device12,
                    flags_basic,
                    Some(&levels),
                    Some(&queues),
                    0,
                    Some(&mut d3d11),
                    Some(&mut context),
                    Some(&mut chosen),
                )
                .map_err(|e| e.to_string())?;
            }
        }
        let d3d11 = d3d11.ok_or("D3D11On12 device")?;
        let context = context.ok_or("D3D11On12 context")?;
        if let Ok(mt) = d3d11.cast::<ID3D11Multithread>() {
            unsafe {
                let _ = mt.SetMultithreadProtected(true);
            }
        }
        let on12: ID3D11On12Device2 = d3d11.cast().map_err(|e| e.to_string())?;
        let mut token = 0u32;
        let mut manager = None;
        unsafe {
            MFCreateDXGIDeviceManager(&mut token, &mut manager).map_err(|e| e.to_string())?;
        }
        let manager = manager.ok_or("DXGI device manager")?;
        unsafe {
            manager
                .ResetDevice(&d3d11, token)
                .map_err(|e| e.to_string())?;
        }
        Ok(Self {
            context: Mutex::new(context),
            on12,
            queue_wgpu,
            device12,
            manager,
        })
    }

    /// Imports a decoded D3D11 sample. `visible` is the display size reported by Media
    /// Foundation; the decoder surface itself is usually padded to the codec's block size.
    pub fn import_sample(
        &self,
        gpu: &GpuVideoContext,
        ring: &mut crate::convert::VideoGpuRing,
        sample: &IMFSample,
        pts: i64,
        visible: (u32, u32),
    ) -> Result<crate::upload::GpuVideoFrame, String> {
        unsafe {
            let buffer = sample.GetBufferByIndex(0).map_err(|e| e.to_string())?;
            let dxgi: IMFDXGIBuffer = buffer
                .cast()
                .map_err(|_| "sample is not a DXGI buffer".to_string())?;
            let mut raw = std::ptr::null_mut();
            dxgi.GetResource(&ID3D11Texture2D::IID, &mut raw)
                .map_err(|e| e.to_string())?;
            let tex11 = ID3D11Texture2D::from_raw(raw);
            let mut desc = D3D11_TEXTURE2D_DESC::default();
            tex11.GetDesc(&mut desc);
            if !matches!(
                desc.Format,
                DXGI_FORMAT_NV12
                    | DXGI_FORMAT_B8G8R8A8_UNORM
                    | DXGI_FORMAT_B8G8R8A8_UNORM_SRGB
                    | DXGI_FORMAT_R8G8B8A8_UNORM
            ) {
                return Err(format!("unsupported DXGI format {}", desc.Format.0));
            }
            // The decoder may hand out one slice of a texture array. Only slice 0 of a
            // single-slice texture can be wrapped for wgpu, so anything else is refused
            // instead of showing the wrong picture.
            let subresource = dxgi.GetSubresourceIndex().map_err(|e| e.to_string())?;
            if desc.ArraySize > 1 || subresource != 0 {
                return Err(format!(
                    "decoder output is slice {subresource} of a {}-slice texture array, which the GPU video path cannot import",
                    desc.ArraySize
                ));
            }
            let width = visible.0.min(desc.Width);
            let height = visible.1.min(desc.Height);
            if width == 0 || height == 0 {
                return Err("decoded frame has no visible area".into());
            }
            {
                let ctx = self.context.lock_or_recover();
                ctx.Flush();
            }
            let resource11 = tex11.cast::<ID3D11Resource>().map_err(|e| e.to_string())?;
            self.on12
                .ReleaseWrappedResources(&[Some(resource11.clone())]);
            let (resource12, wrapped) = self.unwrap_or_share(&tex11)?;
            // The underlying resource must go back to D3D11 on every exit path, otherwise the
            // decoder can never reuse the surface.
            let _return_guard = wrapped.then(|| ReturnGuard {
                on12: &self.on12,
                resource: resource11,
            });
            let coded = (desc.Width, desc.Height);
            match desc.Format {
                DXGI_FORMAT_NV12 => gpu.convert.convert_nv12(
                    &gpu.device,
                    &gpu.queue,
                    ring,
                    resource12,
                    coded,
                    width,
                    height,
                    pts,
                ),
                _ => gpu.convert.copy_bgra(
                    &gpu.device,
                    &gpu.queue,
                    ring,
                    resource12,
                    width,
                    height,
                    pts,
                    desc.Format == DXGI_FORMAT_R8G8B8A8_UNORM,
                ),
            }
        }
    }

    fn unwrap_or_share(&self, tex11: &ID3D11Texture2D) -> Result<(ID3D12Resource, bool), String> {
        unsafe {
            if let Ok(resource) = self
                .on12
                .UnwrapUnderlyingResource::<_, _, ID3D12Resource>(tex11, &self.queue_wgpu)
            {
                return Ok((resource, true));
            }
            let dxgi: IDXGIResource1 = tex11.cast().map_err(|e| e.to_string())?;
            let access = DXGI_SHARED_RESOURCE_READ.0 | DXGI_SHARED_RESOURCE_WRITE.0;
            let handle = dxgi
                .CreateSharedHandle(None, access, windows::core::PCWSTR::null())
                .map_err(|e| e.to_string())?;
            let mut resource = None;
            let opened = self
                .device12
                .OpenSharedHandle::<ID3D12Resource>(handle, &mut resource);
            let _ = CloseHandle(handle);
            opened.map_err(|e| e.to_string())?;
            Ok((
                resource.ok_or_else(|| "OpenSharedHandle returned no resource".to_string())?,
                false,
            ))
        }
    }

    /// Creates a BGRA texture on a capture D3D11 device and opens the same
    /// allocation on the wgpu D3D12 device.
    ///
    /// `SHARED` and `SHARED_NTHANDLE` produce an NT handle that D3D12 can open.
    /// The capture thread finishes each GPU copy before the wgpu copy starts,
    /// so no keyed mutex is needed.
    pub fn create_shared_bgra(
        &self,
        device: &ID3D11Device,
        width: u32,
        height: u32,
    ) -> Result<(ID3D11Texture2D, ID3D12Resource), String> {
        let desc = D3D11_TEXTURE2D_DESC {
            Width: width.max(2),
            Height: height.max(2),
            MipLevels: 1,
            ArraySize: 1,
            Format: DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc: windows::Win32::Graphics::Dxgi::Common::DXGI_SAMPLE_DESC {
                Count: 1,
                Quality: 0,
            },
            Usage: D3D11_USAGE_DEFAULT,
            BindFlags: (D3D11_BIND_RENDER_TARGET.0 | D3D11_BIND_SHADER_RESOURCE.0) as u32,
            CPUAccessFlags: 0,
            MiscFlags: (D3D11_RESOURCE_MISC_SHARED.0 | D3D11_RESOURCE_MISC_SHARED_NTHANDLE.0)
                as u32,
        };
        let mut texture = None;
        unsafe {
            device
                .CreateTexture2D(&desc, None, Some(&mut texture))
                .map_err(|e| format!("create shared BGRA texture: {e}"))?;
        }
        let texture = texture.ok_or_else(|| "CreateTexture2D returned no texture".to_string())?;
        let resource1: IDXGIResource1 = texture
            .cast()
            .map_err(|e| format!("query shared texture resource: {e}"))?;
        let access = DXGI_SHARED_RESOURCE_READ.0 | DXGI_SHARED_RESOURCE_WRITE.0;
        let handle = unsafe { resource1.CreateSharedHandle(None, access, PCWSTR::null()) }
            .map_err(|e| format!("create shared texture handle: {e}"))?;
        let mut resource12 = None;
        let opened = unsafe {
            self.device12
                .OpenSharedHandle::<ID3D12Resource>(handle, &mut resource12)
        };
        unsafe {
            let _ = CloseHandle(handle);
        }
        opened.map_err(|e| format!("open shared texture on D3D12: {e}"))?;
        Ok((
            texture,
            resource12.ok_or_else(|| "OpenSharedHandle returned no resource".to_string())?,
        ))
    }

    /// Copies a shared BGRA texture that a capture device filled into the ring.
    ///
    /// The producer waits for its own GPU copy before this runs and this copy
    /// completes before it returns, so the two devices never use the allocation
    /// at the same time. That serialization is what the keyed mutex would
    /// otherwise provide; an NT handle alone is enough.
    pub fn import_shared_bgra(
        &self,
        gpu: &GpuVideoContext,
        ring: &mut crate::convert::VideoGpuRing,
        resource: &ID3D12Resource,
        width: u32,
        height: u32,
        pts: i64,
    ) -> Result<crate::upload::GpuVideoFrame, String> {
        if width == 0 || height == 0 {
            return Err("captured frame has no visible area".into());
        }
        gpu.convert.copy_bgra(
            &gpu.device,
            &gpu.queue,
            ring,
            resource.clone(),
            width,
            height,
            pts,
            false,
        )
    }
}
