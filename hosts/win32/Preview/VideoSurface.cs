using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Preview;

/// <summary>
/// A preview of one mixer output, monitor source or multiview. The public surface is the
/// same as the WPF host's <c>SwapchainHost</c>, so the layout code did not change when the
/// implementation moved from <c>HwndHost</c> to a SwapChainPanel.
///
/// Both backends share everything below: attach/detach, retargeting, physical sizing, the
/// present budget and error reporting. They differ only in the <see cref="IVideoTarget"/>
/// they build.
/// </summary>
public sealed class VideoSurface : UserControl
{
    private IVideoTarget? _target;
    private SwapChainPanel? _panel;
    private Window? _window;
    private bool _attached;
    private bool _applying;
    private bool _loggedAttachFailure;
    private string _lastAttachError = "";
    private uint _sizedWidth;
    private uint _sizedHeight;
    private ulong _unitId = 1;

    public VideoSurface()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        UseLayoutRounding = true;
        // Video owns its pixels: the letterbox must stay black, never Mica.
        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));
        SizeChanged += (_, _) => SyncNative();
        Loaded += (_, _) => DispatcherQueue.TryEnqueue(SyncNative);
        Unloaded += (_, _) => ReleaseNative();
    }

    public ulong UnitId
    {
        get => _unitId;
        set => _unitId = value;
    }

    public uint OutputKind { get; set; } = MixerNative.OutputProgram;
    public ulong MonitorId { get; set; }
    public ulong SourceId { get; set; }
    public bool IsMonitor { get; set; }
    public bool AutoAttach { get; set; } = true;
    public uint PresentInterval { get; set; } = 1;

    /// <summary>
    /// The window this surface lives in. The child HWND is parented to it, so it has to be
    /// set from the window's code-behind before the surface first loads.
    /// </summary>
    public Window? OwnerWindow
    {
        get => _window;
        set => _window = value;
    }

    public event EventHandler? SurfaceClicked;
    public event EventHandler? SurfaceDoubleClicked;

    /// <summary>
    /// A click with where it landed, as fractions of the surface. A composed view holds
    /// several pictures, so a click has to say which one was meant.
    /// </summary>
    public event EventHandler<(double X, double Y)>? SurfaceClickedAt;

    public bool HasUnit(ulong unitId, uint kind) =>
        _attached && !IsMonitor && UnitId == unitId && OutputKind == kind;

    public void RetargetUnit(ulong unitId, uint kind)
    {
        if (HasUnit(unitId, kind))
            return;
        ReleaseNative();
        IsMonitor = false;
        UnitId = unitId;
        OutputKind = kind;
        ApplySize(forceAttach: true);
    }

    public bool HasMonitor(ulong monitorId, ulong sourceId) =>
        _attached && IsMonitor && MonitorId == monitorId && SourceId == sourceId;

    public void RetargetMonitor(ulong monitorId, ulong sourceId)
    {
        if (HasMonitor(monitorId, sourceId))
            return;
        ReleaseNative();
        IsMonitor = true;
        MonitorId = monitorId;
        SourceId = sourceId;
        ApplySize(forceAttach: true);
    }

    public void UpdateMonitorSource(ulong sourceId)
    {
        SourceId = sourceId;
        if (_attached && IsMonitor)
            MixerNative.ThrowIfFailed(MixerNative.SetMonitorSource(MonitorId, sourceId), "Update monitor source");
    }

    public void RefreshSize() => ApplySize(forceAttach: false);

    public void ApplyPresentInterval()
    {
        if (!IsMonitor || MonitorId == 0)
            return;
        MixerNative.SetMonitorPresentInterval(MonitorId, Math.Clamp(PresentInterval, 1u, 8u));
    }

    public void ReleaseNative()
    {
        if (!_attached)
            return;
        try
        {
            var code = IsMonitor
                ? MixerNative.DetachMonitor(MonitorId)
                : MixerNative.DetachNative(UnitId, OutputKind, _target!.NativeKind, _target.Handle);
            // Teardown reaches here from Window.Closed and Unloaded: a surface the mixer never
            // attached (or one whose mixer is already going away) must not throw, or the
            // exception takes the process down while the window closes.
            if (code != 0)
            {
                // Name the surface and the code: a bare number in the log does not say
                // which tile failed or whether it was the mixer or the window that went.
                HostLog.Write(
                    "WARN",
                    IsMonitor
                        ? $"detach monitor failed: monitor={MonitorId:x} code={code}"
                        : $"detach surface failed: unit={UnitId:x} kind={OutputKind} code={code}");
            }
        }
        catch (Exception ex)
        {
            HostLog.WriteException(ex);
        }
        finally
        {
            _attached = false;
            _sizedWidth = 0;
            _sizedHeight = 0;
        }
    }

    private void SyncNative()
    {
        if (_applying)
            return;
        _applying = true;
        try
        {
            ApplySize(forceAttach: false);
        }
        finally
        {
            _applying = false;
        }
    }

    private void ApplySize(bool forceAttach)
    {
        if (ActualWidth < 8 || ActualHeight < 8)
            return;
        EnsureTarget();
        if (_target is null)
            return;
        var (width, height) = PixelSize();
        if (!_attached)
        {
            if (!forceAttach && !AutoAttach)
                return;
            try
            {
                if (IsMonitor)
                {
                    if (MonitorId == 0 || SourceId == 0)
                    {
                        return;
                    }
                    MixerNative.ThrowIfFailed(
                        MixerNative.AttachMonitorNative(MonitorId, SourceId, _target.NativeKind, _target.Handle, width, height),
                        "Attach source monitor");
                    ApplyPresentInterval();
                }
                else
                {
                    MixerNative.ThrowIfFailed(
                        MixerNative.AttachNative(UnitId, OutputKind, _target.NativeKind, _target.Handle, width, height),
                        "Attach preview surface");
                }
                _attached = true;
                _loggedAttachFailure = false;
                _lastAttachError = "";
                _sizedWidth = width;
                _sizedHeight = height;
                _target.Arrange(width, height);
            }
            catch (Exception ex)
            {
                if (!_loggedAttachFailure || ex.Message != _lastAttachError)
                {
                    _loggedAttachFailure = true;
                    _lastAttachError = ex.Message;
                    HostLog.WriteException(ex);
                }
            }
            return;
        }

        if (!forceAttach && width == _sizedWidth && height == _sizedHeight)
        {
            // The HWND path still has to follow the layout when it moves without resizing.
            _target.Arrange(width, height);
            return;
        }
        _sizedWidth = width;
        _sizedHeight = height;
        _target.Arrange(width, height);
        if (IsMonitor)
            MixerNative.ResizeMonitor(MonitorId, width, height);
        else
            MixerNative.ResizeNative(UnitId, OutputKind, _target.NativeKind, _target.Handle, width, height);
    }

    private void EnsureTarget()
    {
        if (_target is not null)
            return;
        if (SurfacePolicy.NativeKind() == MixerNative.NativeDx12SwapChainPanel)
        {
            // DX12: the panel is the XAML element, so the layout already placed it.
            _panel = new SwapChainPanel();
            Content = _panel;
            var target = new CompositionVideoTarget(_panel);
            target.PrepareHandle();
            _target = target;
        }
        else
        {
            // Vulkan keeps the child HWND the WPF host used. OwnerWindow must be set by
            // the host window before the first attach.
            if (_window is null)
                throw new InvalidOperationException("VideoSurface.OwnerWindow must be set before the surface attaches");
            Content = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
            _target = new HwndVideoTarget(this, _window);
        }
        _target.PointerUp += (x, y) =>
        {
            SurfaceClickedAt?.Invoke(this, (x, y));
            SurfaceClicked?.Invoke(this, EventArgs.Empty);
        };
        _target.DoubleClick += () => SurfaceDoubleClicked?.Invoke(this, EventArgs.Empty);
    }

    private (uint Width, uint Height) PixelSize()
    {
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        var width = (uint)Math.Max(2, Math.Floor(Math.Max(ActualWidth, 2) * scale));
        var height = (uint)Math.Max(2, Math.Floor(Math.Max(ActualHeight, 2) * scale));
        return (width, height);
    }
}
