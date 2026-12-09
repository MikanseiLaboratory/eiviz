using System.Text.Json;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using CommunityToolkit.WinUI.Controls;
using Eiviz.Host;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Dialogs;

public partial class SceneEditorWindow : Window, IModalDialog
{
    private readonly SceneEntry _scene;
    // The live document: App.ReplaceDocument swaps the Session object whenever the mixer reports a change, so a window that keeps the instance it was opened with writes its edits back into an outdated copy.
    private Session _session => ((App)Application.Current).Session;
    private readonly uint _width;
    private readonly uint _height;
    private SceneLayer? _selected;
    private bool _dragging;
    private bool _resizing;
    private bool _cropping;
    private bool _cropLeft;
    private bool _cropRight;
    private bool _cropUp;
    private bool _cropDown;
    private bool _suppress;
    private Point _last;
    private float _grabX;
    private float _grabY;
    private float? _snapX;
    private float? _snapY;
    private DateTime _lastGpuPush;
    private TagCheckPanel? _tags;
    private bool _cameraDragging;
    private bool _cameraZooming;
    private float _camGrabX;
    private float _camGrabY;
    private float _viewZoom = 0.8f;
    private SizeCorner _sizeCorner;
    private float _anchorL;
    private float _anchorT;
    private float _anchorR;
    private float _anchorB;
    private float _resizeAspect = 1;
    private bool _live = true;
    private ulong _draftGpuId;
    private bool _draftDefined;
    private OnAir? _onAir;

    private enum SizeCorner { None, Nw, Ne, Sw, Se }

    /// <summary>The scene as it is on the output, taken when LIVE is turned off.</summary>
    private sealed class OnAir
    {
        public required List<SceneLayer> Layers { get; init; }
        public required SceneCamera Camera { get; init; }
        public required string Name { get; init; }
        public required List<string> Tags { get; init; }
        public required List<SceneState> States { get; init; }
        public required List<SceneSequence> Sequences { get; init; }
    }

    public bool? Result { get; set; }

    public SceneEditorWindow(SceneEntry scene, Session session, uint width, uint height, ulong monitorId)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetClientSize(this, 1480, 800);
        // WINUI: WindowStartupLocation="CenterOwner" has no equivalent; the opener is the main window.
        HostWindows.CenterOnOwner(this, (Application.Current as App)?.MainWindow);
        // WINUI: the Vulkan child HWND is parented to the window, so the surface needs it up front.
        PreviewHost.OwnerWindow = this;
        LayoutSnapButton.Content = "🧲";
        ToolTipService.SetToolTip(LayoutSnapButton, $"{Loc.T("editor.layoutSnap")}\n{Loc.T("editor.layoutSnapHelp")}");
        ToolTipService.SetToolTip(ViewOutButton, Loc.T("editor.viewZoomHelp"));
        ToolTipService.SetToolTip(ViewInButton, Loc.T("editor.viewZoomHelp"));
        LiveButton.Content = Loc.T("editor.live");
        ToolTipService.SetToolTip(LiveButton, Loc.T("editor.liveHelp"));
        if (App.IsRemote)
            LiveButton.IsEnabled = false;
        CameraLabel.Text = Loc.T("scene.camera");
        ToolTipService.SetToolTip(CameraLabel, Loc.T("scene.cameraEditHelp"));
        CamZoomLabel.Text = Loc.T("scene.cameraZoom");
        CameraResetButton.Content = Loc.T("scene.cameraReset");
        _scene = scene;

        _width = width;
        _height = height;
        _selected = scene.Layers.FirstOrDefault();
        NameBox.Text = scene.Name;
        _tags = new TagCheckPanel(TagPanel, session.SceneTags, scene.Tags, this, Settle);
        WireCanvas.Width = width;
        WireCanvas.Height = height;
        WireLabel.Text = $"Wireframe ({width}x{height})";
        var videoInputs = session.Inputs.Where(input => input.Kind != InputKind.Audio).ToList();
        InputPick.ItemsSource = videoInputs;
        LayerInputBox.ItemsSource = videoInputs;
        if (session.Inputs.Count > 0)
            InputPick.SelectedIndex = 0;
        PreviewAspect.RatioWidth = width;
        PreviewAspect.RatioHeight = height;
        // WINUI: Window.Loaded does not exist; the root grid's Loaded fires once the window is up.
        Root.Loaded += (_, _) =>
        {
            FillPresets();
            _scene.Layers.Sort((a, b) => b.Z.CompareTo(a.Z));
            NormalizeOrder();
            RefreshLayers();
            FillCamera();
            Settle();
            AttachDrags();
            ListReorder.Attach(LayerList, MoveLayer);
            if (!App.IsRemote)
            {
                DispatcherQueue.TryEnqueue(
                    () => PreviewHost.RetargetMonitor(monitorId, scene.GpuId));
            }
        };
        // WINUI: Window has no overridable OnClosed; the Closed event runs the same cleanup.
        Closed += (_, _) => OnClosedCore();
    }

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
        void PreviewCamera() => ApplyCamera(false);
        void CommitCamera() => ApplyCamera(true);
        NumericDrag.Attach(CamXLabel, CamXBox, 2, PreviewCamera, CommitCamera);
        NumericDrag.AttachBox(CamXBox, 2, PreviewCamera, CommitCamera);
        NumericDrag.Attach(CamYLabel, CamYBox, 2, PreviewCamera, CommitCamera);
        NumericDrag.AttachBox(CamYBox, 2, PreviewCamera, CommitCamera);
        NumericDrag.Attach(CamZoomLabel, CamZoomBox, 120, PreviewCamera, CommitCamera, "0.##");
        NumericDrag.AttachBox(CamZoomBox, 120, PreviewCamera, CommitCamera, "0.##");
    }

    private static SceneLayer Clone(SceneLayer layer) => new()
    {
        InputId = layer.InputId,
        X = layer.X,
        Y = layer.Y,
        Width = layer.Width,
        Height = layer.Height,
        Opacity = layer.Opacity,
        Z = layer.Z,
        AudioFollow = layer.AudioFollow,
        Locked = layer.Locked,
        Hidden = layer.Hidden,
        SizeLinked = layer.SizeLinked,
        CropX = layer.CropX,
        CropY = layer.CropY,
        CropWidth = layer.CropWidth,
        CropHeight = layer.CropHeight,
        LayerId = layer.LayerId
    };

    private void NormalizeOrder()
    {
        for (var i = 0; i < _scene.Layers.Count; i++)
            _scene.Layers[i].Z = _scene.Layers.Count - 1 - i;
    }

    private bool MoveLayer(int from, int to)
    {
        if (from < 0 || from >= _scene.Layers.Count)
            return false;
        to = Math.Clamp(to, 0, _scene.Layers.Count);
        if (to == from || to == from + 1)
            return false;
        var layer = _scene.Layers[from];
        _scene.Layers.RemoveAt(from);
        if (to > from)
            to--;
        _scene.Layers.Insert(to, layer);
        _selected = layer;
        NormalizeOrder();
        RefreshLayers();
        Settle();
        return true;
    }

    private void RefreshLayers()
    {
        LayerList.Items.Clear();
        foreach (var layer in _scene.Layers)
            LayerList.Items.Add(BuildLayerRow(layer));
        if (_selected is not null)
        {
            var index = _scene.Layers.IndexOf(_selected);
            if (index >= 0)
                LayerList.SelectedIndex = index;
        }
        DrawWireframe();
        FillNumeric();
    }

    private DockPanel BuildLayerRow(SceneLayer layer)
    {
        var hide = new Button
        {
            Content = layer.Hidden ? "–" : "👁",
            Width = 26,
            Height = 22,
            Padding = new Thickness(0),
            Tag = layer
        };
        ToolTipService.SetToolTip(hide, "Hide");
        var lockBtn = new Button
        {
            Content = layer.Locked ? "🔒" : "🔓",
            Width = 26,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            Tag = layer
        };
        ToolTipService.SetToolTip(lockBtn, "Lock");
        var audio = new Button
        {
            Content = layer.AudioFollow ? "🔊" : "🔇",
            Width = 26,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            Tag = layer
        };
        ToolTipService.SetToolTip(audio, "Audio Follow");
        OnOffLook.Apply(hide, !layer.Hidden);
        OnOffLook.Apply(lockBtn, layer.Locked);
        OnOffLook.Apply(audio, layer.AudioFollow);
        hide.Click += LayerHide_Click;
        lockBtn.Click += LayerLock_Click;
        audio.Click += LayerAudioFollow_Click;
        DockPanel.SetDock(hide, Dock.Left);
        DockPanel.SetDock(audio, Dock.Left);
        DockPanel.SetDock(lockBtn, Dock.Left);
        var name = new TextBlock
        {
            Text = LayerLabel(layer),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = layer.Hidden
                ? new SolidColorBrush(Color.FromArgb(255, 0x88, 0x88, 0x88))
                : new SolidColorBrush(Microsoft.UI.Colors.White)
        };
        var row = new DockPanel { Tag = layer, LastChildFill = true };
        row.Children.Add(hide);
        row.Children.Add(audio);
        row.Children.Add(lockBtn);
        row.Children.Add(name);
        return row;
    }

    private string LayerLabel(SceneLayer layer)
    {
        var input = _session.Inputs.FirstOrDefault(item => item.Id == layer.InputId);
        var order = _scene.Layers.IndexOf(layer) + 1;
        return $"{order}. {input?.ListLabel ?? layer.InputId.ToString()}";
    }

    private double MapX(float scene) => (scene * _viewZoom + (1 - _viewZoom) / 2) * WireCanvas.Width;

    private double MapY(float scene) => (scene * _viewZoom + (1 - _viewZoom) / 2) * WireCanvas.Height;

    private double MapW(float scene) => scene * _viewZoom * WireCanvas.Width;

    private double MapH(float scene) => scene * _viewZoom * WireCanvas.Height;

    private float UnmapX(double canvas) =>
        (float)((canvas / Math.Max(WireCanvas.Width, 1) - (1 - _viewZoom) / 2) / _viewZoom);

    private float UnmapY(double canvas) =>
        (float)((canvas / Math.Max(WireCanvas.Height, 1) - (1 - _viewZoom) / 2) / _viewZoom);

    private void ViewZoom_Click(object sender, RoutedEventArgs e)
    {
        var step = sender is Button { Tag: "+" } ? 0.1f : -0.1f;
        _viewZoom = Math.Clamp(_viewZoom + step, 0.5f, 1f);
        DrawWireframe();
    }

    private void WireCanvas_MouseWheel(object sender, PointerRoutedEventArgs e)
    {
        _viewZoom = Math.Clamp(_viewZoom + (e.GetCurrentPoint(WireCanvas).Properties.MouseWheelDelta > 0 ? 0.1f : -0.1f), 0.5f, 1f);
        DrawWireframe();
        e.Handled = true;
    }

    private void DrawWireframe()
    {
        WireCanvas.Children.Clear();
        var frame = new Rectangle
        {
            Width = Math.Max(8, MapW(1)),
            Height = Math.Max(8, MapH(1)),
            Fill = new SolidColorBrush(Color.FromArgb(255, 0x14, 0x14, 0x14)),
            Stroke = new SolidColorBrush(Color.FromArgb(255, 0x66, 0x66, 0x66)),
            StrokeThickness = 1,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(frame, MapX(0));
        Canvas.SetTop(frame, MapY(0));
        WireCanvas.Children.Add(frame);
        var hues = new[]
        {
            Color.FromArgb(255, 0xE8, 0x77, 0x22),
            Color.FromArgb(255, 0x42, 0xA5, 0xF5),
            Color.FromArgb(255, 0x66, 0xBB, 0x6A),
            Color.FromArgb(255, 0xAB, 0x47, 0xBC),
            Color.FromArgb(255, 0xEF, 0x53, 0x50)
        };
        for (var i = _scene.Layers.Count - 1; i >= 0; i--)
        {
            var layer = _scene.Layers[i];
            var color = layer.Hidden ? Color.FromArgb(255, 0x55, 0x55, 0x55) : hues[i % hues.Length];
            var rect = new Rectangle
            {
                Width = Math.Max(8, MapW(layer.Width)),
                Height = Math.Max(8, MapH(layer.Height)),
                Stroke = new SolidColorBrush(color),
                StrokeThickness = ReferenceEquals(layer, _selected) ? 4 : 2,
                StrokeDashArray = layer.Hidden ? new DoubleCollection { 4, 3 } : null,
                Fill = new SolidColorBrush(Color.FromArgb(layer.Hidden ? (byte)20 : (byte)40, color.R, color.G, color.B)),
                Tag = layer
            };
            Canvas.SetLeft(rect, MapX(layer.X));
            Canvas.SetTop(rect, MapY(layer.Y));
            WireCanvas.Children.Add(rect);
            var cropW = Math.Clamp(layer.CropWidth, 0.01f, 1f);
            var cropH = Math.Clamp(layer.CropHeight, 0.01f, 1f);
            var cropX = Math.Clamp(layer.CropX, 0f, 1f - cropW);
            var cropY = Math.Clamp(layer.CropY, 0f, 1f - cropH);
            if (cropX > 0.001f || cropY > 0.001f || cropW < 0.999f || cropH < 0.999f)
            {
                var crop = new Rectangle
                {
                    Width = Math.Max(4, rect.Width * cropW),
                    Height = Math.Max(4, rect.Height * cropH),
                    Stroke = new SolidColorBrush(color),
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 3, 2 },
                    Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(crop, Canvas.GetLeft(rect) + rect.Width * cropX);
                Canvas.SetTop(crop, Canvas.GetTop(rect) + rect.Height * cropY);
                WireCanvas.Children.Add(crop);
            }
            var label = new TextBlock
            {
                Text = (i + 1).ToString(),
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                FontWeight = FontWeights.Bold,
                FontSize = 28,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(label, Canvas.GetLeft(rect) + 8);
            Canvas.SetTop(label, Canvas.GetTop(rect) + 4);
            WireCanvas.Children.Add(label);
            if (ReferenceEquals(layer, _selected) && !layer.Locked)
            {
                AddSizeHandle(color, Canvas.GetLeft(rect), Canvas.GetTop(rect));
                AddSizeHandle(color, Canvas.GetLeft(rect) + rect.Width, Canvas.GetTop(rect));
                AddSizeHandle(color, Canvas.GetLeft(rect), Canvas.GetTop(rect) + rect.Height);
                AddSizeHandle(color, Canvas.GetLeft(rect) + rect.Width, Canvas.GetTop(rect) + rect.Height);
            }
        }
        DrawCameraFrame();
    }

    private void AddSizeHandle(Color color, double x, double y)
    {
        var handle = new Rectangle
        {
            Width = 14,
            Height = 14,
            Fill = new SolidColorBrush(color),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(handle, x - 7);
        Canvas.SetTop(handle, y - 7);
        WireCanvas.Children.Add(handle);
    }

    /// <summary>The camera frame is the region of the scene that fills the output.</summary>
    private void CameraFrame(out double left, out double top, out double width, out double height)
    {
        var camera = _scene.Camera;
        var zoom = Math.Clamp(camera.Zoom, 1f, 8f);
        width = MapW(1f / zoom);
        height = MapH(1f / zoom);
        left = MapX(camera.X - 0.5f / zoom);
        top = MapY(camera.Y - 0.5f / zoom);
    }

    private void DrawCameraFrame()
    {
        CameraFrame(out var left, out var top, out var width, out var height);
        var frame = new Rectangle
        {
            Width = Math.Max(8, width),
            Height = Math.Max(8, height),
            Stroke = new SolidColorBrush(Color.FromArgb(255, 0xFF, 0xE0, 0x82)),
            StrokeThickness = 3,
            StrokeDashArray = new DoubleCollection { 8, 4 },
            Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            IsHitTestVisible = false,
            Tag = "camera"
        };
        Canvas.SetLeft(frame, left);
        Canvas.SetTop(frame, top);
        WireCanvas.Children.Add(frame);
        var handle = new Rectangle
        {
            Width = 16,
            Height = 16,
            Fill = new SolidColorBrush(Color.FromArgb(255, 0xFF, 0xE0, 0x82)),
            IsHitTestVisible = false,
            Tag = "camera-zoom"
        };
        Canvas.SetLeft(handle, left + width - 16);
        Canvas.SetTop(handle, top + height - 16);
        WireCanvas.Children.Add(handle);
    }

    private void MoveCamera(Point pos)
    {
        var camera = _scene.Camera;
        if (_cameraZooming)
        {
            var dx = Math.Abs(UnmapX(pos.X) - camera.X);
            var dy = Math.Abs(UnmapY(pos.Y) - camera.Y);
            var half = Math.Max(dx, dy);
            camera.Zoom = half < 1e-3f ? 8f : 0.5f / half;
        }
        else
        {
            camera.X = UnmapX(pos.X) - _camGrabX;
            camera.Y = UnmapY(pos.Y) - _camGrabY;
        }
        ClampCamera(camera);
        DrawWireframe();
        FillCamera();
        if (DateTime.UtcNow - _lastGpuPush >= TimeSpan.FromMilliseconds(50))
        {
            _lastGpuPush = DateTime.UtcNow;
            PushGpu();
        }
    }

    private static void ClampCamera(SceneCamera camera)
    {
        camera.Zoom = Math.Clamp(camera.Zoom, 1f, 8f);
        var margin = 0.5f / camera.Zoom;
        camera.X = Math.Clamp(camera.X, margin, 1f - margin);
        camera.Y = Math.Clamp(camera.Y, margin, 1f - margin);
    }

    private void FillCamera()
    {
        var camera = _scene.Camera;
        CamXBox.Text = (camera.X * _width).ToString("0.#");
        CamYBox.Text = (camera.Y * _height).ToString("0.#");
        CamZoomBox.Text = camera.Zoom.ToString("0.##");
    }

    private void Camera_LostFocus(object sender, RoutedEventArgs e) => ApplyCamera(true);

    private void ApplyCamera(bool push)
    {
        var camera = _scene.Camera;
        if (float.TryParse(CamXBox.Text, out var x))
            camera.X = x / _width;
        if (float.TryParse(CamYBox.Text, out var y))
            camera.Y = y / _height;
        if (float.TryParse(CamZoomBox.Text, out var zoom))
            camera.Zoom = zoom;
        ClampCamera(camera);
        DrawWireframe();
        if (push)
        {
            FillCamera();
            Settle();
        }
    }

    private void CameraReset_Click(object sender, RoutedEventArgs e)
    {
        _scene.Camera = new SceneCamera();
        FillCamera();
        DrawWireframe();
        Settle();
    }

    private void WriteCropBoxes()
    {
        if (_selected is null)
            return;
        WriteInsetBoxes(_selected);
    }

    private void WriteInsetBoxes(SceneLayer slot)
    {
        CropInsets.FromRect(slot.CropX, slot.CropY, slot.CropWidth, slot.CropHeight, out var left, out var up, out var right, out var down);
        CropXBox.Text = (left * _width).ToString("0.#");
        CropYBox.Text = (up * _height).ToString("0.#");
        CropWBox.Text = (right * _width).ToString("0.#");
        CropHBox.Text = (down * _height).ToString("0.#");
    }

    private void FillNumeric()
    {
        var layer = _selected;
        XBox.Text = ((layer?.X ?? 0) * _width).ToString("0.#");
        YBox.Text = ((layer?.Y ?? 0) * _height).ToString("0.#");
        WBox.Text = ((layer?.Width ?? 1) * _width).ToString("0.#");
        HBox.Text = ((layer?.Height ?? 1) * _height).ToString("0.#");
        if (layer is null)
        {
            CropXBox.Text = "0";
            CropYBox.Text = "0";
            CropWBox.Text = "0";
            CropHBox.Text = "0";
        }
        else
            WriteInsetBoxes(layer);
        OpBox.Text = (layer?.Opacity ?? 1).ToString("0.###");
        LinkBox.IsChecked = layer?.SizeLinked ?? true;
        _suppress = true;
        LayerInputBox.SelectedItem = layer is null
            ? null
            : _session.Inputs.FirstOrDefault(item => item.Id == layer.InputId);
        _suppress = false;
        var edit = layer is { Locked: false };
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
        LayerInputBox.IsEnabled = edit;
    }

    private void PushGpu()
    {
        if (App.IsRemote)
            return;
        if (_live)
            MixerApply.DefineScene(_scene, _width, _height);
        else
            PushDraft();
    }

    private void Name_LostFocus(object sender, RoutedEventArgs e) => Settle();

    private void Live_Click(object sender, RoutedEventArgs e)
    {
        if (App.IsRemote)
        {
            LiveButton.IsChecked = true;
            return;
        }
        var on = LiveButton.IsChecked == true;
        if (on == _live)
            return;
        if (!on)
        {
            _onAir = Capture();
            _live = false;
            PushDraft();
            PreviewHost.UpdateMonitorSource(_draftGpuId);
            return;
        }
        _live = true;
        _onAir = null;
        Settle();
        PreviewHost.UpdateMonitorSource(_scene.GpuId);
        ReleaseDraft();
    }

    /// <summary>
    /// Writes the scene as it stands. While LIVE is on this reaches the output.
    /// While LIVE is off only the editor preview is updated.
    /// </summary>
    private void Settle()
    {
        if (!string.IsNullOrWhiteSpace(NameBox.Text))
            _scene.Name = NameBox.Text.Trim();
        if (_tags is { } tags)
            TagCatalog.Replace(_scene.Tags, tags.Selected);
        if (App.IsRemote)
        {
            if (Application.Current is not App app)
                return;
            app.Backend.Mutate(MutationJson.UpsertScene(_scene), app.Backend.Revision, out _);
            app.Backend.Poll();
            return;
        }
        if (!_live)
        {
            PushDraft();
            return;
        }
        MixerApply.DefineScene(_scene, _width, _height);
        MixerApply.DefineSceneAnim(_scene);
        SessionStore.AdoptScene(_session, _scene);
        SessionStore.Publish(_session);
    }

    private OnAir Capture() => new()
    {
        Layers = _scene.Layers.Select(Clone).ToList(),
        Camera = _scene.Camera.Clone(),
        Name = _scene.Name,
        Tags = [.. _scene.Tags],
        States = JsonSerializer.Deserialize<List<SceneState>>(JsonSerializer.Serialize(_scene.States)) ?? [],
        Sequences = JsonSerializer.Deserialize<List<SceneSequence>>(JsonSerializer.Serialize(_scene.Sequences)) ?? []
    };

    private void Revert(OnAir snap)
    {
        _scene.Layers.Clear();
        foreach (var layer in snap.Layers)
            _scene.Layers.Add(Clone(layer));
        _scene.Camera = snap.Camera.Clone();
        _scene.Name = snap.Name;
        TagCatalog.Replace(_scene.Tags, snap.Tags);
        _scene.States.Clear();
        _scene.States.AddRange(snap.States);
        _scene.Sequences.Clear();
        _scene.Sequences.AddRange(snap.Sequences);
        if (App.IsRemote)
            return;
        MixerApply.DefineScene(_scene, _width, _height);
        MixerApply.DefineSceneAnim(_scene);
        SessionStore.AdoptScene(_session, _scene);
        SessionStore.Publish(_session);
    }

    private void EnsureDraft()
    {
        if (_draftDefined)
            return;
        _draftGpuId = MixerNative.SceneGpuId(_session.NextSceneId++);
        _draftDefined = true;
    }

    private void PushDraft()
    {
        EnsureDraft();
        MixerApply.DefineSceneGpu(_draftGpuId, _scene, _width, _height);
    }

    private void ReleaseDraft()
    {
        if (!_draftDefined)
            return;
        MixerApply.DestroyScene(_draftGpuId);
        _draftDefined = false;
    }

    private void AddLayer_Click(object sender, RoutedEventArgs e)
    {
        if (InputPick.SelectedItem is not InputEntry input)
            return;
        var layer = new SceneLayer
        {
            InputId = input.Id,
            Width = 1,
            Height = 1,
            Opacity = 1,
            AudioFollow = true,
            SizeLinked = true,
            Z = _scene.Layers.Count == 0 ? 0 : _scene.Layers.Max(item => item.Z) + 1
        };
        _scene.Layers.Add(layer);
        _scene.AssignLayerIds();
        _selected = layer;
        RefreshLayers();
        Settle();
    }

    private void DeleteLayer_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
            return;
        _scene.Layers.Remove(_selected);
        _selected = _scene.Layers.LastOrDefault();
        RefreshLayers();
        Settle();
    }

    private void ZUp_Click(object sender, RoutedEventArgs e) => ShiftDisplay(-1);

    private void ZDown_Click(object sender, RoutedEventArgs e) => ShiftDisplay(1);

    private void ShiftDisplay(int delta)
    {
        if (_selected is null)
            return;
        var index = _scene.Layers.IndexOf(_selected);
        var target = index + delta;
        if (target < 0 || target >= _scene.Layers.Count)
            return;
        (_scene.Layers[index], _scene.Layers[target]) = (_scene.Layers[target], _scene.Layers[index]);
        NormalizeOrder();
        RefreshLayers();
        Settle();
    }

    private void LayerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LayerList.SelectedItem is FrameworkElement { Tag: SceneLayer layer })
            _selected = layer;
        else if (LayerList.SelectedIndex >= 0 && LayerList.SelectedIndex < _scene.Layers.Count)
            _selected = _scene.Layers[LayerList.SelectedIndex];
        else
            return;
        DrawWireframe();
        FillNumeric();
    }

    private void Numeric_LostFocus(object sender, RoutedEventArgs e) => ApplyNumeric(true, sender);

    private void ApplyNumeric(bool push, object? sender)
    {
        if (_selected is null || _selected.Locked)
            return;
        if (float.TryParse(XBox.Text, out var x)) _selected.X = x / _width;
        if (float.TryParse(YBox.Text, out var y)) _selected.Y = y / _height;
        var fromW = ReferenceEquals(sender, WBox);
        var fromH = ReferenceEquals(sender, HBox);
        if (fromW && float.TryParse(WBox.Text, out var w))
        {
            var width = Math.Max(1f, w) / _width;
            if (_selected.SizeLinked && _selected.Width > 0)
                _selected.Height = width * (_selected.Height / _selected.Width);
            _selected.Width = width;
        }
        else if (fromH && float.TryParse(HBox.Text, out var h))
        {
            var height = Math.Max(1f, h) / _height;
            if (_selected.SizeLinked && _selected.Height > 0)
                _selected.Width = height * (_selected.Width / _selected.Height);
            _selected.Height = height;
        }
        else
        {
            if (float.TryParse(WBox.Text, out var bothW))
                _selected.Width = Math.Max(1f, bothW) / _width;
            if (float.TryParse(HBox.Text, out var bothH))
                _selected.Height = Math.Max(1f, bothH) / _height;
        }
        if (ReferenceEquals(sender, CropXBox) && float.TryParse(CropXBox.Text, out var cx))
            _selected.SetCropInset(CropEdit.Left, cx / _width);
        else if (ReferenceEquals(sender, CropYBox) && float.TryParse(CropYBox.Text, out var cy))
            _selected.SetCropInset(CropEdit.Up, cy / _height);
        else if (ReferenceEquals(sender, CropWBox) && float.TryParse(CropWBox.Text, out var cw))
            _selected.SetCropInset(CropEdit.Right, cw / _width);
        else if (ReferenceEquals(sender, CropHBox) && float.TryParse(CropHBox.Text, out var ch))
            _selected.SetCropInset(CropEdit.Down, ch / _height);
        else
        {
            CropInsets.FromRect(_selected.CropX, _selected.CropY, _selected.CropWidth, _selected.CropHeight, out var left, out var up, out var right, out var down);
            if (float.TryParse(CropXBox.Text, out var allCx)) left = allCx / _width;
            if (float.TryParse(CropYBox.Text, out var allCy)) up = allCy / _height;
            if (float.TryParse(CropWBox.Text, out var allCw)) right = allCw / _width;
            if (float.TryParse(CropHBox.Text, out var allCh)) down = allCh / _height;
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
            FillNumeric();
            Settle();
        }
        else
        {
            if (fromW)
                HBox.Text = (_selected.Height * _height).ToString("0.#");
            else if (fromH)
                WBox.Text = (_selected.Width * _width).ToString("0.#");
            if (DateTime.UtcNow - _lastGpuPush >= TimeSpan.FromMilliseconds(50))
            {
                _lastGpuPush = DateTime.UtcNow;
                Settle();
            }
        }
    }

    private void LayerAudioFollow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SceneLayer layer })
            return;
        layer.AudioFollow = !layer.AudioFollow;
        _selected = layer;
        RefreshLayers();
        Settle();
    }

    // WINUI: Keyboard.Modifiers became the current thread's keyboard state.
    private static bool AltDown =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

    private bool TryBeginCorner(Point pos)
    {
        if (AltDown)
            return false;
        SceneLayer? found = null;
        var corner = SizeCorner.None;
        if (_selected is { Locked: false } selected && HitCorner(selected, pos) is var selectedCorner && selectedCorner != SizeCorner.None)
        {
            found = selected;
            corner = selectedCorner;
        }
        else
        {
            foreach (var layer in _scene.Layers.OrderByDescending(item => item.Z))
            {
                if (layer.Locked)
                    continue;
                var hit = HitCorner(layer, pos);
                if (hit == SizeCorner.None)
                    continue;
                found = layer;
                corner = hit;
                break;
            }
        }
        if (found is null)
            return false;
        _selected = found;
        _resizing = true;
        _dragging = false;
        _cropping = false;
        _sizeCorner = corner;
        _anchorL = found.X;
        _anchorT = found.Y;
        _anchorR = found.X + found.Width;
        _anchorB = found.Y + found.Height;
        _resizeAspect = found.Height > 0.001f ? found.Width / found.Height : 1;
        return true;
    }

    private SizeCorner HitCorner(SceneLayer layer, Point pos)
    {
        var x0 = MapX(layer.X);
        var y0 = MapY(layer.Y);
        var x1 = MapX(layer.X + layer.Width);
        var y1 = MapY(layer.Y + layer.Height);
        const double reach = 22;
        var nearRight = Math.Abs(pos.X - x1) <= reach;
        var nearLeft = Math.Abs(pos.X - x0) <= reach;
        var nearBottom = Math.Abs(pos.Y - y1) <= reach;
        var nearTop = Math.Abs(pos.Y - y0) <= reach;
        if (nearRight && nearBottom)
            return SizeCorner.Se;
        if (nearLeft && nearBottom)
            return SizeCorner.Sw;
        if (nearRight && nearTop)
            return SizeCorner.Ne;
        if (nearLeft && nearTop)
            return SizeCorner.Nw;
        return SizeCorner.None;
    }

    private void ApplyCornerResize(float px, float py)
    {
        if (_selected is null)
            return;
        var moveLeft = _sizeCorner is SizeCorner.Sw or SizeCorner.Nw;
        var moveTop = _sizeCorner is SizeCorner.Nw or SizeCorner.Ne;
        var left = moveLeft ? px : _anchorL;
        var right = moveLeft ? _anchorR : px;
        var top = moveTop ? py : _anchorT;
        var bottom = moveTop ? _anchorB : py;
        if (_selected.SizeLinked)
        {
            var width = Math.Max(0.02f, moveLeft ? _anchorR - px : px - _anchorL);
            var height = Math.Max(0.02f, width / Math.Max(_resizeAspect, 0.02f));
            left = moveLeft ? _anchorR - width : _anchorL;
            right = left + width;
            top = moveTop ? _anchorB - height : _anchorT;
            bottom = top + height;
        }
        else
        {
            if (right < left + 0.02f)
            {
                if (moveLeft)
                    left = right - 0.02f;
                else
                    right = left + 0.02f;
            }
            if (bottom < top + 0.02f)
            {
                if (moveTop)
                    top = bottom - 0.02f;
                else
                    bottom = top + 0.02f;
            }
        }
        _selected.X = left;
        _selected.Y = top;
        _selected.Width = right - left;
        _selected.Height = bottom - top;
        ApplyResizeSnap();
    }

    private void WireCanvas_MouseLeftButtonDown(object sender, PointerRoutedEventArgs e)
    {
        // WINUI: PointerPressed fires for every button and for touch; MouseLeftButtonDown was left-button only.
        var point = e.GetCurrentPoint(WireCanvas);
        if (!point.Properties.IsLeftButtonPressed)
            return;
        var pos = point.Position;
        _last = pos;
        _snapX = null;
        _snapY = null;
        if (TryBeginCorner(pos))
        {
            WireCanvas.CapturePointer(e.Pointer);
            RefreshLayers();
            return;
        }
        if (BeginCameraDrag(pos))
        {
            WireCanvas.CapturePointer(e.Pointer);
            return;
        }
        var hit = HitLayer(pos);
        _selected = hit;
        _cropping = false;
        _resizing = false;
        _dragging = false;
        if (hit is { Locked: false } && AltDown
            && TryBeginCrop(hit, pos))
        {
            _cropping = true;
            WireCanvas.CapturePointer(e.Pointer);
        }
        else
        {
            _dragging = hit is { Locked: false };
            if (_dragging && hit is not null)
            {
                _grabX = UnmapX(pos.X) - hit.X;
                _grabY = UnmapY(pos.Y) - hit.Y;
                WireCanvas.CapturePointer(e.Pointer);
            }
        }
        RefreshLayers();
    }

    private bool TryBeginCrop(SceneLayer layer, Point pos)
    {
        var left = MapX(layer.X);
        var top = MapY(layer.Y);
        var right = MapX(layer.X + layer.Width);
        var bottom = MapY(layer.Y + layer.Height);
        const double edge = 8;
        _cropLeft = Math.Abs(pos.X - left) <= edge;
        _cropRight = Math.Abs(pos.X - right) <= edge;
        _cropUp = Math.Abs(pos.Y - top) <= edge;
        _cropDown = Math.Abs(pos.Y - bottom) <= edge;
        return _cropLeft || _cropRight || _cropUp || _cropDown;
    }

    private SceneLayer? HitLayer(Point pos)
    {
        var x = UnmapX(pos.X);
        var y = UnmapY(pos.Y);
        var hits = _scene.Layers.Where(layer =>
            x >= layer.X && x <= layer.X + layer.Width
            && y >= layer.Y && y <= layer.Y + layer.Height).ToList();
        if (hits.Count == 0)
            return null;
        if (_selected is not null && hits.Contains(_selected))
            return _selected;
        return hits.OrderByDescending(item => item.Z).First();
    }

    private bool BeginCameraDrag(Point pos)
    {
        CameraFrame(out var left, out var top, out var width, out var height);
        var onZoom = pos.X >= left + width - 20 && pos.X <= left + width + 4
            && pos.Y >= top + height - 20 && pos.Y <= top + height + 4;
        if (onZoom)
        {
            _cameraZooming = true;
            _cameraDragging = false;
            return true;
        }
        var inside = pos.X >= left - 4 && pos.X <= left + width + 4
            && pos.Y >= top - 4 && pos.Y <= top + height + 4;
        if (!inside || HitLayer(pos) is not null)
            return false;
        _cameraZooming = false;
        _cameraDragging = true;
        _camGrabX = UnmapX(pos.X) - _scene.Camera.X;
        _camGrabY = UnmapY(pos.Y) - _scene.Camera.Y;
        return true;
    }

    private void WireCanvas_MouseMove(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(WireCanvas);
        if ((_cameraDragging || _cameraZooming) && point.Properties.IsLeftButtonPressed)
        {
            MoveCamera(point.Position);
            return;
        }
        if (_selected is null || (!_dragging && !_resizing && !_cropping) || !point.Properties.IsLeftButtonPressed)
            return;
        var pos = point.Position;
        var dx = UnmapX(pos.X) - UnmapX(_last.X);
        var dy = UnmapY(pos.Y) - UnmapY(_last.Y);
        _last = pos;
        if (_selected.Locked)
            return;
        if (_cropping)
            ApplyCropDrag(_selected, dx, dy);
        else if (_resizing)
            ApplyCornerResize(UnmapX(pos.X), UnmapY(pos.Y));
        else
        {
            var x = UnmapX(pos.X) - _grabX;
            var y = UnmapY(pos.Y) - _grabY;
            ApplyMoveSnap(ref x, ref y);
            _selected.X = x;
            _selected.Y = y;
        }
        DrawWireframe();
        FillNumeric();
        if (DateTime.UtcNow - _lastGpuPush >= TimeSpan.FromMilliseconds(50))
        {
            _lastGpuPush = DateTime.UtcNow;
            PushGpu();
        }
    }

    private void ApplyCropDrag(SceneLayer layer, float dx, float dy)
    {
        if (layer.Width <= 0 || layer.Height <= 0)
            return;
        if (_cropLeft)
            layer.SetCropInset(CropEdit.Left, layer.CropX + dx / layer.Width);
        if (_cropRight)
            layer.SetCropInset(CropEdit.Right, 1f - layer.CropX - layer.CropWidth - dx / layer.Width);
        if (_cropUp)
            layer.SetCropInset(CropEdit.Up, layer.CropY + dy / layer.Height);
        if (_cropDown)
            layer.SetCropInset(CropEdit.Down, 1f - layer.CropY - layer.CropHeight - dy / layer.Height);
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
        var (px, py) = FramePixels();
        var boxes = SnapBoxes();
        x = SceneSnap.LatchMoveAxis(x, _selected.Width, boxes, true, px, ref _snapX);
        y = SceneSnap.LatchMoveAxis(y, _selected.Height, boxes, false, py, ref _snapY);
    }

    private void ApplyResizeSnap()
    {
        if (_selected is null || !LayoutSnapOn || _sizeCorner == SizeCorner.None)
            return;
        var (px, py) = FramePixels();
        var x = _selected.X;
        var y = _selected.Y;
        var width = _selected.Width;
        var height = _selected.Height;
        SceneSnap.SnapResize(
            ref x,
            ref y,
            ref width,
            ref height,
            _sizeCorner is SizeCorner.Sw or SizeCorner.Nw,
            _sizeCorner is SizeCorner.Nw or SizeCorner.Ne,
            _selected.SizeLinked,
            SnapBoxes(),
            (float)(SceneSnap.EngagePixels / px),
            (float)(SceneSnap.EngagePixels / py));
        _selected.X = x;
        _selected.Y = y;
        _selected.Width = width;
        _selected.Height = height;
    }

    /// <summary>On-screen size of the output frame. View zoom insets that frame inside the canvas.</summary>
    private (double X, double Y) FramePixels()
    {
        // WINUI: Window is not a Visual in WinUI 3, so the root grid is the transform ancestor.
        var rendered = SceneSnap.RenderedSize(Root, WireCanvas);
        return (Math.Max(rendered.Width, 1) * _viewZoom, Math.Max(rendered.Height, 1) * _viewZoom);
    }

    private List<SceneSnap.Box> SnapBoxes() => _scene.Layers.Select(layer => new SceneSnap.Box(
        layer.X, layer.Y, layer.Width, layer.Height, layer.Hidden, ReferenceEquals(layer, _selected))).ToList();

    private void WireCanvas_MouseLeftButtonUp(object sender, PointerRoutedEventArgs e)
    {
        // WINUI: PointerReleased fires for every button; MouseLeftButtonUp was left-button only.
        if (e.GetCurrentPoint(WireCanvas).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
            return;
        if (_dragging || _resizing || _cropping || _cameraDragging || _cameraZooming)
            Settle();
        _dragging = false;
        _resizing = false;
        _cropping = false;
        _cameraDragging = false;
        _cameraZooming = false;
        _snapX = null;
        _snapY = null;
        WireCanvas.ReleasePointerCaptures();
    }

    private void WireCanvas_MouseRightButtonUp(object sender, RightTappedRoutedEventArgs e)
    {
        var pos = e.GetPosition(WireCanvas);
        var hit = HitLayer(pos);
        if (hit is null)
            return;
        _selected = hit;
        RefreshLayers();
        // WINUI: ContextMenu became a flyout; the same single item is shown at the click point.
        var menu = new MenuFlyout();
        var fit = new MenuFlyoutItem
        {
            Text = Loc.T("scene.fitToScreen"),
            IsEnabled = !hit.Locked
        };
        fit.Click += (_, _) => FitLayerToScreen(hit);
        menu.Items.Add(fit);
        menu.ShowAt(WireCanvas, new FlyoutShowOptions { Position = pos });
        e.Handled = true;
    }

    private void FitLayerToScreen(SceneLayer layer)
    {
        if (layer.Locked)
            return;
        layer.ResetLayout();
        _selected = layer;
        RefreshLayers();
        Settle();
    }

    private void Link_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
            return;
        _selected.SizeLinked = LinkBox.IsChecked == true;
    }

    private void LayerLock_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SceneLayer layer })
            return;
        layer.Locked = !layer.Locked;
        _selected = layer;
        RefreshLayers();
    }

    private void LayerHide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SceneLayer layer })
            return;
        layer.Hidden = !layer.Hidden;
        _selected = layer;
        RefreshLayers();
        Settle();
    }

    private void LayerInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || _selected is null || _selected.Locked || LayerInputBox.SelectedItem is not InputEntry input)
            return;
        _selected.InputId = input.Id;
        RefreshLayers();
        Settle();
    }

    private void ResetLayer_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _selected.Locked)
            return;
        _selected.ResetLayout();
        RefreshLayers();
        Settle();
    }

    private void FillPresets()
    {
        PresetCards.Children.Clear();
        foreach (var name in SceneLayoutPresets.BuiltIn)
            PresetCards.Children.Add(PresetCard(name, SceneLayoutPresets.Boxes(name)));
        foreach (var preset in _session.ScenePresets)
        {
            var boxes = preset.Layers
                .Select(layer => (layer.X, layer.Y, layer.Width, layer.Height))
                .ToArray();
            PresetCards.Children.Add(PresetCard(preset.Name, boxes, canDelete: true));
        }
        CopyFromBox.ItemsSource = _session.Scenes.Where(item => item.Id != _scene.Id).Select(item => item.Name).ToArray();
    }

    private UIElement PresetCard(string name, IReadOnlyList<(float X, float Y, float W, float H)> boxes, bool canDelete = false)
    {
        const double width = 112;
        const double height = 63;
        // WINUI: WinUI 3 exposes no public Cursor property (ProtectedCursor is protected), so the hand cursor is gone.
        var card = new StackPanel { Width = width, Margin = new Thickness(0, 0, 8, 8) };
        card.Children.Add(new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0x44, 0x44, 0x44)),
            BorderThickness = new Thickness(1),
            Child = SceneLayoutPresets.Mosaic(boxes, width, height)
        });
        var caption = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        if (canDelete)
        {
            var del = new Button
            {
                Content = "×",
                Width = 18,
                Height = 18,
                Padding = new Thickness(0),
                FontSize = 11
            };
            ToolTipService.SetToolTip(del, "Delete saved preset");
            del.Click += (_, e) =>
            {
                DeletePreset(name);
            };
            DockPanel.SetDock(del, Dock.Right);
            caption.Children.Add(del);
        }
        caption.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        card.Children.Add(caption);
        card.PointerReleased += (_, e) =>
        {
            if (e.GetCurrentPoint(card).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonReleased)
                ApplyPreset(name);
        };
        return card;
    }

    private void DeletePreset(string name)
    {
        _session.ScenePresets.RemoveAll(item => item.Name == name);
        FillPresets();
    }

    private void CopyFrom_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CopyFromBox.SelectedItem is not string name)
            return;
        var source = _session.Scenes.FirstOrDefault(item => item.Name == name);
        if (source is null)
            return;
        _scene.Layers.Clear();
        foreach (var layer in source.Layers)
            _scene.Layers.Add(Clone(layer));
        _selected = _scene.Layers.FirstOrDefault();
        RefreshLayers();
        Settle();
        CopyFromBox.SelectedIndex = -1;
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var name = $"Preset {_session.ScenePresets.Count + 1}";
        _session.ScenePresets.Add(new SceneLayoutPreset
        {
            Name = name,
            Layers = _scene.Layers.Select(Clone).ToList()
        });
        FillPresets();
    }

    private void ApplyPreset(string name)
    {
        var user = _session.ScenePresets.FirstOrDefault(item => item.Name == name);
        if (user is not null)
        {
            for (var i = 0; i < _scene.Layers.Count && i < user.Layers.Count; i++)
            {
                if (_scene.Layers[i].Locked)
                    continue;
                var src = user.Layers[i];
                _scene.Layers[i].X = src.X;
                _scene.Layers[i].Y = src.Y;
                _scene.Layers[i].Width = src.Width;
                _scene.Layers[i].Height = src.Height;
                _scene.Layers[i].Opacity = src.Opacity;
                _scene.Layers[i].Z = src.Z;
                _scene.Layers[i].CropX = src.CropX;
                _scene.Layers[i].CropY = src.CropY;
                _scene.Layers[i].CropWidth = src.CropWidth;
                _scene.Layers[i].CropHeight = src.CropHeight;
                _scene.Layers[i].SizeLinked = src.SizeLinked;
                _scene.Layers[i].AudioFollow = src.AudioFollow;
                _scene.Layers[i].ClampCrop();
            }
            _scene.Layers.Sort((a, b) => b.Z.CompareTo(a.Z));
            NormalizeOrder();
            RefreshLayers();
            Settle();
            return;
        }
        if (name == "Full")
        {
            foreach (var layer in _scene.Layers.Where(item => !item.Locked))
            {
                layer.X = 0;
                layer.Y = 0;
                layer.Width = 1;
                layer.Height = 1;
                layer.ResetLayoutExtras();
            }
            RefreshLayers();
            Settle();
            return;
        }
        var boxes = SceneLayoutPresets.Boxes(name);
        var unlocked = _scene.Layers.Where(item => !item.Locked).ToList();
        for (var i = 0; i < unlocked.Count && i < boxes.Count; i++)
        {
            var (x, y, w, h) = boxes[i];
            unlocked[i].X = x;
            unlocked[i].Y = y;
            unlocked[i].Width = w;
            unlocked[i].Height = h;
            unlocked[i].ResetLayoutExtras();
        }
        RefreshLayers();
        Settle();
    }

    private async void Animation_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SceneAnimWindow(_scene, false, this);
        await ModalHost.ShowAsync(this, dialog);
    }

    private void AddTag_Click(object sender, RoutedEventArgs e) => _tags?.PromptAdd();

    private void OnClosedCore()
    {
        if (_live)
            Settle();
        else if (_onAir is { } snap)
            Revert(snap);
        ReleaseDraft();
        PreviewHost.ReleaseNative();
    }
}