using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Dialogs;

public partial class AddInputWindow : Window, IModalDialog
{
    private static List<string> StillHistory => AppPrefs.Current.RecentStills;
    private static List<string> VideoHistory => AppPrefs.Current.RecentVideos;
    private InputKind _kind = InputKind.Still;
    private bool _lockKind;
    private TagCheckPanel? _tags;
    private bool _decklinkLoaded;
    private bool _fillingDeckLink;
    private string _pendingDeckLinkDevice = "";
    private string _pendingDeckLinkMode = "";

    public AddInputWindow(Window? owner = null)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 820, 640);
        HostWindows.CenterOnOwner(this, owner);
        var kinds = new List<InputKind>
        {
            InputKind.Color,
            InputKind.Still,
            InputKind.Video,
            InputKind.OMT,
            InputKind.NDI,
            InputKind.UVC,
            InputKind.Desktop,
            InputKind.DeckLink,
            InputKind.Replay
        };
        kinds.Add(InputKind.Mix);
        kinds.Add(InputKind.Audio);
        foreach (var kind in kinds)
            CategoryPanel.Children.Add(PresentCategory(kind));
        StillRecent.ItemsSource = StillHistory.ToArray();
        VideoRecent.ItemsSource = VideoHistory.ToArray();
        Highlight();
        RefreshOmt();
        RefreshNdi();
        RefreshUvc();
        RefreshDesktop();
        RefreshAudioDevices();
    }

    /// <summary>The WPF dialog's <c>DialogResult</c>.</summary>
    public bool? Result { get; set; }

    public InputKind Kind => _kind;
    public string? ResultPath { get; private set; }
    public string? ResultName { get; private set; }
    public float ColorR { get; private set; } = 1;
    public float ColorG { get; private set; }
    public float ColorB { get; private set; }
    public bool Scroll { get; private set; }
    public float ResultToneHz { get; private set; }
    public float ResultToneLevelDbfs { get; private set; } = -20;
    public bool ResultUseGpu { get; private set; }
    public bool ResultOmtDecodeExact { get; private set; }
    public uint ResultFrameBufferFrames { get; private set; } = 1;
    public BandwidthSave ResultSaveMode { get; private set; } = BandwidthSave.NotOnPreviewOrProgram;
    public bool ResultKeepFullOnMultiview { get; private set; }
    public OmtQuality ResultOmtQuality { get; private set; } = OmtQuality.Default;
    public NdiQualityPolicy ResultNdiQualityPolicy { get; private set; } = NdiQualityPolicy.ProgramPreview;
    public bool ResultVideoLoop { get; private set; } = true;
    public InputDecodePath ResultDecodePath { get; private set; } = InputDecodePath.Auto;
    public VideoPlayWhen ResultVideoPlayWhen { get; private set; } = VideoPlayWhen.Never;
    public VideoTriggerWhen ResultVideoRestartWhen { get; private set; } = VideoTriggerWhen.Never;
    public VideoTriggerWhen ResultVideoPauseWhen { get; private set; } = VideoTriggerWhen.Never;
    public uint ResultCaptureWidth { get; private set; }
    public uint ResultCaptureHeight { get; private set; }
    public uint ResultCaptureFpsNum { get; private set; } = 60;
    public uint ResultCaptureFpsDen { get; private set; } = 1;
    public bool ResultDesktopCursor { get; private set; } = true;
    public IReadOnlyList<string> ResultTags { get; private set; } = [];
    public MixSource ResultMixSource { get; private set; } = MixSource.MuProgram;
    public ulong ResultMixTargetId { get; private set; }
    public AudioCaptureMode ResultAudioCaptureMode { get; private set; } = AudioCaptureMode.Mic;
    public AudioDeviceKind ResultAudioDeviceKind { get; private set; } = AudioDeviceKind.Wasapi;
    public string? ResultAudioDeviceId { get; private set; }
    public int ResultAudioMapLeft { get; private set; }
    public int ResultAudioMapRight { get; private set; } = 1;
    public string? ResultAudioProcessExe { get; private set; }
    public string? ResultAudioProcessAumid { get; private set; }
    public string ResultDecklinkMode { get; private set; } = "";

    public void BindTags(Session session, IEnumerable<string>? selected = null)
    {
        _tags = new TagCheckPanel(TagPanel, session.InputTags, selected, this);
        BindMixTargets(session);
    }

    public void BindMixTargets(Session session)
    {
        MixTargetBox.Items.Clear();
        foreach (var unit in session.Units)
            MixTargetBox.Items.Add(new MixTargetItem(unit.Name, unit.Id, false));
        foreach (var layout in session.Multiviews)
            MixTargetBox.Items.Add(new MixTargetItem(layout.Name, layout.GpuId, true));
        if (MixTargetBox.Items.Count > 0)
            MixTargetBox.SelectedIndex = 0;
    }

    public void Load(InputEntry input)
    {
        Title = "Input Properties";
        NameBox.Text = input.Name;
        IdLabel.Visibility = Visibility.Visible;
        IdLabel.Text = $"ID {input.Id}   GUID {input.Guid}";
        _lockKind = input.IsBuiltin || input.Kind == InputKind.Replay;
        _kind = input.Kind is InputKind.Bars or InputKind.Black ? InputKind.Color : input.Kind;
        if (input.Kind == InputKind.Bars)
            BarsRadio.IsChecked = true;
        else
            SolidRadio.IsChecked = true;
        RSlider.Value = Math.Clamp(input.ColorR * 255.0, 0, 255);
        GSlider.Value = Math.Clamp(input.ColorG * 255.0, 0, 255);
        BSlider.Value = Math.Clamp(input.ColorB * 255.0, 0, 255);
        ScrollBox.IsChecked = input.Scroll;
        SelectTag(ToneBox, ToneTag(input.ToneHz));
        StillPath.Text = input.Kind == InputKind.Still ? input.PathOrAddress ?? "" : "";
        VideoPath.Text = input.Kind == InputKind.Video ? input.PathOrAddress ?? "" : "";
        VideoLoopBox.IsChecked = input.VideoLoop;
        SelectTag(VideoDecodeBox, DecodeTag(input.DecodePath));
        SelectTag(UvcDecodeBox, DecodeTag(input.DecodePath));
        SelectTag(VideoPlayBox, ((int)input.VideoPlayWhen).ToString());
        SelectTag(VideoRestartBox, ((int)input.VideoRestartWhen).ToString());
        SelectTag(VideoPauseBox, ((int)input.VideoPauseWhen).ToString());
        var mediaBuffer = Math.Clamp(input.FrameBufferFrames == 0 ? 3 : input.FrameBufferFrames, 1u, 8u).ToString();
        SelectTag(VideoBufferBox, mediaBuffer);
        SelectTag(UvcBufferBox, mediaBuffer);
        OmtAddress.Text = input.Kind == InputKind.OMT ? input.PathOrAddress ?? "" : "";
        NdiAddress.Text = input.Kind == InputKind.NDI ? input.PathOrAddress ?? "" : "";
        SelectTag(OmtPathBox, input.UseGpu ? "gpu" : "cpu");
        OmtExactBox.IsChecked = input.OmtDecodeExact;
        SelectTag(OmtQualityBox, ((int)input.OmtQuality).ToString());
        SelectTag(OmtBufferBox, Math.Clamp(input.FrameBufferFrames == 0 ? 1 : input.FrameBufferFrames, 1u, 8u).ToString());
        SelectTag(NdiBufferBox, Math.Clamp(input.FrameBufferFrames == 0 ? 1 : input.FrameBufferFrames, 1u, 8u).ToString());
        SelectTag(NdiQualityBox, ((int)input.NdiQualityPolicy).ToString());
        SelectTag(OmtSaveBox, ((int)input.BandwidthSave).ToString());
        OmtMvBox.IsChecked = input.KeepFullOnMultiview;
        if (input.Kind == InputKind.Mix)
        {
            foreach (MixTargetItem item in MixTargetBox.Items)
            {
                if (item.Id == input.MixTargetId)
                {
                    MixTargetBox.SelectedItem = item;
                    break;
                }
            }
            SelectTag(MixBusBox, input.MixSource == MixSource.MuPreview ? "preview" : "program");
            SelectTag(MixBufferBox, Math.Clamp(input.FrameBufferFrames == 0 ? 1 : input.FrameBufferFrames, 1u, 8u).ToString());
        }
        if (input.Kind == InputKind.Audio)
        {
            SelectTag(AudioModeBox, input.AudioDeviceKind == AudioDeviceKind.Asio
                ? "asio"
                : input.AudioCaptureMode switch
                {
                    AudioCaptureMode.EndpointLoopback => "loopback",
                    AudioCaptureMode.ProcessLoopback => "process",
                    _ => "mic"
                });
            RefreshAudioDevices();
            foreach (AudioDeviceItem item in AudioDeviceBox.Items)
            {
                if (item.Id == input.AudioDeviceId)
                {
                    AudioDeviceBox.SelectedItem = item;
                    break;
                }
            }
            RefreshAudioMaps(input.AudioMapLeft, input.AudioMapRight);
            _ = RefreshAudioProcesses(input.AudioProcessExe, input.AudioProcessAumid);
        }
        if (input.Kind == InputKind.DeckLink)
        {
            EnsureDeckLinkCategory();
            _pendingDeckLinkDevice = input.PathOrAddress ?? "";
            _pendingDeckLinkMode = input.DecklinkMode;
            SelectTag(DeckLinkBufferBox, Math.Clamp(input.FrameBufferFrames == 0 ? 1 : input.FrameBufferFrames, 1u, 8u).ToString());
            RefreshDeckLink();
        }
        if (input.Kind == InputKind.UVC && !string.IsNullOrWhiteSpace(input.PathOrAddress))
        {
            foreach (var item in UvcList.Items)
            {
                if (item is CameraItem camera && camera.Link == input.PathOrAddress)
                {
                    UvcList.SelectedItem = item;
                    break;
                }
            }
        }
        if (input.Kind == InputKind.Desktop)
        {
            SelectTag(DesktopFpsBox, (input.CaptureFpsNum == 0 ? 60u : input.CaptureFpsNum).ToString());
            SelectTag(DesktopBufferBox, Math.Clamp(input.FrameBufferFrames == 0 ? 3 : input.FrameBufferFrames, 1u, 8u).ToString());
            DesktopCursorBox.IsChecked = input.DesktopCursor;
            RefreshDesktop(input.PathOrAddress);
        }
        Highlight();
        foreach (var button in CategoryButtons())
        {
            if (button.Tag is not InputKind kind)
                continue;
            var open = !_lockKind || SameCategory(kind, input.Kind);
            if (kind == InputKind.DeckLink
                && input.Kind != InputKind.DeckLink
                && !InputKindNames.DeckLinkInputAllowed())
                open = false;
            button.IsEnabled = open;
            if (button.Parent is Border host && kind == InputKind.DeckLink)
                ToolTipService.SetToolTip(host, open ? null : Loc.T("msg.planDecklinkInput"));
        }
    }

    private void Category_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: InputKind kind } || (_lockKind && !SameCategory(kind, _kind)))
            return;
        if (!((Button)sender).IsEnabled)
            return;
        _kind = kind;
        Highlight();
    }

    private void Highlight()
    {
        ColourPanel.Visibility = VisibleIf(InputKind.Color);
        StillPanel.Visibility = VisibleIf(InputKind.Still);
        VideoPanel.Visibility = VisibleIf(InputKind.Video);
        OmtPanel.Visibility = VisibleIf(InputKind.OMT);
        NdiPanel.Visibility = VisibleIf(InputKind.NDI);
        UvcPanel.Visibility = VisibleIf(InputKind.UVC);
        DesktopPanel.Visibility = VisibleIf(InputKind.Desktop);
        DeckLinkPanel.Visibility = VisibleIf(InputKind.DeckLink);
        MixPanel.Visibility = VisibleIf(InputKind.Mix);
        AudioPanel.Visibility = VisibleIf(InputKind.Audio);
        // Replay has no source-specific fields. Its channel and recording
        // settings are configured in the dedicated Replay windows.
        if (_kind == InputKind.DeckLink && !_decklinkLoaded)
            RefreshDeckLink();
        UpdateAudioModePanels();
        MixBusBox.IsEnabled = MixTargetBox.SelectedItem is MixTargetItem { IsMultiview: false };
        foreach (var button in CategoryButtons())
        {
            var selected = Equals(button.Tag, _kind);
            // Theme-aware: the WPF host hard-coded dark greys, which left dark text on a
            // dark button in the light theme.
            button.Background = ThemeLookup.Brush(selected ? "ToggleOnBackground" : "ButtonBackground");
            button.Foreground = ThemeLookup.Brush(selected ? "ToggleOnForeground" : "TextForeground");
        }
    }

    private Visibility VisibleIf(InputKind kind) => _kind == kind ? Visibility.Visible : Visibility.Collapsed;

    private Button CategoryButton(InputKind kind)
    {
        var button = new Button
        {
            Content = InputKindNames.Category(kind),
            Height = 36,
            // One width for every category: the names differ in length and auto-sizing
            // made the column look ragged.
            Width = 132,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(8, 2, 8, 2),
            Tag = kind,
            HorizontalContentAlignment = HorizontalAlignment.Left
        };
        button.Click += Category_Click;
        return button;
    }

    private UIElement PresentCategory(InputKind kind)
    {
        var button = CategoryButton(kind);
        if (kind == InputKind.Replay && !PlanGate.ReplayRecord)
            return PlanGate.HoverDisabled(button, "settings.replayPlan");
        if (kind != InputKind.DeckLink || InputKindNames.DeckLinkInputAllowed())
            return button;
        return PlanGate.HoverDisabled(button, "msg.planDecklinkInput");
    }

    private IEnumerable<Button> CategoryButtons()
    {
        foreach (var child in CategoryPanel.Children)
        {
            switch (child)
            {
                case Button button:
                    yield return button;
                    break;
                // WINUI: WinUI has no Decorator base class, so the wrapping Border that
                // PlanGate.HoverDisabled returns is matched directly.
                case Border { Child: Button wrapped }:
                    yield return wrapped;
                    break;
            }
        }
    }

    private void EnsureDeckLinkCategory()
    {
        foreach (var button in CategoryButtons())
        {
            if (button.Tag is InputKind.DeckLink)
                return;
        }
        var insert = CategoryPanel.Children.Count;
        for (var i = 0; i < CategoryPanel.Children.Count; i++)
        {
            if (CategoryPanel.Children[i] is Button { Tag: InputKind.Mix })
            {
                insert = i;
                break;
            }
        }
        CategoryPanel.Children.Insert(insert, PresentCategory(InputKind.DeckLink));
    }

    private void RefreshDeckLink_Click(object sender, RoutedEventArgs e) => RefreshDeckLink();

    private void DeckLinkDevice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingDeckLink)
            return;
        _pendingDeckLinkMode = "";
        DeckLinkModeBox.Items.Clear();
        RefreshDeckLinkModes();
    }

    private void RefreshDeckLink()
    {
        _decklinkLoaded = true;
        _fillingDeckLink = true;
        var selected = DeckLinkDeviceBox.SelectedItem is DeckLinkDeviceInfo current
            ? current.Id
            : _pendingDeckLinkDevice;
        DeckLinkDeviceBox.Items.Clear();
        var devices = MixerNative.QueryDeckLinkDevices(out var error)
            .Where(item => item.Capture || item.Id == selected)
            .ToList();
        if (!string.IsNullOrWhiteSpace(selected) && devices.TrueForAll(item => item.Id != selected))
        {
            devices.Insert(0, new DeckLinkDeviceInfo
            {
                Id = selected,
                Name = selected,
                Capture = true
            });
        }
        foreach (var device in devices)
            DeckLinkDeviceBox.Items.Add(device);
        DeckLinkStatus.Text = devices.Count == 0
            ? (string.IsNullOrWhiteSpace(error) ? Loc.T("settings.decklinkNone") : error)
            : error;
        foreach (DeckLinkDeviceInfo item in DeckLinkDeviceBox.Items)
        {
            if (item.Id == selected)
            {
                DeckLinkDeviceBox.SelectedItem = item;
                break;
            }
        }
        _fillingDeckLink = false;
        RefreshDeckLinkModes();
    }

    private void RefreshDeckLinkModes()
    {
        _fillingDeckLink = true;
        var selected = DeckLinkModeBox.SelectedItem is DeckLinkModeInfo current && !string.IsNullOrEmpty(current.Id)
            ? current.Id
            : _pendingDeckLinkMode;
        DeckLinkModeBox.Items.Clear();
        string error = "";
        var modes = new List<DeckLinkModeInfo>();
        if (DeckLinkDeviceBox.SelectedItem is DeckLinkDeviceInfo device && !string.IsNullOrWhiteSpace(device.Id))
            modes = MixerNative.QueryDeckLinkModes(device.Id, out error);
        if (!string.IsNullOrWhiteSpace(selected) && modes.TrueForAll(item => item.Id != selected))
            modes.Insert(0, new DeckLinkModeInfo { Id = selected, Name = selected });
        foreach (var mode in modes)
            DeckLinkModeBox.Items.Add(mode);
        foreach (DeckLinkModeInfo item in DeckLinkModeBox.Items)
        {
            if (item.Id == selected)
            {
                DeckLinkModeBox.SelectedItem = item;
                break;
            }
        }
        if (DeckLinkModeBox.SelectedItem is null && DeckLinkModeBox.Items.Count > 0)
            DeckLinkModeBox.SelectedIndex = 0;
        if (!string.IsNullOrWhiteSpace(error))
            DeckLinkStatus.Text = error;
        _pendingDeckLinkDevice = "";
        _pendingDeckLinkMode = "";
        _fillingDeckLink = false;
    }

    private static bool SameCategory(InputKind left, InputKind right) =>
        IsColour(left) && IsColour(right) || left == right;

    private static bool IsColour(InputKind kind) =>
        kind is InputKind.Color or InputKind.Bars or InputKind.Black;

    private static IEivizBackend? CurrentBackend =>
        Application.Current is App { Backend: { } backend } ? backend : null;

    private static string DiscoverHost(string kind, string query = "") =>
        CurrentBackend?.Discover(kind, query) ?? "";

    private void Colour_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (ColourPreview is null)
            return;
        var r = (byte)RSlider.Value;
        var g = (byte)GSlider.Value;
        var b = (byte)BSlider.Value;
        ColourPreview.Background = new SolidColorBrush(Color.FromArgb(255, r, g, b));
    }

    private async void BrowseStill_Click(object sender, RoutedEventArgs e)
    {
        // WINUI: WinUI pickers are async where Microsoft.Win32's dialogs were blocking.
        var path = await FilePicker.PickOpenAsync(this, ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.tif", "*.tiff"]);
        if (!string.IsNullOrEmpty(path))
            StillPath.Text = path;
    }

    private async void BrowseVideo_Click(object sender, RoutedEventArgs e)
    {
        // WINUI: "*" is the WinRT picker's spelling of WPF's trailing "All|*.*" filter.
        var path = await FilePicker.PickOpenAsync(
            this,
            ["*.mp4", "*.mov", "*.mkv", "*.avi", "*.wmv", "*.mxf", "*"]);
        if (!string.IsNullOrEmpty(path))
            VideoPath.Text = path;
    }

    private void StillRecent_DoubleClick(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (StillRecent.SelectedItem is string path)
            StillPath.Text = path;
    }

    private void VideoRecent_DoubleClick(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (VideoRecent.SelectedItem is string path)
            VideoPath.Text = path;
    }

    private void RefreshOmt_Click(object sender, RoutedEventArgs e) => RefreshOmt();

    private async void RefreshOmt()
    {
        var text = await Task.Run(() => DiscoverHost("omt"));
        if (!DispatcherQueue.HasThreadAccess)
            return;
        OmtList.ItemsSource = InputHostDiscovery.Lines(text);
    }

    private void RefreshNdi_Click(object sender, RoutedEventArgs e) => RefreshNdi();

    private async void RefreshNdi()
    {
        if (NdiStatus is not null)
            NdiStatus.Text = "Discovering…";
        var text = await Task.Run(() => DiscoverHost("ndi"));
        if (!DispatcherQueue.HasThreadAccess)
            return;
        NdiList.ItemsSource = InputHostDiscovery.Lines(text);
        if (NdiStatus is null)
            return;
        NdiStatus.Text = NdiList.Items.Count == 0 && CurrentBackend is { IsRemote: false }
            ? MixerNative.LastErrorText()
            : "";
    }

    private void NdiList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NdiList.SelectedItem is string address)
            NdiAddress.Text = address;
    }

    private void OmtList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (OmtList.SelectedItem is string address)
            OmtAddress.Text = address;
    }

    private void RefreshUvc_Click(object sender, RoutedEventArgs e) => RefreshUvc();

    private async void RefreshUvc()
    {
        try
        {
            var payload = await Task.Run(() => DiscoverHost("uvc"));
            if (!DispatcherQueue.HasThreadAccess)
                return;
            UvcList.ItemsSource = InputHostDiscovery.Captures(payload)
                .Select(item => new CameraItem(item.Name, item.Id))
                .ToArray();
            RefreshUvcModes();
        }
        catch (Exception ex)
        {
            UvcList.ItemsSource = new[] { new CameraItem($"Capture enum failed: {ex.Message}", "") };
        }
    }

    private void UvcList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshUvcModes();

    private async void RefreshUvcModes()
    {
        UvcModeBox.Items.Clear();
        if (UvcList.SelectedItem is not CameraItem camera || string.IsNullOrEmpty(camera.Link))
            return;
        var link = camera.Link;
        var payload = await Task.Run(() => DiscoverHost("uvcModes", link));
        if (!DispatcherQueue.HasThreadAccess)
            return;
        if (UvcList.SelectedItem is not CameraItem selected || selected.Link != link)
            return;
        UvcModeBox.Items.Clear();
        foreach (var mode in InputHostDiscovery.Modes(payload))
        {
            var fps = mode.FpsDen == 0 ? 0 : mode.FpsNum / (double)mode.FpsDen;
            UvcModeBox.Items.Add(new ComboBoxItem
            {
                Content = $"{mode.Width}x{mode.Height} {fps:0.##}fps",
                Tag = mode
            });
        }
        if (UvcModeBox.Items.Count > 0)
            UvcModeBox.SelectedIndex = 0;
    }

    private void RefreshDesktop_Click(object sender, RoutedEventArgs e) => RefreshDesktop();

    private async void RefreshDesktop(string? select = null)
    {
        if (DesktopStatus is not null)
            DesktopStatus.Text = Loc.T("settings.desktopLoading");
        string payload;
        try
        {
            payload = await Task.Run(() => DiscoverHost("desktop"));
        }
        catch (Exception ex)
        {
            if (DispatcherQueue.HasThreadAccess && DesktopStatus is not null)
                DesktopStatus.Text = ex.Message;
            return;
        }
        if (!DispatcherQueue.HasThreadAccess)
            return;
        var items = InputHostDiscovery.DesktopTargets(payload)
            .Select(target => new DesktopTargetItem(target, available: true))
            .ToList();
        // A saved window handle stops existing when the window closes. Keep the
        // stored id visible so the operator can pick a replacement.
        if (!string.IsNullOrWhiteSpace(select)
            && items.All(item => item.Target.Id != select))
        {
            items.Insert(0, new DesktopTargetItem(
                new DesktopTargetInfo
                {
                    Kind = "window",
                    Id = select,
                    Name = select
                },
                available: false));
        }
        DesktopList.ItemsSource = items;
        if (!string.IsNullOrWhiteSpace(select))
            DesktopList.SelectedItem = items.FirstOrDefault(item => item.Target.Id == select);
        else if (items.Count > 0)
            DesktopList.SelectedIndex = 0;
        if (DesktopStatus is not null)
            DesktopStatus.Text = items.Count == 0 ? Loc.T("settings.desktopNone") : "";
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Accept();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Cancel();

    private void Cancel()
    {
        Result = false;
        Close();
    }

    private void Accept()
    {
        switch (_kind)
        {
            case InputKind.Color:
                ColorR = (float)(RSlider.Value / 255.0);
                ColorG = (float)(GSlider.Value / 255.0);
                ColorB = (float)(BSlider.Value / 255.0);
                Scroll = ScrollBox.IsChecked == true;
                ResultToneHz = ReadToneHz(ToneBox);
                ResultToneLevelDbfs = ResultToneHz > 0 ? -20 : 0;
                if (BarsRadio.IsChecked == true)
                    _kind = InputKind.Bars;
                ResultName = _kind == InputKind.Bars
                    ? (Scroll ? "SMPTE HD Bars (scroll)" : "SMPTE HD Bars")
                    : $"Colour {((byte)RSlider.Value):X2}{((byte)GSlider.Value):X2}{((byte)BSlider.Value):X2}";
                ResultPath = "";
                break;
            case InputKind.Still:
                if (string.IsNullOrWhiteSpace(StillPath.Text))
                    return;
                ResultPath = StillPath.Text.Trim();
                if (!File.Exists(ResultPath))
                {
                    HostMessage.Show(this, Loc.MissingFile("Still load"), Loc.T("msg.addInput"));
                    return;
                }
                ResultName = Path.GetFileName(ResultPath);
                Remember(StillHistory, ResultPath);
                break;
            case InputKind.Video:
                if (string.IsNullOrWhiteSpace(VideoPath.Text))
                    return;
                ResultPath = VideoPath.Text.Trim();
                if (!File.Exists(ResultPath))
                {
                    HostMessage.Show(this, Loc.MissingFile("Video start"), Loc.T("msg.addInput"));
                    return;
                }
                ResultName = System.IO.Path.GetFileName(ResultPath);
                ResultVideoLoop = VideoLoopBox.IsChecked == true;
                ResultDecodePath = ReadDecodePath(VideoDecodeBox);
                ResultVideoPlayWhen = ReadVideoPlayWhen(VideoPlayBox);
                ResultVideoRestartWhen = ReadVideoTriggerWhen(VideoRestartBox);
                ResultVideoPauseWhen = ReadVideoTriggerWhen(VideoPauseBox);
                ResultFrameBufferFrames = ReadBuffer(VideoBufferBox, 3);
                Remember(VideoHistory, ResultPath);
                break;
            case InputKind.OMT:
                if (string.IsNullOrWhiteSpace(OmtAddress.Text))
                    return;
                ResultPath = OmtAddress.Text.Trim();
                ResultName = ResultPath;
                ResultUseGpu = OmtPathBox.SelectedItem is ComboBoxItem { Tag: "gpu" };
                ResultOmtDecodeExact = OmtExactBox.IsChecked == true;
                ResultFrameBufferFrames = ReadBuffer(OmtBufferBox, 1);
                ResultSaveMode = ReadSaveMode(OmtSaveBox);
                ResultKeepFullOnMultiview = OmtMvBox.IsChecked == true;
                ResultOmtQuality = ReadOmtQuality(OmtQualityBox);
                break;
            case InputKind.NDI:
                if (string.IsNullOrWhiteSpace(NdiAddress.Text))
                    return;
                ResultPath = NdiAddress.Text.Trim();
                ResultName = ResultPath;
                ResultUseGpu = false;
                ResultFrameBufferFrames = ReadBuffer(NdiBufferBox, 1);
                ResultNdiQualityPolicy = ReadNdiQualityPolicy(NdiQualityBox);
                break;
            case InputKind.Mix:
                if (MixTargetBox.SelectedItem is not MixTargetItem target)
                    return;
                ResultMixTargetId = target.Id;
                ResultMixSource = target.IsMultiview
                    ? MixSource.SessionMultiview
                    : MixBusBox.SelectedItem is ComboBoxItem { Tag: "preview" }
                        ? MixSource.MuPreview
                        : MixSource.MuProgram;
                ResultFrameBufferFrames = ReadBuffer(MixBufferBox, 1);
                ResultPath = "";
                ResultName = target.IsMultiview
                    ? $"{target.Name} MV"
                    : $"{target.Name} {(ResultMixSource == MixSource.MuPreview ? "PRV" : "PGM")}";
                break;
            case InputKind.Audio:
                ResultAudioMapLeft = 0;
                ResultAudioMapRight = 1;
                ResultAudioDeviceKind = AudioDeviceKind.Wasapi;
                if (AudioModeBox.SelectedItem is ComboBoxItem { Tag: "asio" })
                {
                    if (AudioDeviceBox.SelectedItem is not AudioDeviceItem asio
                        || string.IsNullOrWhiteSpace(asio.Id))
                        return;
                    if (AudioMapLeftBox.SelectedItem is not AudioChannelItem left
                        || AudioMapRightBox.SelectedItem is not AudioChannelItem right)
                    {
                        HostMessage.Show(
                            this,
                            "ASIO driver reported no input channels.",
                            "Audio Input");
                        return;
                    }
                    ResultAudioCaptureMode = AudioCaptureMode.Mic;
                    ResultAudioDeviceKind = AudioDeviceKind.Asio;
                    ResultAudioDeviceId = asio.Id;
                    ResultAudioProcessExe = "";
                    ResultAudioProcessAumid = "";
                    ResultAudioMapLeft = left.Index;
                    ResultAudioMapRight = right.Index;
                    ResultPath = asio.Id;
                    ResultName = $"{asio.Name} L{left.Index + 1} R{right.Index + 1}";
                    break;
                }
                if (AudioModeBox.SelectedItem is ComboBoxItem { Tag: "process" })
                {
                    if (AudioProcessBox.SelectedItem is not AudioProcessItem process
                        || (string.IsNullOrWhiteSpace(process.Exe) && string.IsNullOrWhiteSpace(process.Aumid)))
                        return;
                    ResultAudioCaptureMode = AudioCaptureMode.ProcessLoopback;
                    ResultAudioDeviceId = "";
                    ResultAudioProcessExe = process.Exe;
                    ResultAudioProcessAumid = process.Aumid;
                    ResultPath = process.Exe;
                    ResultName = process.Name;
                    break;
                }
                ResultAudioProcessExe = "";
                ResultAudioProcessAumid = "";
                ResultAudioCaptureMode = AudioModeBox.SelectedItem is ComboBoxItem { Tag: "loopback" }
                    ? AudioCaptureMode.EndpointLoopback
                    : AudioCaptureMode.Mic;
                if (AudioDeviceBox.SelectedItem is AudioDeviceItem device)
                {
                    ResultAudioDeviceKind = device.Kind == 2 ? AudioDeviceKind.Asio : AudioDeviceKind.Wasapi;
                    ResultAudioDeviceId = device.Id;
                    ResultName = device.Name;
                }
                else
                {
                    ResultAudioDeviceId = "";
                    ResultName = ResultAudioCaptureMode == AudioCaptureMode.EndpointLoopback
                        ? "Default output loopback"
                        : "Default microphone";
                }
                ResultPath = ResultAudioDeviceId;
                break;
            case InputKind.DeckLink:
                if (DeckLinkDeviceBox.SelectedItem is not DeckLinkDeviceInfo decklink
                    || string.IsNullOrWhiteSpace(decklink.Id))
                    return;
                ResultPath = decklink.Id;
                ResultName = decklink.Label;
                ResultDecklinkMode = DeckLinkModeBox.SelectedItem is DeckLinkModeInfo decklinkMode
                    ? decklinkMode.Id
                    : "";
                ResultFrameBufferFrames = ReadBuffer(DeckLinkBufferBox, 1);
                break;
            case InputKind.UVC:
                if (UvcList.SelectedItem is not CameraItem camera || string.IsNullOrEmpty(camera.Link))
                    return;
                if (UvcModeBox.SelectedItem is not ComboBoxItem modeItem || modeItem.Tag is not MixerVideoCaptureMode mode)
                    return;
                ResultPath = camera.Link;
                ResultName = camera.Name;
                ResultCaptureWidth = mode.Width;
                ResultCaptureHeight = mode.Height;
                ResultCaptureFpsNum = mode.FpsNum;
                ResultCaptureFpsDen = mode.FpsDen == 0 ? 1 : mode.FpsDen;
                ResultFrameBufferFrames = ReadBuffer(UvcBufferBox, 3);
                ResultDecodePath = ReadDecodePath(UvcDecodeBox);
                break;
            case InputKind.Desktop:
                if (DesktopList.SelectedItem is not DesktopTargetItem desktop)
                {
                    HostMessage.Show(this, Loc.T("settings.desktopNone"), Loc.T("msg.addInput"));
                    return;
                }
                if (!desktop.Available)
                {
                    HostMessage.Show(this, Loc.T("settings.desktopUnavailableTarget"), Loc.T("msg.addInput"));
                    return;
                }
                if (desktop.Target.Protected)
                {
                    HostMessage.Show(this, Loc.T("settings.desktopProtected"), Loc.T("msg.addInput"));
                    return;
                }
                ResultPath = desktop.Target.Id;
                ResultName = desktop.Label;
                ResultCaptureWidth = desktop.Target.Width;
                ResultCaptureHeight = desktop.Target.Height;
                ResultCaptureFpsNum = DesktopFpsBox.SelectedItem is ComboBoxItem { Tag: string fps }
                    && uint.TryParse(fps, out var rate)
                        ? rate
                        : 60u;
                ResultCaptureFpsDen = 1;
                ResultFrameBufferFrames = ReadBuffer(DesktopBufferBox, 3);
                ResultDesktopCursor = DesktopCursorBox.IsChecked == true;
                break;
            case InputKind.Replay:
                ResultPath = "";
                ResultName = "Replay";
                break;
            default:
                return;
        }
        if (!string.IsNullOrWhiteSpace(NameBox.Text))
            ResultName = NameBox.Text.Trim();
        ResultTags = _tags?.Selected.ToArray() ?? [];
        // WINUI: DialogResult = true both sets the result and closes the WPF dialog.
        Result = true;
        Close();
    }

    private void MixTarget_Changed(object sender, SelectionChangedEventArgs e)
    {
        MixBusBox.IsEnabled = MixTargetBox.SelectedItem is MixTargetItem { IsMultiview: false };
    }

    private void AddTag_Click(object sender, RoutedEventArgs e) => _tags?.PromptAdd();

    private static string DecodeTag(InputDecodePath path) => path switch
    {
        InputDecodePath.MediaFoundation => "mf",
        InputDecodePath.VulkanVideo => "vulkan",
        InputDecodePath.Cpu => "cpu",
        InputDecodePath.Accelerated => "accel",
        _ => "auto",
    };

    private static InputDecodePath ReadDecodePath(ComboBox box) =>
        box.SelectedItem is ComboBoxItem { Tag: string tag }
            ? tag switch
            {
                "mf" => InputDecodePath.MediaFoundation,
                "vulkan" => InputDecodePath.VulkanVideo,
                "cpu" => InputDecodePath.Cpu,
                "accel" => InputDecodePath.Accelerated,
                _ => InputDecodePath.Auto,
            }
            : InputDecodePath.Auto;

    private static uint ReadBuffer(ComboBox box, uint fallback)
    {
        if (box.SelectedItem is ComboBoxItem item && item.Tag is string tag && uint.TryParse(tag, out var frames))
            return Math.Clamp(frames, 1u, 8u);
        return fallback;
    }

    private static NdiQualityPolicy ReadNdiQualityPolicy(ComboBox box)
    {
        if (box.SelectedItem is ComboBoxItem item && item.Tag is string tag && uint.TryParse(tag, out var value))
            return Enum.IsDefined(typeof(NdiQualityPolicy), (int)value)
                ? (NdiQualityPolicy)value
                : NdiQualityPolicy.ProgramPreview;
        return NdiQualityPolicy.ProgramPreview;
    }

    private static OmtQuality ReadOmtQuality(ComboBox box)
    {
        if (box.SelectedItem is ComboBoxItem item && item.Tag is string tag && uint.TryParse(tag, out var value))
        {
            return value switch
            {
                1 => OmtQuality.Low,
                50 => OmtQuality.Medium,
                100 => OmtQuality.High,
                _ => OmtQuality.Default
            };
        }
        return OmtQuality.Default;
    }

    private static float ReadToneHz(ComboBox box)
    {
        if (box.SelectedItem is ComboBoxItem item && item.Tag is string tag && float.TryParse(tag, out var hz))
            return hz;
        return 0;
    }

    private static string ToneTag(float hz) =>
        hz >= 1500 ? "2000" : hz >= 700 ? "1000" : hz >= 200 ? "440" : "0";

    private static VideoPlayWhen ReadVideoPlayWhen(ComboBox box)
    {
        if (box.SelectedItem is ComboBoxItem item && item.Tag is string tag && uint.TryParse(tag, out var value))
            return (VideoPlayWhen)Math.Clamp(value, 0u, 3u);
        return VideoPlayWhen.Never;
    }

    private static VideoTriggerWhen ReadVideoTriggerWhen(ComboBox box)
    {
        if (box.SelectedItem is ComboBoxItem item && item.Tag is string tag && uint.TryParse(tag, out var value))
            return (VideoTriggerWhen)Math.Clamp(value, 0u, 3u);
        return VideoTriggerWhen.Never;
    }

    private static BandwidthSave ReadSaveMode(ComboBox box)
    {
        if (box.SelectedItem is ComboBoxItem item && item.Tag is string tag && uint.TryParse(tag, out var mode))
            return (BandwidthSave)Math.Clamp(mode, 0u, 3u);
        return BandwidthSave.NotOnPreviewOrProgram;
    }

    private static void SelectTag(ComboBox box, string tag)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (Equals(item.Tag, tag))
            {
                box.SelectedItem = item;
                return;
            }
        }
    }

    private void Remember(List<string> history, string path)
    {
        if (ReferenceEquals(history, AppPrefs.Current.RecentStills))
            AppPrefs.Current.RememberStill(path);
        else
            AppPrefs.Current.RememberVideo(path);
    }

    private void AudioMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateAudioModePanels();
        if (AudioModeBox?.SelectedItem is ComboBoxItem { Tag: "process" })
            _ = RefreshAudioProcesses();
        else
        {
            RefreshAudioDevices();
            RefreshAudioMaps();
        }
    }

    private void AudioDevice_Changed(object sender, SelectionChangedEventArgs e) =>
        RefreshAudioMaps();

    private void UpdateAudioModePanels()
    {
        var process = AudioModeBox?.SelectedItem is ComboBoxItem { Tag: "process" };
        var asio = AudioModeBox?.SelectedItem is ComboBoxItem { Tag: "asio" };
        if (AudioDevicePanel is not null)
            AudioDevicePanel.Visibility = process ? Visibility.Collapsed : Visibility.Visible;
        if (AudioProcessPanel is not null)
            AudioProcessPanel.Visibility = process ? Visibility.Visible : Visibility.Collapsed;
        if (AudioMapPanel is not null)
            AudioMapPanel.Visibility = asio ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshAudioProcesses_Click(object sender, RoutedEventArgs e) =>
        _ = RefreshAudioProcesses();

    private async Task RefreshAudioProcesses(string? selectedExe = null, string? selectedAumid = null)
    {
        if (AudioProcessBox is null)
            return;
        var payload = await Task.Run(() => DiscoverHost("audio"));
        if (!DispatcherQueue.HasThreadAccess)
            return;
        AudioProcessBox.Items.Clear();
        foreach (var process in InputHostDiscovery.AudioProcesses(payload))
            AudioProcessBox.Items.Add(new AudioProcessItem(process.Name, process.Exe, process.Aumid));
        if (AudioProcessBox.Items.Count == 0)
            return;
        if (!string.IsNullOrWhiteSpace(selectedExe) || !string.IsNullOrWhiteSpace(selectedAumid))
        {
            foreach (AudioProcessItem item in AudioProcessBox.Items)
            {
                if ((!string.IsNullOrWhiteSpace(selectedAumid)
                        && string.Equals(item.Aumid, selectedAumid, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(selectedExe)
                        && string.Equals(item.Exe, selectedExe, StringComparison.OrdinalIgnoreCase)))
                {
                    AudioProcessBox.SelectedItem = item;
                    return;
                }
            }
        }
        AudioProcessBox.SelectedIndex = 0;
    }

    private void RefreshAudioDevices()
    {
        if (AudioDeviceBox is null)
            return;
        var loopback = AudioModeBox?.SelectedItem is ComboBoxItem { Tag: "loopback" };
        var asio = AudioModeBox?.SelectedItem is ComboBoxItem { Tag: "asio" };
        AudioDeviceBox.Items.Clear();
        if (!asio)
        {
            AudioDeviceBox.Items.Add(new AudioDeviceItem(
                loopback ? "Default output (follow)" : "Default microphone (follow)",
                "",
                1));
        }
        foreach (var device in Media.AudioGraphSync.EnumerateDevices(0))
        {
            if (asio)
            {
                if (device.Kind != 2)
                    continue;
            }
            else
            {
                var capture = device.Direction == 1;
                var canLoop = (device.Caps & 2) != 0;
                if (loopback ? !canLoop : !capture)
                    continue;
            }
            AudioDeviceBox.Items.Add(new AudioDeviceItem(device.Name, device.Id, device.Kind));
        }
        if (AudioDeviceBox.Items.Count > 0)
            AudioDeviceBox.SelectedIndex = 0;
    }

    private void RefreshAudioMaps(int selectedLeft = 0, int selectedRight = 1)
    {
        if (AudioMapLeftBox is null || AudioMapRightBox is null)
            return;
        AudioMapLeftBox.Items.Clear();
        AudioMapRightBox.Items.Clear();
        if (AudioModeBox?.SelectedItem is not ComboBoxItem { Tag: "asio" })
            return;
        if (AudioDeviceBox.SelectedItem is not AudioDeviceItem device || string.IsNullOrWhiteSpace(device.Id))
            return;
        MixerNative.AudioDeviceIoChannels(2, device.Id, out var inputs, out _);
        var channels = inputs;
        for (var index = 0; index < channels; index++)
        {
            AudioMapLeftBox.Items.Add(new AudioChannelItem(index));
            AudioMapRightBox.Items.Add(new AudioChannelItem(index));
        }
        if (AudioMapLeftBox.Items.Count == 0)
            return;
        SelectAudioChannel(AudioMapLeftBox, selectedLeft);
        SelectAudioChannel(AudioMapRightBox, selectedRight < channels ? selectedRight : 0);
    }

    private static void SelectAudioChannel(ComboBox box, int index)
    {
        foreach (AudioChannelItem item in box.Items)
        {
            if (item.Index == index)
            {
                box.SelectedItem = item;
                return;
            }
        }
        box.SelectedIndex = 0;
    }

    private sealed record AudioDeviceItem(string Name, string Id, uint Kind)
    {
        public override string ToString() => Name;
    }

    private sealed record AudioChannelItem(int Index)
    {
        public override string ToString() => (Index + 1).ToString();
    }

    private sealed record AudioProcessItem(string Name, string Exe, string Aumid)
    {
        public override string ToString() =>
            string.IsNullOrWhiteSpace(Aumid) ? Name : $"{Name} ({Aumid})";
    }

    private sealed record CameraItem(string Name, string Link)
    {
        public override string ToString() => Name;
    }

    private sealed class DesktopTargetItem
    {
        public DesktopTargetItem(DesktopTargetInfo target, bool available)
        {
            Target = target;
            Available = available;
        }

        public DesktopTargetInfo Target { get; }
        public bool Available { get; }

        public string Label
        {
            get
            {
                if (!Available)
                    return $"{Target.Id} ({Loc.T("settings.desktopUnavailable")})";
                if (Target.Kind == "display")
                {
                    var text = Loc.Format(
                        "settings.desktopDisplay",
                        Target.Index + 1,
                        Target.Width,
                        Target.Height);
                    return Target.Primary
                        ? $"{text} ({Loc.T("settings.desktopPrimary")})"
                        : text;
                }
                return Target.Protected
                    ? $"{Target.Name} ({Loc.T("settings.desktopProtected")})"
                    : Target.Name;
            }
        }

        public override string ToString() => Label;
    }

    private sealed record MixTargetItem(string Name, ulong Id, bool IsMultiview)
    {
        public override string ToString() => IsMultiview ? $"{Name} (Multiview)" : Name;
    }
}
