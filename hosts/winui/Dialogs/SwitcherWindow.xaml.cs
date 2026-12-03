using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Eiviz.Host;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;
using Eiviz.Host.Preview;
using CommunityToolkit.WinUI.Controls;

namespace Eiviz.Host.Dialogs;

public partial class SwitcherWindow : Window
{
    private readonly MixingUnitEntry _unit;
    private int _tbarPresetIndex;
    private bool _tbarLatching;
    private bool _tbarLocked;
    private readonly Dictionary<ulong, SceneThumb> _thumbs = [];
    private ListFilter _sceneFilter = ListFilter.All;

    public SwitcherWindow(MixingUnitEntry unit, Window? owner = null)
    {
        InitializeComponent();
        _unit = unit;
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 1280, 720);
        HostWindows.CenterOnOwner(this, owner);
        Title = unit.Name;
        TitleText.Text = unit.Name;
        PreviewAspect.RatioWidth = unit.Width;
        PreviewAspect.RatioHeight = unit.Height;
        ProgramAspect.RatioWidth = unit.Width;
        ProgramAspect.RatioHeight = unit.Height;
        // WINUI: the Vulkan path parents the surface's child HWND to the window that hosts it.
        PreviewHost.OutputKind = MixerNative.OutputPreview;
        PreviewHost.OwnerWindow = this;
        ProgramHost.OwnerWindow = this;
        RebuildSceneTabs();
        RebuildScenes();
        RebuildTransitions();
        RebuildOverlays();
        // WINUI: WinUI's ScrollViewer reports ViewChanged where WPF raised ScrollChanged.
        SceneScroll.ViewChanged += (_, _) => ApplyThumbSubscriptions();
        OnTopBox.IsChecked = unit.AlwaysOnTop;
        ApplyTopmost();
        // WINUI: Window.Loaded has no WinUI equivalent; the root panel's Loaded runs once the
        // window is up, which is when the WPF handler ran.
        if (Content is FrameworkElement root)
        {
            root.Loaded += (_, _) =>
            {
                ApplyBusColors();
                RefreshBusTitles();
                RefreshSceneThumbs();
                if (HostRole.IsRemote && (Application.Current as App)?.MainWindow is MainWindow main)
                    main.BindPreviewProgramSurfaces(PreviewHost, ProgramHost, unit.Id);
                else
                {
                    PreviewHost.RetargetUnit(unit.Id, MixerNative.OutputPreview);
                    ProgramHost.RetargetUnit(unit.Id, MixerNative.OutputProgram);
                }
            };
        }
        Closed += (_, _) =>
        {
            PreviewHost.ReleaseNative();
            ProgramHost.ReleaseNative();
            foreach (var thumb in _thumbs.Values)
                thumb.Host.SetWanted(false);
            _thumbs.Clear();
        };
        // WINUI: the Slider's thumb marks pointer events handled, so the XAML handler does not
        // always see the release that ends a T-bar move. Adding it with handledEventsToo keeps
        // FinishTBar running (it is idempotent).
        TBar.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => FinishTBar()), true);
    }

    public ulong UnitId => _unit.Id;

    private void OnTop_Click(object sender, RoutedEventArgs e)
    {
        _unit.AlwaysOnTop = OnTopBox.IsChecked == true;
        ApplyTopmost();
    }

    internal void ApplyTopmost()
    {
        HostWindows.SetTopmost(this, _unit.AlwaysOnTop);
        // WINUI: HostWindows.SetOwner cannot un-parent (WinUI has no Owner property), so the
        // window is only owned while it is meant to follow the main window.
        if (_unit.AlwaysOnTop)
            HostWindows.SetOwner(this, (Application.Current as App)?.MainWindow);
    }

    private Session Session => ((App)Application.Current).Session;

    internal void ApplyMixerMix() =>
        MainWindow.ApplyTBarFromMixer(_unit.Id, TBar, ref _tbarLatching, ref _tbarLocked);

    internal void SyncFromUnit()
    {
        Title = _unit.Name;
        TitleText.Text = _unit.Name;
        PreviewAspect.RatioWidth = _unit.Width;
        PreviewAspect.RatioHeight = _unit.Height;
        ProgramAspect.RatioWidth = _unit.Width;
        ProgramAspect.RatioHeight = _unit.Height;
        RebuildSceneTabs();
        RebuildScenes();
        RebuildTransitions();
        RebuildOverlays();
        ApplyBusColors();
        RefreshBusTitles();
        RefreshSceneThumbs();
    }

    internal void ApplyBusColors()
    {
        BusTheme.Apply(Session.Settings, PreviewFrame, PreviewHeader, PreviewHeaderText, preview: true);
        BusTheme.Apply(Session.Settings, ProgramFrame, ProgramHeader, ProgramHeaderText, preview: false);
        RebuildTransitions();
        RebuildSceneTabs();
        RefreshSceneThumbs();
    }

    internal void RebuildOverlays()
    {
        OverlayTogglePanel.Children.Clear();
        if (Session.Overlays.Count == 0)
            return;
        var main = (Application.Current as App)?.MainWindow as MainWindow;
        foreach (var slot in Session.Overlays)
        {
            var name = slot.DisplayName(Session);
            var on = _unit.OverlaysOnAir.Contains(slot.Id);
            OverlayTogglePanel.Children.Add(new OverlayStrip(name, on, enabled =>
            {
                main?.ToggleOverlay(_unit, slot, enabled);
            }));
        }
    }

    private IEnumerable<SceneEntry> VisibleScenes()
    {
        if (_sceneFilter.Mode == ListFilterMode.Tag
            && (_sceneFilter.Tag is not { } tag || !Session.SceneTags.Contains(tag, StringComparer.Ordinal)))
            _sceneFilter = ListFilter.All;
        return Session.Scenes.Where(scene => _unit.ShowsOnSwitcher(scene) && _sceneFilter.MatchesScene(scene));
    }

    private void RebuildSceneTabs()
    {
        SceneTabBar.Children.Clear();
        AddSceneTab(Loc.T("tag.all"), _sceneFilter.SameAs(ListFilter.All), ListFilter.All);
        foreach (var tag in Session.SceneTags)
        {
            var filter = ListFilter.ForTag(tag);
            AddSceneTab(tag, _sceneFilter.SameAs(filter), filter);
        }
    }

    private void AddSceneTab(string label, bool on, ListFilter filter)
    {
        var button = new Button
        {
            Content = label,
            Height = 20,
            // WINUI: WinUI's default button minimum would raise the WPF heights.
            MinHeight = 0,
            FontSize = 11,
            FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(1, 0, 1, 2),
            Padding = new Thickness(2, 0, 2, 0),
            Foreground = new SolidColorBrush(on ? Colors.White : Colors.Silver),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = on
                ? BusTheme.PreviewBrush(Session.Settings)
                : new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0, 0, 0, 2)
            // WINUI: WPF's Cursor = Cursors.Hand has no public WinUI equivalent.
        };
        button.Click += (_, _) =>
        {
            _sceneFilter = filter;
            RebuildSceneTabs();
            RebuildScenes();
        };
        SceneTabBar.Children.Add(button);
    }

    private void Animation_Click(object sender, RoutedEventArgs e)
    {
        ReadBusSources(out var previewId, out _);
        var scene = Session.Scenes.FirstOrDefault(item => item.GpuId == previewId)
            ?? Session.Scenes.FirstOrDefault();
        if (scene is null)
            return;
        var dialog = new SceneAnimWindow(scene, true, this);
        HostWindows.SetOwner(dialog, this);
        dialog.Activate();
    }

    private async void ManageScenes_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SwitcherScenesWindow(this, _unit, Session);
        if (await ModalHost.ShowAsync(this, dialog) == true)
            RebuildScenes();
    }

    private void OpenOverlay_Click(object sender, RoutedEventArgs e)
    {
        if ((Application.Current as App)?.MainWindow is MainWindow main)
            main.OpenOverlayFor(_unit);
    }

    private void RebuildScenes()
    {
        var visible = VisibleScenes().ToList();
        var keep = visible.Select(scene => scene.Id).ToHashSet();
        foreach (var id in _thumbs.Keys.Where(id => !keep.Contains(id)).ToList())
        {
            _thumbs[id].Host.SetWanted(false);
            SceneStrip.Children.Remove(_thumbs[id].Chrome);
            _thumbs.Remove(id);
        }

        var interval = Session.Settings.ResolvedPresentInterval();
        var index = 0;
        foreach (var scene in visible)
        {
            if (_thumbs.TryGetValue(scene.Id, out var thumb))
            {
                thumb.Label.Text = scene.Name;
                thumb.CollapsedLabel.Text = scene.Name;
                if (!HostRole.IsRemote)
                    thumb.Host.Bind(scene.GpuId, 148, 80, interval);
                ApplyCollapsed(thumb, scene);
            }
            else
            {
                thumb = CreateThumb(scene);
                _thumbs[scene.Id] = thumb;
                SceneStrip.Children.Add(thumb.Chrome);
            }
            var current = SceneStrip.Children.IndexOf(thumb.Chrome);
            if (current != index)
            {
                SceneStrip.Children.Remove(thumb.Chrome);
                SceneStrip.Children.Insert(index, thumb.Chrome);
            }
            thumb.Host.SetPresentInterval(interval);
            index++;
        }
        RefreshSceneThumbs();
    }

    private SceneThumb CreateThumb(SceneEntry scene)
    {
        var host = new ThumbView { Height = 80 };
        if (!HostRole.IsRemote)
            host.Bind(scene.GpuId, 148, 80, Session.Settings.ResolvedPresentInterval());
        var label = new TextBlock
        {
            Text = scene.Name,
            Foreground = new SolidColorBrush(Colors.White),
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var titleBar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 0x33, 0x33, 0x33)),
            Padding = new Thickness(6, 3, 6, 3)
        };
        titleBar.Child = label;
        var chrome = new Border
        {
            Width = 148,
            Height = 104,
            Margin = new Thickness(0, 0, 8, 8),
            BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0x55, 0x55, 0x55)),
            Background = new SolidColorBrush(Color.FromArgb(255, 0x11, 0x11, 0x11)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
            // WINUI: WPF's Cursor = Cursors.Hand has no public WinUI equivalent.
        };
        var expanded = new StackPanel();
        expanded.Children.Add(titleBar);
        expanded.Children.Add(host);
        var collapsedLabel = new TextBlock
        {
            Text = scene.Name,
            Foreground = new SolidColorBrush(Colors.White),
            FontSize = 12,
            // WINUI: WinUI has no LayoutTransform, so the label is rotated after layout
            // instead of before. The Viewbox therefore sees the unrotated size.
            RenderTransform = new RotateTransform { Angle = -90 }
        };
        var collapsed = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 0x33, 0x33, 0x33)),
            Visibility = Visibility.Collapsed,
            Child = new Viewbox
            {
                Stretch = Stretch.Uniform,
                Margin = new Thickness(4, 8, 4, 8),
                Child = collapsedLabel
            }
        };
        var root = new Grid();
        root.Children.Add(expanded);
        root.Children.Add(collapsed);
        chrome.Child = root;
        // WINUI: WPF's PreviewMouseRightButtonDown has no WinUI equivalent; the press is
        // filtered on the right button instead.
        chrome.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(chrome).Properties.IsRightButtonPressed)
                return;
            if (HostRole.IsRemote)
            {
                e.Handled = true;
                return;
            }
            scene.PreviewCollapsed = !scene.PreviewCollapsed;
            if (_thumbs.TryGetValue(scene.Id, out var live))
                ApplyCollapsed(live, scene);
            ApplyThumbSubscriptions();
            if ((Application.Current as App)?.MainWindow is MainWindow main)
                main.NotifySceneTilesFromSwitcher();
            e.Handled = true;
        };
        chrome.PointerReleased += (_, e) =>
        {
            if (e.GetCurrentPoint(chrome).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
                return;
            PreviewScene(scene.Id);
        };
        titleBar.DoubleTapped += (_, e) =>
        {
            if ((Application.Current as App)?.MainWindow is MainWindow main)
                main.EditSceneFromSwitcher(scene);
            e.Handled = true;
        };
        collapsed.DoubleTapped += (_, e) =>
        {
            if ((Application.Current as App)?.MainWindow is MainWindow main)
                main.EditSceneFromSwitcher(scene);
            e.Handled = true;
        };
        var thumb = new SceneThumb
        {
            SceneId = scene.Id,
            Chrome = chrome,
            Host = host,
            Label = label,
            Expanded = expanded,
            Collapsed = collapsed,
            CollapsedLabel = collapsedLabel
        };
        ApplyCollapsed(thumb, scene);
        return thumb;
    }

    internal void ApplySceneCollapsed()
    {
        foreach (var scene in Session.Scenes)
        {
            if (!_thumbs.TryGetValue(scene.Id, out var thumb))
                continue;
            ApplyCollapsed(thumb, scene);
        }
        ApplyThumbSubscriptions();
    }

    private static void ApplyCollapsed(SceneThumb thumb, SceneEntry scene)
    {
        var collapsed = HostRole.IsRemote || scene.PreviewCollapsed;
        thumb.Chrome.Width = collapsed ? 32 : 148;
        thumb.Chrome.Height = 104;
        thumb.Expanded.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        thumb.Collapsed.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
        if (collapsed)
            thumb.Host.SetWanted(false);
    }

    private void PreviewScene(ulong sceneId)
    {
        var scene = Session.Scenes.FirstOrDefault(item => item.Id == sceneId);
        if (scene is null)
            return;
        MixerApply.PreviewScene(_unit.Id, scene.GpuId);
        RefreshBusTitles();
        RefreshSceneThumbs();
    }

    private void RefreshSceneThumbs()
    {
        ReadBusSources(out var previewId, out var programId);
        var preview = BusTheme.PreviewBrush(Session.Settings);
        var program = BusTheme.ProgramBrush(Session.Settings);
        var inactive = BusTheme.InactiveBrush(Session.Settings);
        foreach (var scene in Session.Scenes)
        {
            if (!_thumbs.TryGetValue(scene.Id, out var thumb))
                continue;
            thumb.Chrome.BorderBrush = scene.GpuId == programId
                ? program
                : scene.GpuId == previewId
                    ? preview
                    : inactive;
            if (thumb.Collapsed is Border collapsedBorder)
            {
                var color = scene.GpuId == programId
                    ? BusTheme.Program(Session.Settings)
                    : scene.GpuId == previewId
                        ? BusTheme.Preview(Session.Settings)
                        : Color.FromArgb(255, 0x33, 0x33, 0x33);
                collapsedBorder.Background = scene.GpuId == programId || scene.GpuId == previewId
                    ? new SolidColorBrush(Color.FromArgb(80, color.R, color.G, color.B))
                    : new SolidColorBrush(color);
            }
        }
        ApplyThumbSubscriptions();
    }

    private void ApplyThumbSubscriptions()
    {
        ReadBusSources(out var previewId, out var programId);
        foreach (var scene in Session.Scenes)
        {
            if (!_thumbs.TryGetValue(scene.Id, out var thumb))
                continue;
            if (HostRole.IsRemote || scene.PreviewCollapsed)
            {
                thumb.Host.SetWanted(false);
                continue;
            }
            var pinned = scene.GpuId == programId || scene.GpuId == previewId;
            thumb.Host.SetWanted(pinned || ThumbViewport.Intersects(thumb.Chrome, SceneScroll));
        }
    }

    private void ReadBusSources(out ulong previewId, out ulong programId)
    {
        previewId = 0;
        programId = 0;
        if (Application.Current is App app)
            app.Backend.BusSources(_unit.Id, out previewId, out programId);
    }

    private void RebuildTransitions()
    {
        TransitionPanel.Children.Clear();
        for (var i = 0; i < Session.Transitions.Count; i++)
        {
            var index = i;
            var preset = Session.Transitions[i];
            var selected = index == _tbarPresetIndex;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var fire = new Button { Content = "TAKE", Width = 48, Height = 22, MinHeight = 0, Margin = new Thickness(4, 0, 0, 0), FontSize = 11 };
            fire.Click += (_, e) =>
            {
                _tbarPresetIndex = index;
                FirePreset(preset);
                RebuildTransitions();
            };
            DockPanel.SetDock(fire, Dock.Right);
            row.Children.Add(fire);
            var label = new Border
            {
                BorderBrush = selected
                    ? BusTheme.PreviewBrush(Session.Settings)
                    : new SolidColorBrush(Color.FromArgb(255, 0x44, 0x44, 0x44)),
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromArgb(255, 0x22, 0x22, 0x22)),
                Padding = new Thickness(6, 4, 6, 4),
                Child = new TextBlock
                {
                    Text = $"{preset.Label}  {preset.DurationValue}{(preset.DurationUnit == MixerNative.DurationMs ? "ms" : "f")}",
                    Foreground = new SolidColorBrush(Colors.White)
                }
            };
            label.PointerPressed += (_, _) =>
            {
                _tbarPresetIndex = index;
                RebuildTransitions();
            };
            row.Children.Add(label);
            TransitionPanel.Children.Add(row);
        }
    }

    private void FirePreset(TransitionPreset preset)
    {
        if (preset.Kind == MixerNative.TransitionCut || preset.DurationValue <= 1)
            MixerApply.Cut(_unit.Id, preset.Swap);
        else
            preset.ApplyAuto(_unit.Id, _unit);
        RefreshBusTitles();
        RefreshSceneThumbs();
    }

    private TransitionPreset TbarPreset()
    {
        if (Session.Transitions.Count == 0)
            return new TransitionPreset { Kind = MixerNative.TransitionCut, Swap = true };
        var index = Math.Clamp(_tbarPresetIndex, 0, Session.Transitions.Count - 1);
        return Session.Transitions[index];
    }

    private void TBar_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_tbarLatching)
            return;
        if (_tbarLocked)
        {
            if (e.NewValue < 1)
            {
                _tbarLatching = true;
                TBar.Value = 1;
                _tbarLatching = false;
            }
            return;
        }
        var mix = (float)e.NewValue;
        if (mix >= 0.999f)
        {
            _tbarLocked = true;
            _tbarLatching = true;
            TBar.Value = 1;
            _tbarLatching = false;
            MixerApply.Cut(_unit.Id, TbarPreset().Swap);
            return;
        }
        MixerApply.SetMix(_unit.Id, mix, TbarPreset());
    }

    private void TBar_MouseUp(object sender, PointerRoutedEventArgs e) => FinishTBar();

    private void TBar_LostMouseCapture(object sender, PointerRoutedEventArgs e) => FinishTBar();

    private void FinishTBar()
    {
        if (!_tbarLocked)
            return;
        _tbarLatching = true;
        TBar.Value = 0;
        _tbarLatching = false;
        _tbarLocked = false;
    }

    private void RefreshBusTitles()
    {
        ReadBusSources(out var previewId, out var programId);
        var previewName = Session.Scenes.FirstOrDefault(item => item.GpuId == previewId)?.Name;
        var programName = Session.Scenes.FirstOrDefault(item => item.GpuId == programId)?.Name;
        PreviewHeaderText.Text = string.IsNullOrEmpty(previewName) ? "PREVIEW" : $"PREVIEW — {previewName}";
        ProgramHeaderText.Text = string.IsNullOrEmpty(programName) ? "PROGRAM" : $"PROGRAM — {programName}";
    }

    private sealed class SceneThumb
    {
        public ulong SceneId;
        public Border Chrome = null!;
        public ThumbView Host = null!;
        public TextBlock Label = null!;
        public StackPanel Expanded = null!;
        public Border Collapsed = null!;
        public TextBlock CollapsedLabel = null!;
    }
}