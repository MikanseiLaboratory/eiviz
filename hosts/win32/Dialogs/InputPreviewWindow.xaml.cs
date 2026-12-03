using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;

namespace Eiviz.Host.Dialogs;

public partial class InputPreviewWindow : Window
{
    private readonly ulong _sourceId;
    private readonly double _ratioW;
    private readonly double _ratioH;
    private bool _fullscreen;
    // WINUI: WindowStyle/WindowState/ResizeMode collapse into the OverlappedPresenter, so fullscreen
    // only has to remember whether the window was resizable.
    private bool _savedResizable = true;

    public ulong SourceId => _sourceId;

    public InputPreviewWindow(InputEntry input, uint ratioWidth, uint ratioHeight)
        : this(input.ListLabel, input.Id, ratioWidth, ratioHeight)
    {
    }

    public InputPreviewWindow(string name, ulong sourceId, uint ratioWidth, uint ratioHeight)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetClientSize(this, 960, 580);
        _sourceId = sourceId;
        _ratioW = Math.Max(1, ratioWidth);
        _ratioH = Math.Max(1, ratioHeight);
        Title = name;
        TitleText.Text = name;
        VideoAspect.RatioWidth = _ratioW;
        VideoAspect.RatioHeight = _ratioH;
        // WINUI: Window.SizeChanged does not exist; AppWindow.Changed reports the same resize.
        // WINUI: the WPF host pinned the ratio inside WM_SIZING through an HwndSource hook. WinUI 3 has no
        // window-procedure hook, so the ratio is re-applied whenever the size changes instead.
        AppWindow.Changed += (_, args) =>
        {
            if (!args.DidSizeChange)
                return;
            SnapWindowToAspect();
            ApplyThumbSize();
        };
        Root.Loaded += (_, _) =>
        {
            SnapWindowToAspect();
            DispatcherQueue.TryEnqueue(ApplyThumbSize);
        };
        Closed += (_, _) => PreviewHost.SetWanted(false);
    }

    public void SetTitle(string name)
    {
        Title = name;
        TitleText.Text = name;
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void Window_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape && _fullscreen)
        {
            ToggleFullscreen();
            e.Handled = true;
        }
    }

    private void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _savedResizable = HostWindows.Presenter(this).IsResizable;
            _fullscreen = true;
            Chrome.Visibility = Visibility.Collapsed;
            HostWindows.MakeBorderless(this);
            HostWindows.Presenter(this).Maximize();
        }
        else
        {
            Chrome.Visibility = Visibility.Visible;
            var presenter = HostWindows.Presenter(this);
            presenter.Restore();
            presenter.SetBorderAndTitleBar(true, true);
            HostWindows.SetResizeMode(this, _savedResizable);
            _fullscreen = false;
            DispatcherQueue.TryEnqueue(SnapWindowToAspect);
        }
        DispatcherQueue.TryEnqueue(ApplyThumbSize);
    }

    private void ApplyThumbSize()
    {
        // WINUI: WinUI exposes a single rasterization scale instead of WPF's per-axis DPI.
        var dpi = PreviewHost.XamlRoot?.RasterizationScale ?? 1.0;
        var width = (uint)Math.Max(2, Math.Round(Math.Max(PreviewHost.ActualWidth, 2) * dpi));
        var height = (uint)Math.Max(2, Math.Round(Math.Max(PreviewHost.ActualHeight, 2) * dpi));
        if (width > 960 || height > 540)
        {
            var scale = Math.Min(960.0 / width, 540.0 / height);
            width = (uint)Math.Max(2, Math.Round(width * scale));
            height = (uint)Math.Max(2, Math.Round(height * scale));
        }
        PreviewHost.Bind(_sourceId, width, height, 1);
        PreviewHost.SetWanted(true);
    }

    private void SnapWindowToAspect()
    {
        if (_fullscreen)
            return;
        // WINUI: sizes are client-area values now; the window frame is added by the system, not by us.
        var scale = Root.XamlRoot?.RasterizationScale ?? 1.0;
        var client = AppWindow.ClientSize;
        var chrome = Chrome.Visibility == Visibility.Visible ? Chrome.ActualHeight : 0;
        var width = Math.Max(2, client.Width / scale);
        var height = Math.Max(2, chrome + width * (_ratioH / _ratioW));
        var target = (int)Math.Round(height * scale);
        if (Math.Abs(target - client.Height) <= 1)
            return;
        AppWindow.ResizeClient(new SizeInt32(Math.Max(2, client.Width), target));
    }
}
