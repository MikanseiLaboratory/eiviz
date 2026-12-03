using System.Linq;
using System.Text;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;
using Eiviz.Host.Dialogs;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;
using Eiviz.Host.Media;
using Eiviz.Host.Preview;
using WrapPanel = Eiviz.Host.Controls.WrapPanel;

namespace Eiviz.Host;

public partial class MainWindow
{
    // WINUI: WPF's Brushes.White / Brushes.Silver / Brushes.Transparent and the literal
    // SolidColorBrush instances are shared, so the port keeps one brush per colour.
    private static readonly SolidColorBrush ClearBrush = new(Colors.Transparent);

    private void BindInputList()
    {
        // WINUI: ICollectionView does not exist and it cannot filter; the filtered List is
        // assigned to ItemsSource instead.
        InputList.ItemsSource = FilteredInputs();
    }

    private void RefreshInputList()
    {
        EnsureInputFilter();
        // WINUI: refreshing a filtered List means assigning ItemsSource again, which clears
        // the ListBox selection, so the selection is put back.
        var selected = InputList.SelectedItem as InputEntry;
        var items = FilteredInputs();
        InputList.ItemsSource = items;
        if (selected is not null && items.Contains(selected))
            InputList.SelectedItem = selected;
        RebuildInputTabs();
    }

    private List<InputEntry> FilteredInputs() =>
        _session.Inputs.Where(_inputFilter.MatchesInput).ToList();

    private void RefreshSceneList()
    {
        EnsureSceneFilter();
        RebuildSceneTabs();
        RebuildScenes();
    }

    private void EnsureInputFilter()
    {
        if (_inputFilter.Mode == ListFilterMode.Tag
            && (_inputFilter.Tag is not { } tag || !_session.InputTags.Contains(tag, StringComparer.Ordinal)))
            _inputFilter = ListFilter.All;
    }

    private void EnsureSceneFilter()
    {
        if (_sceneFilter.Mode == ListFilterMode.Tag
            && (_sceneFilter.Tag is not { } tag || !_session.SceneTags.Contains(tag, StringComparer.Ordinal)))
            _sceneFilter = ListFilter.All;
    }

    private void RebuildInputTabs()
    {
        InputTabBar.Children.Clear();
        AddFilterTab(InputTabBar, Loc.T("tag.all"), _inputFilter.SameAs(ListFilter.All), ListFilter.All, input: true);
        foreach (var tag in _session.InputTags)
        {
            var filter = ListFilter.ForTag(tag);
            AddFilterTab(InputTabBar, tag, _inputFilter.SameAs(filter), filter, input: true);
        }
        foreach (var kind in InputKindNames.TabKinds)
        {
            var filter = ListFilter.ForKind(kind);
            var on = _inputFilter.Mode == ListFilterMode.Kind
                && _inputFilter.Kind is { } selected
                && InputKindNames.SameCategory(selected, kind);
            AddFilterTab(InputTabBar, InputKindNames.Category(kind), on, filter, input: true);
        }
    }

    private void RebuildSceneTabs()
    {
        SceneTabBar.Children.Clear();
        AddFilterTab(SceneTabBar, Loc.T("tag.all"), _sceneFilter.SameAs(ListFilter.All), ListFilter.All, input: false);
        foreach (var tag in _session.SceneTags)
        {
            var filter = ListFilter.ForTag(tag);
            AddFilterTab(SceneTabBar, tag, _sceneFilter.SameAs(filter), filter, input: false);
        }
    }

    private void AddFilterTab(Panel bar, string label, bool on, ListFilter filter, bool input)
    {
        var button = TransitionGroupTab(label, on);
        if (input
            && filter.Mode == ListFilterMode.Kind
            && filter.Kind == InputKind.DeckLink
            && !InputKindNames.DeckLinkInputAllowed()
            && !_session.Inputs.Exists(item => item.Kind == InputKind.DeckLink))
        {
            bar.Children.Add(PlanGate.HoverDisabled(button, "msg.planDecklinkInput", fade: true));
            return;
        }
        button.Click += (_, _) => SelectListFilter(filter, input);
        // WINUI: MouseRightButtonUp became RightTapped; the menu itself is a MenuFlyout.
        button.RightTapped += (_, e) =>
        {
            OpenTagMenu(button, filter, input);
            e.Handled = true;
        };
        bar.Children.Add(button);
    }

    private void SelectListFilter(ListFilter filter, bool input)
    {
        if (input)
        {
            _inputFilter = filter;
            RefreshInputList();
        }
        else
        {
            _sceneFilter = filter;
            RefreshSceneList();
        }
    }

    private void OpenTagMenu(FrameworkElement target, ListFilter filter, bool input)
    {
        // WINUI: ContextMenu became MenuFlyout, which WinUI shows at the pressed element.
        var menu = new MenuFlyout();
        var add = new MenuFlyoutItem { Text = Loc.T("tag.add") };
        add.Click += (_, _) => AddCatalogTag(input);
        menu.Items.Add(add);
        if (filter.Mode == ListFilterMode.Tag && filter.Tag is { } tag)
        {
            var rename = new MenuFlyoutItem { Text = Loc.T("tag.rename") };
            rename.Click += (_, _) => RenameCatalogTag(input, tag);
            var delete = new MenuFlyoutItem { Text = Loc.T("tag.delete") };
            delete.Click += (_, _) => DeleteCatalogTag(input, tag);
            menu.Items.Add(rename);
            menu.Items.Add(delete);
        }
        menu.ShowAt(target);
    }

    private async void AddCatalogTag(bool input)
    {
        // WINUI: WPF's blocking TryPrompt returned the name through an out parameter; the
        // WinUI prompt is awaited and answers null when it is cancelled.
        var name = await TextPromptWindow.TryPromptAsync(this, Loc.T("tag.add"), Loc.T("tag.name"), "");
        if (name is null)
            return;
        var catalog = input ? _session.InputTags : _session.SceneTags;
        if (!TagCatalog.TryAdd(catalog, name, out _))
        {
            // WINUI: MessageBox.Show became HostMessage.Show (WinUI has no message box).
            HostMessage.Show(this, Loc.T("tag.duplicate"), Loc.T("tag.add"));
            return;
        }
        if (input)
            RefreshInputList();
        else
            RefreshSceneList();
    }

    private async void RenameCatalogTag(bool input, string current)
    {
        var name = await TextPromptWindow.TryPromptAsync(this, Loc.T("tag.rename"), Loc.T("tag.name"), current);
        if (name is null)
            return;
        var catalog = input ? _session.InputTags : _session.SceneTags;
        var owners = input
            ? _session.Inputs.Select(item => item.Tags)
            : _session.Scenes.Select(item => item.Tags);
        if (!TagCatalog.Rename(catalog, owners, current, name))
        {
            HostMessage.Show(this, Loc.T("tag.duplicate"), Loc.T("tag.rename"));
            return;
        }
        if (input)
        {
            if (_inputFilter.Mode == ListFilterMode.Tag && _inputFilter.Tag == current)
                _inputFilter = ListFilter.ForTag(name);
            RefreshInputList();
        }
        else
        {
            if (_sceneFilter.Mode == ListFilterMode.Tag && _sceneFilter.Tag == current)
                _sceneFilter = ListFilter.ForTag(name);
            RefreshSceneList();
        }
    }

    private void DeleteCatalogTag(bool input, string name)
    {
        var confirm = HostMessage.Show(
            this,
            Loc.Format("tag.deleteConfirm", name),
            Loc.T("tag.delete"),
            HostMessageButtons.YesNo,
            HostMessageIcon.Question);
        if (confirm != HostMessageResult.Yes)
            return;
        var catalog = input ? _session.InputTags : _session.SceneTags;
        var owners = input
            ? _session.Inputs.Select(item => item.Tags)
            : _session.Scenes.Select(item => item.Tags);
        TagCatalog.Remove(catalog, owners, name);
        if (input)
            RefreshInputList();
        else
            RefreshSceneList();
    }

    private SceneTile CreateSceneTile()
    {
        var tile = new SceneTile();
        tile.SceneSelected += (_, selected) => SelectScene(selected);
        tile.SceneEditRequested += (_, selected) => _ = OpenSceneEditor(selected);
        tile.SceneCutRequested += (_, selected) => CutScene(selected);
        tile.SceneLoopRequested += (_, selected) => ToggleSceneLoop(selected);
        tile.ScenePlayRequested += (_, selected) => ToggleScenePlay(selected);
        tile.SceneAudioRequested += (_, selected) => ToggleSceneAudio(selected);
        tile.ScenePreviewRequested += (_, selected) => OpenSourcePreview(selected.GpuId, selected.Name);
        tile.SceneCloseRequested += (_, selected) => DeleteScene(selected);
        tile.SceneCollapseToggled += (_, _) =>
        {
            tile.ApplyCollapsed();
            ApplySceneTileThumbs();
            NotifySwitcherCollapsed();
        };
        tile.SceneSnapshotRequested += (_, selected) => SnapshotScene(selected);
        return tile;
    }

    private void RebuildScenes()
    {
        var existing = ScenePanel.Children.OfType<SceneTile>().ToList();
        var byId = existing
            .Where(tile => tile.Scene is not null)
            .ToDictionary(tile => tile.Scene!.Id);
        var visible = _session.Scenes.Where(_sceneFilter.MatchesScene).ToList();
        var keep = visible.Select(scene => scene.Id).ToHashSet();
        foreach (var tile in existing)
        {
            if (tile.Scene is not { } scene || !keep.Contains(scene.Id))
                ScenePanel.Children.Remove(tile);
        }

        var interval = _session.Settings.ResolvedPresentInterval();
        var preview = BusTheme.Preview(_session.Settings);
        var inactive = BusTheme.Inactive(_session.Settings);
        foreach (var scene in visible)
        {
            var index = _session.Scenes.IndexOf(scene) + 1;
            var selected = _selectedScene?.Id == scene.Id;
            if (byId.TryGetValue(scene.Id, out var tile) && ScenePanel.Children.Contains(tile))
                tile.Bind(scene, index, selected, interval, preview, inactive);
            else
            {
                tile = CreateSceneTile();
                tile.Bind(scene, index, selected, interval, preview, inactive);
                ScenePanel.Children.Add(tile);
            }
        }
        RefreshSceneTiles();
        NotifySwitchers();
        ApplyOnAirLock();
    }

    internal void NotifySceneTilesFromSwitcher()
    {
        foreach (SceneTile tile in ScenePanel.Children)
            tile.ApplyCollapsed();
        ApplySceneTileThumbs();
    }

    private void NotifySwitcherCollapsed()
    {
        foreach (var switcher in _switchers.Values)
            switcher.ApplySceneCollapsed();
    }

    private void NotifySwitchers()
    {
        foreach (var switcher in _switchers.Values)
            switcher.SyncFromUnit();
    }

    private void PushScenePresentIntervals()
    {
        var interval = _session.Settings.ResolvedPresentInterval();
        foreach (SceneTile tile in ScenePanel.Children)
            tile.SetPresentInterval(interval);
    }

    private void RefreshSceneTiles()
    {
        var programId = CurrentProgramSceneId();
        if (programId != 0)
            _lastProgramId = programId;
        else
            programId = _lastProgramId;
        _shownProgramId = programId;
        var previewGpuId = CurrentPreviewSceneGpuId();
        var previewScene = _session.Scenes.FirstOrDefault(item => item.GpuId == previewGpuId);
        _shownPreviewId = previewScene?.Id ?? 0;
        var programName = _session.Scenes.FirstOrDefault(item => item.GpuId == programId)?.Name;
        var previewName = previewScene?.Name;
        PreviewHeaderText.Text = string.IsNullOrEmpty(previewName) ? Loc.T("chrome.preview") : $"{Loc.T("chrome.preview")} — {previewName}";
        ProgramHeaderText.Text = string.IsNullOrEmpty(programName) ? Loc.T("chrome.program") : $"{Loc.T("chrome.program")} — {programName}";
        foreach (SceneTile tile in ScenePanel.Children)
        {
            if (tile.Scene is not { } scene)
                continue;
            RefreshSceneTransport(tile, scene);
            tile.SetBusRoles(
                scene.GpuId == previewGpuId && scene.GpuId != programId,
                scene.GpuId == programId,
                BusTheme.Preview(_session.Settings),
                BusTheme.Program(_session.Settings),
                BusTheme.Inactive(_session.Settings));
        }
        ApplySceneTileThumbs();
        RefreshAudioRoutes();
    }

    private void RefreshAudioRoutes()
    {
        foreach (var input in _session.Inputs)
        {
            if (input.Kind == InputKind.Mix || !_meters.TryGetValue(input.Id, out var strip))
                continue;
            var follow = FollowUnits(input);
            strip.SetRoutes(_session.Units, input.AudioUnits, follow);
            if (_audioInputs.TryGetValue(input.Id, out var window))
                window.SetRoutes(input.AudioUnits, follow);
        }
    }

    private void ApplySceneTileThumbs()
    {
        var tiles = ScenePanel.Children.OfType<SceneTile>().Where(tile => tile.Scene is not null);
        var selectedId = _selectedScene?.Id ?? 0;
        foreach (var tile in tiles)
        {
            var scene = tile.Scene!;
            tile.ApplyCollapsed();
            if (scene.PreviewCollapsed)
            {
                tile.SetThumbWanted(false);
                continue;
            }
            var pinned = scene.Id == _shownProgramId
                || scene.Id == _shownPreviewId
                || scene.Id == selectedId;
            tile.SetThumbWanted(pinned || ThumbViewport.Intersects(tile, SceneScroll));
        }
    }

    private void RefreshSceneTransport(SceneTile tile, SceneEntry scene)
    {
        var video = SceneVideo(scene);
        var playing = false;
        if (video is not null && TryVideoInfo(video.Id, out var info))
            playing = info.Playing != 0;
        tile.SetTransport(
            video is not null,
            video?.VideoLoop == true,
            playing,
            SceneInputs(scene).All(item => item.Mute));
    }

    private ulong CurrentProgramSceneId()
    {
        if (Application.Current is App app)
        {
            app.Backend.BusSources(SelectedUnit.Id, out _, out var program);
            return program;
        }
        return 0;
    }

    private ulong CurrentPreviewSceneGpuId()
    {
        if (Application.Current is App app)
        {
            app.Backend.BusSources(SelectedUnit.Id, out var preview, out _);
            return preview;
        }
        return 0;
    }

    private void SyncSelectedSceneFromMixer()
    {
        var previewGpuId = CurrentPreviewSceneGpuId();
        if (_session.Scenes.FirstOrDefault(item => item.GpuId == previewGpuId) is { } scene)
            _selectedScene = scene;
    }

    private InputEntry? SceneVideo(SceneEntry scene) =>
        SceneInputs(scene).FirstOrDefault(item => item.Kind == InputKind.Video);

    private IEnumerable<InputEntry> SceneInputs(SceneEntry scene) =>
        scene.Layers
            .Select(layer => _session.Inputs.FirstOrDefault(item => item.Id == layer.InputId))
            .OfType<InputEntry>();

    private void CutScene(SceneEntry scene)
    {
        SelectScene(scene);
        FirePreset(new TransitionPreset { Kind = MixerNative.TransitionCut, DurationValue = 1, Swap = true });
    }

    private void ToggleSceneLoop(SceneEntry scene)
    {
        if (SceneVideo(scene) is not { } video)
            return;
        video.VideoLoop = !video.VideoLoop;
        ((App)Application.Current).Backend.VideoLoop(video.Id, video.VideoLoop);
        RefreshSceneTiles();
    }

    private void ToggleScenePlay(SceneEntry scene)
    {
        if (SceneVideo(scene) is not { } video)
            return;
        if (App.IsRemote)
        {
            ((App)Application.Current).Backend.VideoPlay(video.Id, true);
            RefreshSceneTiles();
            return;
        }
        if (!TryVideoInfo(video.Id, out var info))
            return;
        MixerNative.VideoSetPlaying(video.Id, info.Playing == 0 ? 1u : 0u);
        RefreshSceneTiles();
    }

    private void ToggleSceneAudio(SceneEntry scene)
    {
        var inputs = SceneInputs(scene).ToList();
        if (inputs.Count == 0)
            return;
        var mute = !inputs.All(item => item.Mute);
        foreach (var input in inputs)
        {
            input.Mute = mute;
            ((App)Application.Current).Backend.SetInputGain(
                input.Id,
                input.AudioUnits,
                MixerNative.MixerGain(input.Gain),
                mute);
        }
        RebuildMeters();
        RefreshSceneTiles();
    }

    private void SelectScene(SceneEntry scene)
    {
        _selectedScene = scene;
        MixerApply.PreviewScene(SelectedUnit.Id, scene.GpuId);
        RefreshSceneTiles();
    }

    private void FirePreset(TransitionPreset preset)
    {
        var unit = SelectedUnit;
        if (preset.Kind == MixerNative.TransitionCut || preset.DurationValue <= 1)
            MixerApply.Cut(unit.Id, preset.Swap);
        else
            preset.ApplyAuto(unit.Id, unit);
        RefreshSceneTiles();
    }

    private TransitionPreset TbarPreset()
    {
        var list = _session.Transitions;
        if (list.Count == 0)
            return new TransitionPreset { Kind = MixerNative.TransitionCut, Swap = true };
        var index = Math.Clamp(_tbarPresetIndex, 0, list.Count - 1);
        var preset = list[index];
        TransitionCatalog.ApplyKindDefaults(preset);
        return preset;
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
            MixerApply.Cut(SelectedUnit.Id, TbarPreset().Swap);
            return;
        }
        MixerApply.SetMix(SelectedUnit.Id, mix, TbarPreset());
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

    private void AddTransition_Click(object sender, RoutedEventArgs e)
    {
        _session.Transitions.Add(new TransitionPreset());
        _tbarPresetIndex = _session.Transitions.Count - 1;
        _transitionExpanded.Add(_tbarPresetIndex);
        RebuildTransitions();
    }

    private void RebuildTransitions()
    {
        TransitionPanel.Children.Clear();
        var unit = SelectedUnit;
        var expanded = _transitionExpanded.Where(i => i < _session.Transitions.Count).ToHashSet();
        _transitionExpanded.Clear();
        foreach (var i in expanded)
            _transitionExpanded.Add(i);
        for (var i = 0; i < _session.Transitions.Count; i++)
        {
            var index = i;
            var preset = _session.Transitions[i];
            TransitionCatalog.ApplyKindDefaults(preset);
            var selected = index == _tbarPresetIndex;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            // WINUI: WinUI's default button minimum would raise the WPF heights.
            var fire = new Button { Content = "TAKE", Width = 48, Height = 22, MinHeight = 0, Margin = new Thickness(4, 0, 0, 0), FontSize = 11 };
            fire.Click += (_, e) =>
            {
                _tbarPresetIndex = index;
                FirePreset(preset);
                RebuildTransitions();
            };
            DockPanel.SetDock(fire, Dock.Right);
            row.Children.Add(fire);

            var expander = new Expander
            {
                IsExpanded = _transitionExpanded.Contains(index),
                // The header is a ToggleButton: without this it sizes to its text, so "Cut 1f"
                // and "Fade 30f" end up different widths.
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                // The header toggle sizes to its text otherwise; the centre column is a fixed
                // 260, so one width keeps every preset row identical.
                Width = 176,
                Foreground = ThemeLookup.Brush("TextForeground"),
                Background = ThemeLookup.Brush("PanelBackground"),
                BorderBrush = selected
                    ? BusTheme.PreviewBrush(_session.Settings)
                    : ThemeLookup.Brush("ButtonBorder"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                Header = $"{preset.Label}  {preset.DurationValue}{(preset.DurationUnit == MixerNative.DurationMs ? "ms" : "f")}"
            };

            expander.Expanding += (_, _) => _transitionExpanded.Add(index);
            expander.Collapsed += (_, _) => _transitionExpanded.Remove(index);

            var stack = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            if (preset.Kind == MixerNative.TransitionStinger)
                preset.Kind = MixerNative.TransitionFade;
            stack.Children.Add(BuildTransitionKindGrid(preset, unit, index));
            var duration = new TextBox { Text = preset.DurationValue.ToString(), Margin = new Thickness(0, 0, 0, 4) };
            duration.TextChanged += (_, _) =>
            {
                if (uint.TryParse(duration.Text, out var value) && value > 0)
                    preset.DurationValue = value;
            };
            duration.LostFocus += (_, _) => RebuildTransitions();
            var unitBox = new ComboBox { Margin = new Thickness(0, 0, 0, 4) };
            unitBox.Items.Add(new ComboBoxItem { Content = "Frames", Tag = MixerNative.DurationFrames });
            unitBox.Items.Add(new ComboBoxItem { Content = "Milliseconds", Tag = MixerNative.DurationMs });
            unitBox.SelectedIndex = preset.DurationUnit == MixerNative.DurationMs ? 1 : 0;
            unitBox.SelectionChanged += (_, _) =>
            {
                if (unitBox.SelectedItem is ComboBoxItem item && item.Tag is uint value)
                    preset.DurationUnit = value;
                RebuildTransitions();
            };
            var easing = new ComboBox { Margin = new Thickness(0, 0, 0, 4) };
            easing.Items.Add(new ComboBoxItem { Content = "Linear", Tag = MixerNative.EasingLinear });
            easing.Items.Add(new ComboBoxItem { Content = "EaseIn", Tag = MixerNative.EasingIn });
            easing.Items.Add(new ComboBoxItem { Content = "EaseOut", Tag = MixerNative.EasingOut });
            easing.Items.Add(new ComboBoxItem { Content = "EaseInOut", Tag = MixerNative.EasingInOut });
            easing.Items.Add(new ComboBoxItem { Content = "Smoothstep", Tag = MixerNative.EasingSmoothstep });
            easing.Items.Add(new ComboBoxItem { Content = "Bezier", Tag = MixerNative.EasingBezier });
            easing.SelectedIndex = easing.Items.Cast<ComboBoxItem>().ToList().FindIndex(item => item.Tag is uint tag && tag == preset.Easing);
            if (easing.SelectedIndex < 0)
                easing.SelectedIndex = 0;
            easing.SelectionChanged += (_, _) =>
            {
                if (easing.SelectedItem is ComboBoxItem item && item.Tag is uint value)
                {
                    preset.Easing = value;
                    if (value == MixerNative.EasingBezier && preset.Bezier is null)
                        preset.Bezier = new BezierHandles { X1 = 0.42f, Y1 = 0, X2 = 0.58f, Y2 = 1 };
                    RebuildTransitions();
                }
            };
            var direction = new ComboBox { Margin = new Thickness(0, 0, 0, 4) };
            direction.Items.Add(new ComboBoxItem { Content = "Left", Tag = 0u });
            direction.Items.Add(new ComboBoxItem { Content = "Right", Tag = 1u });
            direction.Items.Add(new ComboBoxItem { Content = "Up", Tag = 2u });
            direction.Items.Add(new ComboBoxItem { Content = "Down", Tag = 3u });
            direction.SelectedIndex = (int)Math.Min(preset.Direction, 3u);
            direction.SelectionChanged += (_, _) =>
            {
                if (direction.SelectedItem is ComboBoxItem item && item.Tag is uint value)
                    preset.Direction = value;
            };
            var swap = new CheckBox { Content = "Swap", IsChecked = preset.Swap, Foreground = ThemeLookup.Brush("TextForeground"), Margin = new Thickness(0, 0, 0, 4) };
            swap.Checked += (_, _) => preset.Swap = true;
            swap.Unchecked += (_, _) => preset.Swap = false;
            var keep = new CheckBox { Content = "Keep Preview Scene", IsChecked = preset.KeepPreview, Foreground = ThemeLookup.Brush("TextForeground"), Margin = new Thickness(0, 0, 0, 4) };
            keep.Checked += (_, _) => preset.KeepPreview = true;
            keep.Unchecked += (_, _) => preset.KeepPreview = false;
            var remove = new Button { Content = "−", Height = 22, MinHeight = 0, Margin = new Thickness(0, 4, 0, 0) };
            remove.Click += (_, _) =>
            {
                _session.Transitions.RemoveAt(index);
                _transitionExpanded.Remove(index);
                _tbarPresetIndex = Math.Clamp(_tbarPresetIndex, 0, Math.Max(0, _session.Transitions.Count - 1));
                RebuildTransitions();
            };
            if (preset.HasDuration)
            {
                stack.Children.Add(new TextBlock { Text = "Duration", FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
                stack.Children.Add(duration);
                stack.Children.Add(unitBox);
            }
            if (preset.HasEasing)
            {
                stack.Children.Add(new TextBlock { Text = "Easing", FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
                stack.Children.Add(easing);
                if (preset.Easing == MixerNative.EasingBezier)
                    stack.Children.Add(BuildBezierEditor(preset));
            }
            if (preset.HasDirection)
            {
                stack.Children.Add(new TextBlock { Text = "Direction", FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
                stack.Children.Add(direction);
            }
            if (preset.HasSoftness)
            {
                var info = TransitionCatalog.Info(preset.Kind);
                stack.Children.Add(new TextBlock { Text = info.SoftnessLabel, FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
                stack.Children.Add(TransitionFloatBox(() => preset.Softness, value => preset.Softness = Math.Clamp(value, 0f, 4f), "0.###"));
            }
            if (preset.HasParam)
            {
                var info = TransitionCatalog.Info(preset.Kind);
                stack.Children.Add(new TextBlock { Text = info.ParamLabel, FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
                stack.Children.Add(TransitionFloatBox(() => preset.Param, value => preset.Param = Math.Max(0f, value), "0.##"));
            }
            stack.Children.Add(swap);
            stack.Children.Add(keep);
            if (preset.HasDipColor)
            {
                stack.Children.Add(new TextBlock { Text = preset.Kind == MixerNative.TransitionPush ? "Fill color" : "Dip color", FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
                stack.Children.Add(ColorPick.Swatch(
                    () => (preset.DipR, preset.DipG, preset.DipB),
                    (r, g, b) =>
                    {
                        preset.DipR = r;
                        preset.DipG = g;
                        preset.DipB = b;
                        preset.DipA = 1;
                    }));
            }
            if (preset.HasCustomWgsl)
            {
                var edit = new Button { Content = string.IsNullOrWhiteSpace(preset.CustomWgsl) ? "Edit WGSL…" : "Edit WGSL (set)", Height = 26, MinHeight = 0, Margin = new Thickness(0, 0, 0, 4) };
                // WINUI: the owner is a constructor argument and ShowDialog is awaited through
                // ModalHost, so the handler is async.
                edit.Click += async (_, _) =>
                {
                    var dialog = new CustomWgslWindow(this, preset.CustomWgsl);
                    if (await ModalHost.ShowAsync(this, dialog) == true)
                    {
                        preset.CustomWgsl = dialog.Wgsl;
                        MixerNative.SetCustomWgsl(unit.Id, dialog.Wgsl);
                        RebuildTransitions();
                    }
                };
                stack.Children.Add(edit);
            }
            stack.Children.Add(remove);
            expander.Content = stack;
            // WINUI: MouseLeftButtonDown became PointerPressed.
            expander.PointerPressed += (_, _) =>
            {
                if (_tbarPresetIndex == index)
                    return;
                _tbarPresetIndex = index;
                RebuildTransitions();
            };
            row.Children.Add(expander);
            TransitionPanel.Children.Add(row);
        }
    }

    private Button TransitionGroupTab(string label, bool on)
    {
        // WINUI: WinUI has no FrameworkElementFactory, so the flat ControlTemplate that WPF
        // built in code is gone and the brushes are set on the button itself. A public
        // Cursor property does not exist either.
        return new Button
        {
            Content = label,
            Height = 20,
            MinHeight = 0,
            FontSize = 11,
            FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(1, 0, 1, 2),
            Padding = new Thickness(2, 0, 2, 0),
            Foreground = ThemeLookup.Brush("TextForeground"),
            Background = ClearBrush,
            BorderBrush = on
                ? BusTheme.PreviewBrush(_session.Settings)
                : ClearBrush,
            BorderThickness = new Thickness(0, 0, 0, 2)
        };
    }

    private Button TransitionPickerButton(string label, bool on)
    {
        return new Button
        {
            Content = label,
            Height = 22,
            MinHeight = 0,
            FontSize = 11,
            Margin = new Thickness(1),
            Padding = new Thickness(2, 0, 2, 0),
            Foreground = ThemeLookup.Brush("TextForeground"),
            Background = ThemeLookup.Brush("PanelBackground"),
            BorderBrush = on
                ? BusTheme.PreviewBrush(_session.Settings)
                : ThemeLookup.Brush("ButtonBorder"),
            BorderThickness = new Thickness(1)
        };
    }

    private UIElement BuildTransitionKindGrid(TransitionPreset preset, MixingUnitEntry unit, int index)
    {
        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        var groups = new UniformGrid { Columns = 4 };
        var kinds = new UniformGrid { Columns = 3, Margin = new Thickness(0, 2, 0, 0) };
        TransitionGroup Current() => _kindMenuGroup.TryGetValue(index, out var stored)
            ? stored
            : TransitionCatalog.Info(preset.Kind).Group;

        void BuildGroups()
        {
            groups.Children.Clear();
            var openGroup = Current();
            foreach (var group in new[] { TransitionGroup.Basic, TransitionGroup.Wipe, TransitionGroup.Motion, TransitionGroup.Shader })
            {
                var captured = group;
                var tab = TransitionGroupTab(TransitionCatalog.GroupName(group), openGroup == group);
                tab.Click += (_, _) =>
                {
                    _kindMenuGroup[index] = captured;
                    // Rebuilding the grid inside its own click removes the button that is
                    // still handling the event; let the click finish first.
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        BuildGroups();
                        BuildKinds();
                    });
                };
                groups.Children.Add(tab);
            }
        }

        void BuildKinds()
        {
            kinds.Children.Clear();
            var openGroup = Current();
            foreach (var item in TransitionCatalog.All.Where(item => item.Group == openGroup))
            {
                var kind = item.Kind;
                var button = TransitionPickerButton(item.Label, preset.Kind == kind);
                button.Tag = kind;
                button.Click += (_, _) =>
                {
                    preset.Kind = kind;
                    preset.Softness = TransitionCatalog.DefaultSoftness(kind);
                    preset.Param = TransitionCatalog.DefaultParam(kind);
                    var duration = TransitionCatalog.DefaultDurationValue(kind);
                    if (duration > 0)
                        preset.DurationValue = duration;
                    var direction = TransitionCatalog.DefaultDirection(kind);
                    if (direction.HasValue)
                        preset.Direction = direction.Value;
                    _kindMenuGroup[index] = item.Group;
                    if (kind == MixerNative.TransitionCustom && string.IsNullOrWhiteSpace(preset.CustomWgsl))
                    {
                        preset.CustomWgsl = CustomWgslWindow.WgslTemplate;
                        MixerNative.SetCustomWgsl(unit.Id, preset.CustomWgsl);
                    }
                    RebuildTransitions();
                };
                kinds.Children.Add(button);
            }
        }

        BuildGroups();
        BuildKinds();
        root.Children.Add(groups);
        root.Children.Add(kinds);
        return root;
    }

    private StackPanel BuildBezierEditor(TransitionPreset preset)
    {
        preset.Bezier ??= new BezierHandles { X1 = 0.42f, Y1 = 0, X2 = 0.58f, Y2 = 1 };
        var panel = new StackPanel();
        // WINUI: WinUI has no WrapPanel in the framework, so the host's own one is used.
        var presets = new WrapPanel();
        void Add(string label, float x1, float y1, float x2, float y2)
        {
            var button = new Button { Content = label, Height = 22, MinHeight = 0, Margin = new Thickness(0, 0, 4, 4) };
            button.Click += (_, _) =>
            {
                preset.Bezier = new BezierHandles { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
                RebuildTransitions();
            };
            presets.Children.Add(button);
        }
        Add("Ease", 0.25f, 0.1f, 0.25f, 1);
        Add("In", 0.42f, 0, 1, 1);
        Add("Out", 0, 0, 0.58f, 1);
        Add("In Out", 0.42f, 0, 0.58f, 1);
        panel.Children.Add(presets);
        panel.Children.Add(new TextBlock { Text = "X1", FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
        panel.Children.Add(TransitionFloatBox(() => preset.Bezier!.X1, value => preset.Bezier!.X1 = Math.Clamp(value, 0f, 1f), "0.###"));
        panel.Children.Add(new TextBlock { Text = "Y1", FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
        panel.Children.Add(TransitionFloatBox(() => preset.Bezier!.Y1, value => preset.Bezier!.Y1 = value, "0.###"));
        panel.Children.Add(new TextBlock { Text = "X2", FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
        panel.Children.Add(TransitionFloatBox(() => preset.Bezier!.X2, value => preset.Bezier!.X2 = Math.Clamp(value, 0f, 1f), "0.###"));
        panel.Children.Add(new TextBlock { Text = "Y2", FontSize = 11, Foreground = ThemeLookup.Brush("DimForeground") });
        panel.Children.Add(TransitionFloatBox(() => preset.Bezier!.Y2, value => preset.Bezier!.Y2 = value, "0.###"));
        return panel;
    }

    private static EivizCurve SlotCurve(OverlaySlot slot)
    {
        var bezier = slot.Bezier;
        return new EivizCurve
        {
            Kind = slot.Easing,
            X1 = bezier?.X1 ?? 0,
            Y1 = bezier?.Y1 ?? 0,
            X2 = bezier?.X2 ?? 1,
            Y2 = bezier?.Y2 ?? 1
        };
    }

    private static TextBox TransitionFloatBox(Func<float> get, Action<float> set, string format)
    {
        var box = new TextBox { Text = get().ToString(format), Margin = new Thickness(0, 0, 0, 4) };
        void Apply()
        {
            if (float.TryParse(box.Text, out var value))
                set(value);
        }
        box.TextChanged += (_, _) => Apply();
        NumericDrag.AttachBox(box, 80f, Apply, Apply, format);
        return box;
    }

    private void OpenStream_Click(object sender, RoutedEventArgs e) => _ = OpenSettings(3);

    internal void RebuildStreamToggles()
    {
        StreamTogglePanel.Children.Clear();
        _streamStrips.Clear();
        var locked = OnAirLock.Active;
        foreach (var output in _session.Outputs)
        {
            if (output.Transport != OutputTransport.Rtmp)
                continue;
            var strip = new OverlayStrip(string.IsNullOrWhiteSpace(output.Name) ? "Stream" : output.Name, output.Enabled, on =>
            {
                if (RejectIfOnAirLock())
                {
                    RebuildStreamToggles();
                    return;
                }
                output.Enabled = on;
                if (!on)
                    _streamDownSince.Remove(output.Id);
                SessionStore.Publish(_session);
            });
            strip.IsHitTestVisible = !locked;
            strip.Opacity = locked ? 0.5 : 1.0;
            _streamStrips[output.Id] = strip;
            StreamTogglePanel.Children.Add(strip);
        }
        RefreshStreamLamps(force: true);
    }

    internal void RefreshStreamLamps(bool force = false)
    {
        if (HostRole.IsRemote)
            return;
        if (!force)
        {
            if (++_streamLampTick < 10)
                return;
            _streamLampTick = 0;
        }
        foreach (var output in _session.Outputs)
        {
            if (output.Transport != OutputTransport.Rtmp)
                continue;
            if (!_streamStrips.TryGetValue(output.Id, out var strip))
                continue;
            if (!output.Enabled)
            {
                strip.SetLamp(StripLamp.Off, null);
                _streamDownSince.Remove(output.Id);
                continue;
            }
            var (lamp, tip) = ReadStreamLamp(output);
            strip.SetLamp(lamp, tip);
        }
    }

    (StripLamp Lamp, string? Tip) ReadStreamLamp(OutputEntry output)
    {
        uint connected = 0, bitrate = 0, threads = 0, lag = 0, fps = 0;
        ulong frames = 0, dropped = 0;
        var message = new byte[256];
        int code;
        var encoder = output.StreamEncoderId >= 0x0006_0000
            ? output.StreamEncoderId
            : 0x0006_0000 | output.StreamEncoderId;
        unsafe
        {
            fixed (byte* text = message)
            {
                code = MixerNative.StreamDestinationStats(
                    encoder,
                    output.Id,
                    &connected,
                    &frames,
                    &dropped,
                    &bitrate,
                    &threads,
                    &lag,
                    &fps,
                    text,
                    (nuint)message.Length);
            }
        }
        if (code == MixerNative.ErrNotSupportedPlan)
        {
            var caps = MixerNative.QueryCapabilities();
            var fpsLimit = caps.RtmpMaxFpsDen == 1
                ? $"{caps.RtmpMaxFpsNum}" : $"{caps.RtmpMaxFpsNum}/{caps.RtmpMaxFpsDen}";
            return (StripLamp.Fault, Loc.Format("status.streamPlanLimit",
                caps.RtmpMaxWidth, caps.RtmpMaxHeight, fpsLimit));
        }
        var detail = MessageText(message);
        if (code == 0 && connected != 0)
        {
            _streamDownSince.Remove(output.Id);
            var encoderFps = _session.StreamEncoders.FirstOrDefault(item => item.Id == output.StreamEncoderId);
            var target = encoderFps is { FpsDen: > 0 }
                ? (uint)((ulong)encoderFps.FpsNum * 1000 / encoderFps.FpsDen)
                : 0;
            var slow = lag >= 400 || (fps > 0 && target > 0 && fps * 100 < target * 85);
            if (!slow)
                return (StripLamp.On, null);
            return (StripLamp.Warn, Loc.Format("status.streamSlow", fps / 1000.0, target / 1000.0, lag, dropped));
        }
        if (!_streamDownSince.ContainsKey(output.Id))
            _streamDownSince[output.Id] = DateTime.UtcNow;
        var downFor = DateTime.UtcNow - _streamDownSince[output.Id];
        if (!string.IsNullOrWhiteSpace(detail) || downFor >= TimeSpan.FromSeconds(3))
            return (StripLamp.Fault, string.IsNullOrWhiteSpace(detail) ? Loc.T("status.streamFault") : detail);
        return (StripLamp.Warn, Loc.T("status.streamConnecting"));
    }

    static string MessageText(byte[] message)
    {
        var end = Array.IndexOf(message, (byte)0);
        if (end < 0)
            end = message.Length;
        return Encoding.UTF8.GetString(message, 0, end).Trim();
    }

    internal void RebuildOverlayToggles()
    {
        OverlayTogglePanel.Children.Clear();
        var unit = SelectedUnit;
        if (_session.Overlays.Count == 0)
            return;
        foreach (var slot in _session.Overlays)
        {
            var name = slot.DisplayName(_session);
            var on = unit.OverlaysOnAir.Contains(slot.Id);
            OverlayTogglePanel.Children.Add(new OverlayStrip(name, on, enabled =>
            {
                ToggleOverlay(unit, slot, enabled);
            }));
        }
    }

    internal void PushAuxFor(MixingUnitEntry unit) =>
        MixerApply.PushOverlays(_session, unit);

    static void SetOverlayOn(MixingUnitEntry unit, OverlaySlot slot, bool on)
    {
        if (on)
        {
            if (!unit.OverlaysOnAir.Contains(slot.Id))
                unit.OverlaysOnAir.Add(slot.Id);
            return;
        }
        unit.OverlaysOnAir.Remove(slot.Id);
    }

    internal void ToggleOverlay(MixingUnitEntry unit, OverlaySlot slot, bool enabled)
    {
        var frames = _session.Settings.FramesFor(slot.DurationValue, slot.DurationUnit);
        var ms = _session.Settings.WallMs(frames);
        if (Application.Current is App { Backend.IsRemote: true } remoteApp)
        {
            SetOverlayOn(unit, slot, enabled);
            remoteApp.Backend.OverlayAuto(unit.Id, slot.Id, ms, enabled);
            NotifyOverlayUi();
            return;
        }
        var desc = new OverlayDesc
        {
            SourceId = slot.SceneGpuId,
            Rect = new Interop.Rect { X = slot.X, Y = slot.Y, Width = slot.Width, Height = slot.Height },
            Crop = new Interop.Rect { X = slot.CropX, Y = slot.CropY, Width = slot.CropWidth, Height = slot.CropHeight },
            Opacity = slot.Opacity,
            Z = slot.Z,
            AudioFollow = slot.AudioFollow ? 1u : 0u,
            Hidden = slot.Hidden ? 1u : 0u
        };
        if (slot.TransitionKind == MixerNative.TransitionCut || ms <= 1)
        {
            SetOverlayOn(unit, slot, enabled);
            PushAuxFor(unit);
            NotifyOverlayUi();
            return;
        }
        if (enabled)
        {
            SetOverlayOn(unit, slot, true);
            PushAuxFor(unit);
            unsafe
            {
                var curve = SlotCurve(slot);
            MixerNative.OverlayAuto(unit.Id, 1u, frames, &desc, &curve);
            }
            NotifyOverlayUi();
            return;
        }

        SetOverlayOn(unit, slot, false);
        NotifyOverlayUi();
        SetOverlayOn(unit, slot, true);
        PushAuxFor(unit);
        unsafe
        {
            var curve = SlotCurve(slot);
            MixerNative.OverlayAuto(unit.Id, 0u, frames, &desc, &curve);
        }
        SetOverlayOn(unit, slot, false);
        var delay = TimeSpan.FromMilliseconds(ms);
        // WINUI: Dispatcher.InvokeAsync became DispatcherQueue.TryEnqueue.
        DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.Delay(delay);
            PushAuxFor(unit);
            NotifyOverlayUi();
        });
    }

    internal void NotifyOverlayUi()
    {
        // WINUI: Dispatcher.BeginInvoke became DispatcherQueue.TryEnqueue.
        DispatcherQueue.TryEnqueue(() =>
        {
            RebuildOverlayToggles();
            RebuildStreamToggles();
            foreach (var switcher in _switchers.Values)
                switcher.RebuildOverlays();
            _overlay?.RefreshEnabled();
        });
    }

    private void OpenOverlay_Click(object sender, RoutedEventArgs e) =>
        OpenOverlayFor(SelectedUnit);

    internal void OpenOverlayFor(MixingUnitEntry unit)
    {
        if (_overlay is not null)
        {
            _overlay.Reload(unit);
            _overlay.Activate();
            return;
        }
        if (!HostRole.IsRemote && !FlipBudget.TryOpen(1, this))
            return;
        // WINUI: the owner is a constructor argument (WPF set the Owner property) and a
        // modeless window is shown with Activate.
        _overlay = new OverlayWindow(_session, unit, this);
        _overlay.Closed += (_, _) =>
        {
            _overlay = null;
            RebuildOverlayToggles();
            RebuildStreamToggles();
            foreach (var switcher in _switchers.Values)
                switcher.RebuildOverlays();
        };
        _overlay.Activate();
    }

    internal void EditSceneFromSwitcher(SceneEntry scene) => _ = OpenSceneEditor(scene);

}