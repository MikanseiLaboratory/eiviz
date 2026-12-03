using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;

namespace Eiviz.Host.Dialogs;

public partial class MultiviewWindow : Window
{
    // The live document: App.ReplaceDocument swaps the Session object whenever the mixer reports a change, so a window that keeps the instance it was opened with writes its edits back into an outdated copy.
    private Session _session => ((App)Application.Current).Session;
    private readonly MultiviewLayout _layout;
    private bool _fullscreen;
    private SizeInt32 _savedClient;
    private bool _suppressPresent;
    // WINUI: WindowStyle/WindowState/ResizeMode collapse into the OverlappedPresenter, so fullscreen
    // only has to remember whether the window was resizable.
    private bool _savedResizable = true;

    public MultiviewWindow(Session session, MultiviewLayout layout)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetClientSize(this, 1280, 792);

        _layout = layout;
        Title = layout.Name;
        TitleText.Text = layout.Name;
        HostWindows.SetTopmost(this, layout.AlwaysOnTop);
        HostWindows.SetResizeMode(this, true);
        MultiviewHost.OwnerWindow = this;
        OnTopBox.IsChecked = layout.AlwaysOnTop;
        SyncPresentInterval();
        SyncLabelStyle();
        // WINUI: the WPF host pinned the 16:9 ratio inside WM_SIZING through an HwndSource hook. WinUI 3 has
        // no window-procedure hook, so the ratio is re-applied whenever the size changes instead.
        AppWindow.Changed += (_, args) =>
        {
            if (args.DidSizeChange)
                SnapWindowToAspect();
        };
        Root.Loaded += (_, _) =>
        {
            SnapWindowToAspect();
            if (Application.Current is App app)
                app.Backend.BindMultiview(MultiviewHost, layout);
            _layout.PushPresentInterval(_session.Settings);
        };
        // Detach before the HWND goes away: the mixer presents into the child window, and a
        // surface released only in Closed leaves a frame racing the destroyed window.
        AppWindow.Closing += (_, _) => MultiviewHost.ReleaseNative();
        Closed += (_, _) => MultiviewHost.ReleaseNative();
    }

    public ulong LayoutId => _layout.Id;

    internal void SyncPresentInterval()
    {
        _suppressPresent = true;
        var tag = _layout.PresentInterval == 0 ? "0" : MultiviewLayout.ClampPresentInterval(_layout.PresentInterval).ToString();
        foreach (ComboBoxItem item in PresentBox.Items)
        {
            if (Equals(item.Tag, tag))
            {
                PresentBox.SelectedItem = item;
                break;
            }
        }
        _suppressPresent = false;
    }

    internal void SyncLabelStyle()
    {
        _suppressPresent = true;
        var tag = _layout.ResolvedLabelAnchor(_session.Settings) == MvLabelAnchor.Top ? "Top" : "Bottom";
        foreach (ComboBoxItem item in AnchorBox.Items)
        {
            if (Equals(item.Tag, tag))
            {
                AnchorBox.SelectedItem = item;
                break;
            }
        }
        SizeBox.Text = _layout.ResolvedLabelSize(_session.Settings).ToString("0.##");
        var unit = _layout.ResolvedLabelUnit(_session.Settings) == MvLabelUnit.Percent ? "Percent" : "Px";
        foreach (ComboBoxItem item in UnitBox.Items)
        {
            if (Equals(item.Tag, unit))
            {
                UnitBox.SelectedItem = item;
                break;
            }
        }
        _suppressPresent = false;
    }

    private void OnTop_Click(object sender, RoutedEventArgs e)
    {
        _layout.AlwaysOnTop = OnTopBox.IsChecked == true;
        HostWindows.SetTopmost(this, _layout.AlwaysOnTop);
        // WINUI: HostWindows.SetOwner ignores a null owner, so dropping the owner keeps the previous one.
        HostWindows.SetOwner(this, _layout.AlwaysOnTop ? (Application.Current as App)?.MainWindow : null);
    }

    private void AnchorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPresent)
            return;
        if (AnchorBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _layout.LabelAnchor = tag == "Top" ? MvLabelAnchor.Top : MvLabelAnchor.Bottom;
            _layout.PushLabelStyle(_session.Settings);
        }
    }

    private void SizeBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (float.TryParse(SizeBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var size)
            || float.TryParse(SizeBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out size))
        {
            _layout.LabelSize = Math.Clamp(size, 1f, 200f);
            SizeBox.Text = _layout.LabelSize.Value.ToString("0.##");
            _layout.PushLabelStyle(_session.Settings);
        }
        else
        {
            SizeBox.Text = _layout.ResolvedLabelSize(_session.Settings).ToString("0.##");
        }
    }

    private void UnitBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPresent)
            return;
        if (UnitBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _layout.LabelUnit = tag == "Percent" ? MvLabelUnit.Percent : MvLabelUnit.Px;
            _layout.PushLabelStyle(_session.Settings);
        }
    }

    private void PresentBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPresent)
            return;
        if (PresentBox.SelectedItem is ComboBoxItem item && item.Tag is string tag
            && uint.TryParse(tag, out var interval))
        {
            _layout.PresentInterval = interval == 0 ? 0 : MultiviewLayout.ClampPresentInterval(interval);
            _layout.PushPresentInterval(_session.Settings);
        }
    }

    private async void Tiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new MultiviewSlotsWindow(this, _session, _layout);
        if (await ModalHost.ShowAsync(this, dialog) != true)
            return;
        var unit = _session.Units.FirstOrDefault(item => item.Id == _session.Settings.DefaultMultiviewUnitId)
            ?? _session.Units[0];
        MixerApply.PushMultiview(_layout, unit.Width, unit.Height);
        MultiviewHost.UpdateMonitorSource(_layout.GpuId);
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
            _savedClient = AppWindow.ClientSize;
            _fullscreen = true;
            Chrome.Visibility = Visibility.Collapsed;
            // PresenterKind.FullScreen removes the frame for us; restoring the border by hand
            // left the content measured without a title bar, so the header overlapped the
            // caption buttons when it came back.
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
        else
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            Chrome.Visibility = Visibility.Visible;
            var presenter = HostWindows.Presenter(this);
            presenter.Restore();
            HostWindows.SetResizeMode(this, _savedResizable);
            if (_savedClient.Width > 0 && _savedClient.Height > 0)
                AppWindow.ResizeClient(_savedClient);
            _fullscreen = false;
            DispatcherQueue.TryEnqueue(SnapWindowToAspect);
        }
        DispatcherQueue.TryEnqueue(MultiviewHost.RefreshSize);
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
        var height = Math.Max(2, chrome + width * 9.0 / 16.0);
        var target = (int)Math.Round(height * scale);
        if (Math.Abs(target - client.Height) <= 1)
            return;
        AppWindow.ResizeClient(new SizeInt32(Math.Max(2, client.Width), target));
    }
}