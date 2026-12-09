using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using CommunityToolkit.WinUI.Controls;
using Windows.System;
using Eiviz.Host;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;
using Color = Windows.UI.Color;
using Point = Windows.Foundation.Point;

namespace Eiviz.Host.Dialogs;

public partial class OverlayWindow : Window
{
    // The live document: App.ReplaceDocument swaps the Session object whenever the mixer reports a change, so a window that keeps the instance it was opened with writes its edits back into an outdated copy.
    private Session _session => ((App)Application.Current).Session;
    private readonly Window? _owner;
    private MixingUnitEntry _unit;
    private OverlaySlot? _selected;
    private bool _dragging;
    private bool _resizing;
    private bool _cropping;
    private bool _cropLeft;
    private bool _cropRight;
    private bool _cropUp;
    private bool _cropDown;
    private Point _last;
    private float _grabX;
    private float _grabY;
    private float? _snapX;
    private float? _snapY;
    private bool _suppress;
    private bool _loaded;
    private DateTime _lastGpuPush;

    public OverlayWindow(Session session, MixingUnitEntry unit, Window? owner)
    {
        InitializeComponent();
        _owner = owner;
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 1400, 720);
        HostWindows.CenterOnOwner(this, owner);
        PreviewHost.OwnerWindow = this;
        LayoutSnapButton.Content = "🧲";
        ToolTipService.SetToolTip(LayoutSnapButton, $"{Loc.T("editor.layoutSnap")}\n{Loc.T("editor.layoutSnapHelp")}");

        _unit = unit;
        AddKindBox.SelectedIndex = 0;
        FillAddSources();
        Title = $"Overlays — {unit.Name}";
        PreviewAspect.RatioWidth = unit.Width;
        PreviewAspect.RatioHeight = unit.Height;
        WireCanvas.Width = unit.Width;
        WireCanvas.Height = unit.Height;
        ClipWireCanvas();
        WireLabel.Text = $"Wireframe ({unit.Width}x{unit.Height})";
        if (!App.IsRemote)
            PreviewHost.RetargetUnit(unit.Id, MixerNative.OutputProgram);
        RootGrid.Loaded += (_, _) =>
        {
            _loaded = true;
            _session.Overlays.Sort((a, b) => b.Z.CompareTo(a.Z));
            NormalizeOrder();
            RefreshList();
            AttachDrags();
            ListReorder.Attach(SlotList, MoveSlot);
        };
        Closed += (_, _) => PreviewHost.ReleaseNative();
    }

    internal void RefreshEnabled() => RefreshList();

    public void Reload(MixingUnitEntry unit)
    {
        _unit = unit;
        Title = $"Overlays — {unit.Name}";
        PreviewAspect.RatioWidth = unit.Width;
        PreviewAspect.RatioHeight = unit.Height;
        WireCanvas.Width = unit.Width;
        WireCanvas.Height = unit.Height;
        ClipWireCanvas();
        WireLabel.Text = $"Wireframe ({unit.Width}x{unit.Height})";
        if (!App.IsRemote)
            PreviewHost.RetargetUnit(unit.Id, MixerNative.OutputProgram);
        _selected = _session.Overlays.FirstOrDefault();
        RefreshList();
    }

    private float WidthPx => _unit.Width;
    private float HeightPx => _unit.Height;

    // WINUI: WinUI has no ClipToBounds, so the wireframe canvas clips its children with a
    // rectangle of its own size, as the WPF canvas did.
    private void ClipWireCanvas() =>
        WireCanvas.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(0, 0, WireCanvas.Width, WireCanvas.Height)
        };

    private void AttachDrags()
    {
        void Bind(FrameworkElement handle, TextBox box, float scale, string format = "0.#")
        {
            void Preview() => ApplyNumeric(false, box);
            void Commit() => ApplyNumeric(true, box);
            NumericDrag.Attach(handle, box, scale, Preview, Commit, format);
            NumericDrag.AttachBox(box, scale, Preview, Commit, format);
        }
        Bind(PosXLabel, XBox, 2);
        Bind(PosYLabel, YBox, 2);
        Bind(SizeXLabel, WBox, 2);
        Bind(SizeYLabel, HBox, 2);
        Bind(CropXLabel, CropXBox, 2);
        Bind(CropYLabel, CropYBox, 2);
        Bind(CropWLabel, CropWBox, 2);
        Bind(CropHLabel, CropHBox, 2);
        Bind(OpLabel, OpBox, 400, "0.###");
    }

    private bool OnAir(OverlaySlot slot) => _unit.OverlaysOnAir.Contains(slot.Id);

    /// <summary>
    /// Re-resolves the slot and the unit this window opened with against the document
    /// that is live now. The document is replaced whenever the mixer reports a change,
    /// and an object from the old copy is no longer in it: edits to it would reach
    /// neither the mixer nor the saved file.
    /// </summary>
    private void EnsureLive()
    {
        if (_unit is not null && !_session.Units.Contains(_unit))
            _unit = _session.Units.FirstOrDefault(item => item.Id == _unit.Id) ?? _unit;
        if (_selected is not null && !_session.Overlays.Contains(_selected))
            _selected = _session.Overlays.FirstOrDefault(slot => slot.Id == _selected.Id) ?? _selected;
    }

    private void Push()
    {
        EnsureLive();
        if (Application.Current is App { Backend.IsRemote: true } && _selected is not null)
        {
            if (_owner is MainWindow remote)
                remote.RemoteMutate(MutationJson.UpsertOverlay(_selected), Loc.T("chrome.overlay"), reloadDocument: false);
        }
        else
        {
            foreach (var unit in _session.Units)
                MixerApply.PushOverlays(_session, unit);
        }
        if (_owner is MainWindow main)
            main.RebuildOverlayToggles();
    }

    private void NormalizeOrder()
    {
        for (var i = 0; i < _session.Overlays.Count; i++)
            _session.Overlays[i].Z = _session.Overlays.Count - 1 - i;
    }

    private bool MoveSlot(int from, int to)
    {
        if (from < 0 || from >= _session.Overlays.Count)
            return false;
        to = Math.Clamp(to, 0, _session.Overlays.Count);
        if (to == from || to == from + 1)
            return false;
        var slot = _session.Overlays[from];
        _session.Overlays.RemoveAt(from);
        if (to > from)
            to--;
        _session.Overlays.Insert(to, slot);
        _selected = slot;
        NormalizeOrder();
        RefreshList();
        Push();
        return true;
    }

    private void RefreshList()
    {
        _suppress = true;
        SlotList.Items.Clear();
        foreach (var slot in _session.Overlays)
            SlotList.Items.Add(BuildSlotRow(slot));
        if (_selected is not null)
        {
            var index = _session.Overlays.IndexOf(_selected);
            if (index >= 0)
                SlotList.SelectedIndex = index;
        }
        else if (_session.Overlays.Count > 0)
        {
            _selected = _session.Overlays[0];
            SlotList.SelectedIndex = 0;
        }
        _suppress = false;
        DrawWireframe();
        FillFields();
        UpdatePreview();
    }

    private DockPanel BuildSlotRow(OverlaySlot slot)
    {
        var audio = new Button
        {
            Content = slot.AudioFollow ? "🔊" : "🔇",
            Width = 26,
            Height = 22,
            Padding = new Thickness(0),
            Tag = slot
        };
        var lockBtn = new Button
        {
            Content = slot.Locked ? "🔒" : "🔓",
            Width = 26,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            Tag = slot
        };
        // WINUI: WinUI exposes the tool tip through ToolTipService.
        ToolTipService.SetToolTip(audio, "Audio Follow");
        ToolTipService.SetToolTip(lockBtn, "Lock");
        OnOffLook.Apply(audio, slot.AudioFollow);
        OnOffLook.Apply(lockBtn, slot.Locked);
        audio.Click += SlotAudio_Click;
        lockBtn.Click += SlotLock_Click;
        DockPanel.SetDock(audio, Dock.Left);
        DockPanel.SetDock(lockBtn, Dock.Left);
        var name = new TextBlock
        {
            Text = $"{_session.Overlays.IndexOf(slot) + 1}. {slot.DisplayName(_session)}",
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = OnAir(slot) ? new SolidColorBrush(Colors.White) : new SolidColorBrush(Color.FromArgb(255, 0x88, 0x88, 0x88))
        };
        var row = new DockPanel { Tag = slot, LastChildFill = true };
        row.Children.Add(audio);
        row.Children.Add(lockBtn);
        row.Children.Add(name);
        return row;
    }

    private void DrawWireframe()
    {
        WireCanvas.Children.Clear();
        var hues = new[]
        {
            Color.FromArgb(255, 0xE8, 0x77, 0x22),
            Color.FromArgb(255, 0x42, 0xA5, 0xF5),
            Color.FromArgb(255, 0x66, 0xBB, 0x6A),
            Color.FromArgb(255, 0xAB, 0x47, 0xBC),
            Color.FromArgb(255, 0xEF, 0x53, 0x50)
        };
        for (var i = _session.Overlays.Count - 1; i >= 0; i--)
        {
            var slot = _session.Overlays[i];
            var color = hues[i % hues.Length];
            if (!OnAir(slot))
                color = Color.FromArgb(255, 0x55, 0x55, 0x55);
            var rect = new Rectangle
            {
                Width = Math.Max(8, slot.Width * WireCanvas.Width),
                Height = Math.Max(8, slot.Height * WireCanvas.Height),
                Stroke = new SolidColorBrush(color),
                StrokeThickness = ReferenceEquals(slot, _selected) ? 4 : 2,
                Fill = new SolidColorBrush(Color.FromArgb(OnAir(slot) ? (byte)40 : (byte)20, color.R, color.G, color.B)),
                Tag = slot
            };
            // WINUI: a null dash array is not a solid stroke in WinUI; leave the property unset.
            if (!OnAir(slot))
                rect.StrokeDashArray = new DoubleCollection { 4, 3 };
            Canvas.SetLeft(rect, slot.X * WireCanvas.Width);
            Canvas.SetTop(rect, slot.Y * WireCanvas.Height);
            WireCanvas.Children.Add(rect);
            var cropW = Math.Clamp(slot.CropWidth, 0.01f, 1f);
            var cropH = Math.Clamp(slot.CropHeight, 0.01f, 1f);
            var cropX = Math.Clamp(slot.CropX, 0f, 1f - cropW);
            var cropY = Math.Clamp(slot.CropY, 0f, 1f - cropH);
            if (cropX > 0.001f || cropY > 0.001f || cropW < 0.999f || cropH < 0.999f)
            {
                var crop = new Rectangle
                {
                    Width = Math.Max(4, rect.Width * cropW),
                    Height = Math.Max(4, rect.Height * cropH),
                    Stroke = new SolidColorBrush(color),
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 3, 2 },
                    Fill = new SolidColorBrush(Colors.Transparent),
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(crop, Canvas.GetLeft(rect) + rect.Width * cropX);
                Canvas.SetTop(crop, Canvas.GetTop(rect) + rect.Height * cropY);
                WireCanvas.Children.Add(crop);
            }
            var label = new TextBlock
            {
                Text = (i + 1).ToString(),
                Foreground = new SolidColorBrush(Colors.White),
                FontWeight = FontWeights.Bold,
                FontSize = 28,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(label, Canvas.GetLeft(rect) + 8);
            Canvas.SetTop(label, Canvas.GetTop(rect) + 4);
            WireCanvas.Children.Add(label);
            if (ReferenceEquals(slot, _selected) && !slot.Locked)
            {
                var handle = new Rectangle
                {
                    Width = 16,
                    Height = 16,
                    Fill = new SolidColorBrush(color),
                    Tag = "handle"
                };
                Canvas.SetLeft(handle, Canvas.GetLeft(rect) + rect.Width - 16);
                Canvas.SetTop(handle, Canvas.GetTop(rect) + rect.Height - 16);
                WireCanvas.Children.Add(handle);
            }
        }
    }

    private void WriteCropBoxes()
    {
        if (_selected is null)
            return;
        WriteInsetBoxes(_selected);
    }

    private void WriteInsetBoxes(OverlaySlot slot)
    {
        CropInsets.FromRect(slot.CropX, slot.CropY, slot.CropWidth, slot.CropHeight, out var left, out var up, out var right, out var down);
        CropXBox.Text = (left * WidthPx).ToString("0.#");
        CropYBox.Text = (up * HeightPx).ToString("0.#");
        CropWBox.Text = (right * WidthPx).ToString("0.#");
        CropHBox.Text = (down * HeightPx).ToString("0.#");
    }

    private void FillFields()
    {
        if (_selected is null)
            return;
        _suppress = true;
        SourceKindBox.SelectedIndex = _selected.SourceKind == OverlaySourceKind.Input ? 1 : 0;
        FillSourceBox();
        XBox.Text = (_selected.X * WidthPx).ToString("0.#");
        YBox.Text = (_selected.Y * HeightPx).ToString("0.#");
        WBox.Text = (_selected.Width * WidthPx).ToString("0.#");
        HBox.Text = (_selected.Height * HeightPx).ToString("0.#");
        WriteInsetBoxes(_selected);
        OpBox.Text = _selected.Opacity.ToString("0.###");
        LinkBox.IsChecked = _selected.SizeLinked;
        KindBox.SelectedIndex = _selected.TransitionKind == MixerNative.TransitionCut ? 0 : 1;
        DurationBox.Text = _selected.DurationValue.ToString();
        DurationUnitBox.SelectedIndex = _selected.DurationUnit == MixerNative.DurationMs ? 1 : 0;
        var edit = !_selected.Locked;
        XBox.IsEnabled = edit;
        YBox.IsEnabled = edit;
        WBox.IsEnabled = edit;
        HBox.IsEnabled = edit;
        CropXBox.IsEnabled = edit;
        CropYBox.IsEnabled = edit;
        CropWBox.IsEnabled = edit;
        CropHBox.IsEnabled = edit;
        LinkBox.IsEnabled = edit;
        OpBox.IsEnabled = edit;
        SourceKindBox.IsEnabled = edit;
        SourceBox.IsEnabled = edit;
        _suppress = false;
    }

    private void FillAddSources()
    {
        var kind = AddKindBox.SelectedIndex == 1 ? OverlaySourceKind.Input : OverlaySourceKind.Scene;
        AddSourceBox.ItemsSource = kind == OverlaySourceKind.Input
            ? _session.Inputs
            : (System.Collections.IEnumerable)_session.Scenes;
        if (AddSourceBox.Items.Count > 0)
            AddSourceBox.SelectedIndex = 0;
    }

    private void FillSourceBox()
    {
        if (_selected is null)
            return;
        SourceBox.ItemsSource = _selected.SourceKind == OverlaySourceKind.Input
            ? _session.Inputs
            : (System.Collections.IEnumerable)_session.Scenes;
        SourceBox.SelectedItem = _selected.SourceKind == OverlaySourceKind.Input
            ? _session.Inputs.FirstOrDefault(item => item.Id == _selected.SceneGpuId)
            : _session.Scenes.FirstOrDefault(item => item.GpuId == _selected.SceneGpuId);
    }

    private void UpdatePreview() => PreviewHost.RefreshSize();

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var kind = AddKindBox.SelectedIndex == 1 ? OverlaySourceKind.Input : OverlaySourceKind.Scene;
        var id = kind == OverlaySourceKind.Input
            ? (AddSourceBox.SelectedItem as InputEntry)?.Id ?? _session.Inputs.FirstOrDefault()?.Id ?? 0UL
            : (AddSourceBox.SelectedItem as SceneEntry)?.GpuId ?? _session.Scenes.FirstOrDefault()?.GpuId ?? 0UL;
        var slot = new OverlaySlot { Id = _session.NextOverlayId++, SourceKind = kind, SceneGpuId = id };
        _session.Overlays.Insert(0, slot);
        _selected = slot;
        NormalizeOrder();
        RefreshList();
        Push();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
            return;
        var removed = _selected;
        foreach (var unit in _session.Units)
            unit.OverlaysOnAir.Remove(removed.Id);
        _session.Overlays.Remove(removed);
        _selected = _session.Overlays.FirstOrDefault();
        NormalizeOrder();
        RefreshList();
        if (Application.Current is App { Backend.IsRemote: true } && _owner is MainWindow remote)
            remote.RemoteMutate(MutationJson.DeleteOverlay(removed.Id), Loc.T("chrome.overlay"), reloadDocument: false);
        else
            Push();
    }

    private void ZUp_Click(object sender, RoutedEventArgs e) => ShiftDisplay(-1);

    private void ZDown_Click(object sender, RoutedEventArgs e) => ShiftDisplay(1);

    private void ShiftDisplay(int delta)
    {
        if (_selected is null)
            return;
        var index = _session.Overlays.IndexOf(_selected);
        var target = index + delta;
        if (target < 0 || target >= _session.Overlays.Count)
            return;
        (_session.Overlays[index], _session.Overlays[target]) = (_session.Overlays[target], _session.Overlays[index]);
        NormalizeOrder();
        RefreshList();
        Push();
    }

    private void SlotList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
            return;
        if (SlotList.SelectedItem is FrameworkElement { Tag: OverlaySlot slot })
            _selected = slot;
        else if (SlotList.SelectedIndex >= 0 && SlotList.SelectedIndex < _session.Overlays.Count)
            _selected = _session.Overlays[SlotList.SelectedIndex];
        else
            return;
        DrawWireframe();
        FillFields();
    }

    private void SlotAudio_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: OverlaySlot slot })
            return;
        slot.AudioFollow = !slot.AudioFollow;
        _selected = slot;
        RefreshList();
        Push();
    }

    private void Link_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
            return;
        _selected.SizeLinked = LinkBox.IsChecked == true;
    }

    private void AddKind_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded)
            return;
        FillAddSources();
    }

    private void SourceKind_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || _selected is null || _selected.Locked)
            return;
        var kind = SourceKindBox.SelectedIndex == 1 ? OverlaySourceKind.Input : OverlaySourceKind.Scene;
        if (_selected.SourceKind == kind)
            return;
        _selected.SourceKind = kind;
        _selected.SceneGpuId = kind == OverlaySourceKind.Input
            ? _session.Inputs.FirstOrDefault()?.Id ?? 0UL
            : _session.Scenes.FirstOrDefault()?.GpuId ?? 0UL;
        RefreshList();
        Push();
        UpdatePreview();
    }

    private void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || _selected is null || _selected.Locked)
            return;
        if (_selected.SourceKind == OverlaySourceKind.Input && SourceBox.SelectedItem is InputEntry input)
            _selected.SceneGpuId = input.Id;
        else if (_selected.SourceKind == OverlaySourceKind.Scene && SourceBox.SelectedItem is SceneEntry scene)
            _selected.SceneGpuId = scene.GpuId;
        else
            return;
        RefreshList();
        Push();
        UpdatePreview();
    }

    private void SlotLock_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: OverlaySlot slot })
            return;
        slot.Locked = !slot.Locked;
        _selected = slot;
        RefreshList();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _selected.Locked)
            return;
        _selected.ResetLayout();
        RefreshList();
        Push();
    }

    private void KindBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || _selected is null || KindBox.SelectedItem is not ComboBoxItem item)
            return;
        _selected.TransitionKind = ParseComboTag(item.Tag, MixerNative.TransitionFade);
        Push();
    }

    private void DurationUnit_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || _selected is null || DurationUnitBox.SelectedItem is not ComboBoxItem item)
            return;
        _selected.DurationUnit = ParseComboTag(item.Tag, MixerNative.DurationFrames);
        Push();
    }

    private static uint ParseComboTag(object? tag, uint fallback)
    {
        switch (tag)
        {
            case string text when uint.TryParse(text, out var parsed):
                return parsed;
            case uint value:
                return value;
            case int value when value >= 0:
                return (uint)value;
            default:
                try
                {
                    return Convert.ToUInt32(tag);
                }
                catch
                {
                    return fallback;
                }
        }
    }

    private void Duration_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
            return;
        if (uint.TryParse(DurationBox.Text, out var value) && value > 0)
            _selected.DurationValue = value;
        Push();
    }

    private void Numeric_LostFocus(object sender, RoutedEventArgs e) => ApplyNumeric(true, sender);

    private void ApplyNumeric(bool push, object? sender)
    {
        EnsureLive();
        if (_selected is null || _selected.Locked)
            return;
        if (float.TryParse(XBox.Text, out var x)) _selected.X = x / WidthPx;
        if (float.TryParse(YBox.Text, out var y)) _selected.Y = y / HeightPx;
        var fromW = ReferenceEquals(sender, WBox);
        var fromH = ReferenceEquals(sender, HBox);
        if (fromW && float.TryParse(WBox.Text, out var w))
        {
            var width = Math.Max(1f, w) / WidthPx;
            if (_selected.SizeLinked && _selected.Width > 0)
                _selected.Height = width * (_selected.Height / _selected.Width);
            _selected.Width = width;
        }
        else if (fromH && float.TryParse(HBox.Text, out var h))
        {
            var height = Math.Max(1f, h) / HeightPx;
            if (_selected.SizeLinked && _selected.Height > 0)
                _selected.Width = height * (_selected.Width / _selected.Height);
            _selected.Height = height;
        }
        else
        {
            if (float.TryParse(WBox.Text, out var bothW))
                _selected.Width = Math.Max(1f, bothW) / WidthPx;
            if (float.TryParse(HBox.Text, out var bothH))
                _selected.Height = Math.Max(1f, bothH) / HeightPx;
        }
        if (ReferenceEquals(sender, CropXBox) && float.TryParse(CropXBox.Text, out var cx))
            _selected.SetCropInset(CropEdit.Left, cx / WidthPx);
        else if (ReferenceEquals(sender, CropYBox) && float.TryParse(CropYBox.Text, out var cy))
            _selected.SetCropInset(CropEdit.Up, cy / HeightPx);
        else if (ReferenceEquals(sender, CropWBox) && float.TryParse(CropWBox.Text, out var cw))
            _selected.SetCropInset(CropEdit.Right, cw / WidthPx);
        else if (ReferenceEquals(sender, CropHBox) && float.TryParse(CropHBox.Text, out var ch))
            _selected.SetCropInset(CropEdit.Down, ch / HeightPx);
        else
        {
            CropInsets.FromRect(_selected.CropX, _selected.CropY, _selected.CropWidth, _selected.CropHeight, out var left, out var up, out var right, out var down);
            if (float.TryParse(CropXBox.Text, out var allCx)) left = allCx / WidthPx;
            if (float.TryParse(CropYBox.Text, out var allCy)) up = allCy / HeightPx;
            if (float.TryParse(CropWBox.Text, out var allCw)) right = allCw / WidthPx;
            if (float.TryParse(CropHBox.Text, out var allCh)) down = allCh / HeightPx;
            _selected.SetCropInset(CropEdit.Left, left);
            _selected.SetCropInset(CropEdit.Up, up);
            _selected.SetCropInset(CropEdit.Right, right);
            _selected.SetCropInset(CropEdit.Down, down);
        }
        if (float.TryParse(OpBox.Text, out var op)) _selected.Opacity = Math.Clamp(op, 0, 1);
        DrawWireframe();
        WriteCropBoxes();
        if (push)
        {
            FillFields();
            Push();
        }
        else
        {
            if (fromW)
                HBox.Text = (_selected.Height * HeightPx).ToString("0.#");
            else if (fromH)
                WBox.Text = (_selected.Width * WidthPx).ToString("0.#");
            if (DateTime.UtcNow - _lastGpuPush >= TimeSpan.FromMilliseconds(50))
            {
                _lastGpuPush = DateTime.UtcNow;
                Push();
            }
        }
    }

    private void WireCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // WINUI: PointerPressed also reports the right button; the WPF handler was
        // left-button only and the context menu is handled by RightTapped.
        var point = e.GetCurrentPoint(WireCanvas);
        if (!point.Properties.IsLeftButtonPressed)
            return;
        var pos = point.Position;
        _last = pos;
        _snapX = null;
        _snapY = null;
        // WINUI: Keyboard.Modifiers is gone; the pointer event carries the modifiers.
        var alt = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Menu);
        if (e.OriginalSource is Rectangle { Tag: "handle" } && _selected is { Locked: false } && !alt)
        {
            _resizing = true;
            _dragging = false;
            _cropping = false;
            WireCanvas.CapturePointer(e.Pointer);
            return;
        }
        var hit = HitSlot(pos);
        _selected = hit;
        _cropping = false;
        _resizing = false;
        _dragging = false;
        if (hit is { Locked: false } && alt && TryBeginCrop(hit, pos))
        {
            _cropping = true;
            WireCanvas.CapturePointer(e.Pointer);
        }
        else if (hit is { Locked: false })
        {
            _dragging = true;
            _grabX = (float)(pos.X / WireCanvas.Width) - hit.X;
            _grabY = (float)(pos.Y / WireCanvas.Height) - hit.Y;
            WireCanvas.CapturePointer(e.Pointer);
        }
        DrawWireframe();
        FillFields();
        UpdatePreview();
    }

    private bool TryBeginCrop(OverlaySlot slot, Point pos)
    {
        var left = slot.X * WireCanvas.Width;
        var top = slot.Y * WireCanvas.Height;
        var right = (slot.X + slot.Width) * WireCanvas.Width;
        var bottom = (slot.Y + slot.Height) * WireCanvas.Height;
        const double edge = 8;
        _cropLeft = Math.Abs(pos.X - left) <= edge;
        _cropRight = Math.Abs(pos.X - right) <= edge;
        _cropUp = Math.Abs(pos.Y - top) <= edge;
        _cropDown = Math.Abs(pos.Y - bottom) <= edge;
        return _cropLeft || _cropRight || _cropUp || _cropDown;
    }

    private OverlaySlot? HitSlot(Point pos)
    {
        var hits = _session.Overlays.Where(slot =>
            pos.X >= slot.X * WireCanvas.Width
            && pos.X <= (slot.X + slot.Width) * WireCanvas.Width
            && pos.Y >= slot.Y * WireCanvas.Height
            && pos.Y <= (slot.Y + slot.Height) * WireCanvas.Height).ToList();
        if (hits.Count == 0)
            return null;
        if (_selected is not null && hits.Contains(_selected))
            return _selected;
        return hits.OrderByDescending(item => item.Z).First();
    }

    private void WireCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(WireCanvas);
        if (_selected is null || (!_dragging && !_resizing && !_cropping) || !point.Properties.IsLeftButtonPressed)
            return;
        var pos = point.Position;
        var dx = (float)((pos.X - _last.X) / WireCanvas.Width);
        var dy = (float)((pos.Y - _last.Y) / WireCanvas.Height);
        _last = pos;
        if (_selected.Locked)
            return;
        if (_cropping)
            ApplyCropDrag(_selected, dx, dy);
        else if (_resizing)
        {
            var width = Math.Max(0.02f, _selected.Width + dx);
            if (_selected.SizeLinked && _selected.Width > 0)
                _selected.Height = Math.Max(0.02f, width * (_selected.Height / _selected.Width));
            else
                _selected.Height = Math.Max(0.02f, _selected.Height + dy);
            _selected.Width = width;
            ApplyResizeSnap();
        }
        else
        {
            var x = (float)(pos.X / WireCanvas.Width) - _grabX;
            var y = (float)(pos.Y / WireCanvas.Height) - _grabY;
            ApplyMoveSnap(ref x, ref y);
            _selected.X = x;
            _selected.Y = y;
        }
        DrawWireframe();
        FillFields();
        if (DateTime.UtcNow - _lastGpuPush >= TimeSpan.FromMilliseconds(50))
        {
            _lastGpuPush = DateTime.UtcNow;
            Push();
        }
    }

    private void ApplyCropDrag(OverlaySlot slot, float dx, float dy)
    {
        if (slot.Width <= 0 || slot.Height <= 0)
            return;
        if (_cropLeft)
            slot.SetCropInset(CropEdit.Left, slot.CropX + dx / slot.Width);
        if (_cropRight)
            slot.SetCropInset(CropEdit.Right, 1f - slot.CropX - slot.CropWidth - dx / slot.Width);
        if (_cropUp)
            slot.SetCropInset(CropEdit.Up, slot.CropY + dy / slot.Height);
        if (_cropDown)
            slot.SetCropInset(CropEdit.Down, 1f - slot.CropY - slot.CropHeight - dy / slot.Height);
    }

    private void LayoutSnap_Click(object sender, RoutedEventArgs e)
    {
        _snapX = null;
        _snapY = null;
    }

    private bool LayoutSnapOn => LayoutSnapButton.IsChecked == true;

    private void ApplyMoveSnap(ref float x, ref float y)
    {
        if (_selected is null || !LayoutSnapOn)
            return;
        var rendered = SceneSnap.RenderedSize(this, WireCanvas);
        var boxes = _session.Overlays.Select(slot => new SceneSnap.Box(
            slot.X, slot.Y, slot.Width, slot.Height, slot.Hidden || !OnAir(slot), ReferenceEquals(slot, _selected))).ToList();
        x = SceneSnap.LatchMoveAxis(x, _selected.Width, boxes, true, rendered.Width, ref _snapX);
        y = SceneSnap.LatchMoveAxis(y, _selected.Height, boxes, false, rendered.Height, ref _snapY);
    }

    private void ApplyResizeSnap()
    {
        if (_selected is null || !LayoutSnapOn)
            return;
        var rendered = SceneSnap.RenderedSize(this, WireCanvas);
        var boxes = _session.Overlays.Select(slot => new SceneSnap.Box(
            slot.X, slot.Y, slot.Width, slot.Height, slot.Hidden || !OnAir(slot), ReferenceEquals(slot, _selected))).ToList();
        var width = _selected.Width;
        var height = _selected.Height;
        SceneSnap.SnapResize(
            ref width,
            ref height,
            _selected.X,
            _selected.Y,
            _selected.SizeLinked,
            boxes,
            (float)(SceneSnap.EngagePixels / Math.Max(rendered.Width, 1)),
            (float)(SceneSnap.EngagePixels / Math.Max(rendered.Height, 1)));
        _selected.Width = width;
        _selected.Height = height;
    }

    private void WireCanvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging || _resizing || _cropping)
            Push();
        _dragging = false;
        _resizing = false;
        _cropping = false;
        _snapX = null;
        _snapY = null;
        WireCanvas.ReleasePointerCapture(e.Pointer);
    }

    private void WireCanvas_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var pos = e.GetPosition(WireCanvas);
        var hit = HitSlot(pos);
        if (hit is null)
            return;
        _selected = hit;
        RefreshList();
        var menu = new MenuFlyout();
        var fit = new MenuFlyoutItem
        {
            Text = Loc.T("scene.fitToScreen"),
            IsEnabled = !hit.Locked
        };
        fit.Click += (_, _) => FitSlotToScreen(hit);
        menu.Items.Add(fit);
        menu.ShowAt(WireCanvas, pos);
        e.Handled = true;
    }

    private void FitSlotToScreen(OverlaySlot slot)
    {
        if (slot.Locked)
            return;
        slot.X = 0;
        slot.Y = 0;
        slot.Width = 1;
        slot.Height = 1;
        slot.SizeLinked = true;
        slot.CropX = 0;
        slot.CropY = 0;
        slot.CropWidth = 1;
        slot.CropHeight = 1;
        _selected = slot;
        RefreshList();
        Push();
    }
}