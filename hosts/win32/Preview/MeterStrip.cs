using CommunityToolkit.WinUI.Controls;
using Eiviz.Host.I18n;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
// WINUI: the Community Toolkit also ships a WrapPanel, so the host's ItemWidth/ItemHeight
// panel is bound explicitly to keep the route grid of the WPF layout.
using WrapPanel = Eiviz.Host.Controls.WrapPanel;

namespace Eiviz.Host.Preview;

internal enum MeterKind
{
    Bus,
    Input
}

internal sealed class MeterStrip : StackPanel
{
    private static readonly FontFamily IconFont = new("Segoe MDL2 Assets");
    private static readonly SolidColorBrush SilverBrush = new(Colors.Silver);
    private const string IconSpeaker = "\uE767";
    private const string IconMute = "\uE74F";
    private const string IconSettings = "\uE713";
    private const string IconHeadphones = "\uE7F6";
    private const int MeterSegments = 24;
    private readonly Rectangle[] _left = Segments();
    private readonly Rectangle[] _right = Segments();
    private readonly Rectangle _leftPeakLine = PeakLine();
    private readonly Rectangle _rightPeakLine = PeakLine();
    private int _leftLit = -1;
    private int _rightLit = -1;
    private static readonly SolidColorBrush SegOff = new(Color.FromArgb(255, 0x2A, 0x2A, 0x2A));
    private static readonly SolidColorBrush SegGreen = new(Color.FromArgb(255, 0x62, 0xC8, 0x4E));
    private static readonly SolidColorBrush SegYellow = new(Color.FromArgb(255, 0xE0, 0xC0, 0x40));
    private static readonly SolidColorBrush SegRed = new(Color.FromArgb(255, 0xE0, 0x52, 0x52));
    private static readonly SolidColorBrush SegPeak = new(Colors.White);

    private static Rectangle[] Segments() =>
        Enumerable.Range(0, MeterSegments).Select(_ => new Rectangle()).ToArray();

    private static Rectangle PeakLine() => new() { Height = 2, Fill = SegPeak, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Slider _fader;
    private readonly ToggleButton _mute;
    private readonly TextBlock _dbText;
    private readonly WrapPanel _routes = new()
    {
        Margin = new Thickness(0, 4, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
        ItemHeight = 22
    };
    private readonly bool _showRoutes;
    private readonly Button _listen;
    private float _leftPeak;
    private float _rightPeak;
    private float _leftDb = float.NegativeInfinity;
    private float _rightDb = float.NegativeInfinity;
    private bool _syncing;
    private const double BarHeight = 88;

    public MeterKind Kind { get; }
    public ulong TargetId { get; }
    public IReadOnlyList<ulong> Routes { get; private set; } = [];
    private ulong[] _followed = [];
    public event Action<ulong, ulong>? FollowCleared;
    public float Gain { get; private set; } = 1;
    public bool Mute { get; private set; }
    public event Action<ulong, IReadOnlyList<ulong>>? RoutesChanged;
    public event Action<MeterStrip>? ListenRequested;
    public event Action<ulong, float, bool>? FaderChanged;
    public event Action<ulong>? OpenRequested;

    public MeterStrip(
        MeterKind kind,
        ulong targetId,
        string name,
        float gain,
        bool mute,
        bool showFader = true,
        bool showOpen = false,
        bool showRoutes = true,
        bool showListen = true)
    {
        Kind = kind;
        TargetId = targetId;
        Gain = gain < 0 ? 1 : gain;
        Mute = mute;
        _showRoutes = showRoutes;
        Width = 112;
        Margin = new Thickness(0, 0, 10, 0);
        Orientation = Orientation.Vertical;
        VerticalAlignment = VerticalAlignment.Top;
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Height = 16 };
        if (showOpen)
        {
            // WINUI: WinUI's default button minimum height would raise the WPF button
            // heights, so the strip buttons pin MinHeight=0.
            var gear = new Button
            {
                Content = IconSettings,
                FontFamily = IconFont,
                FontSize = 11,
                Width = 20,
                Height = 16,
                MinHeight = 0,
                Padding = new Thickness(0)
            };
            ToolTipService.SetToolTip(gear, Loc.T("audio.settings"));
            gear.Click += (_, _) => OpenRequested?.Invoke(TargetId);
            DockPanel.SetDock(gear, Dock.Right);
            title.Children.Add(gear);
        }
        title.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = SilverBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        Children.Add(title);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(ScaleMarks());
        row.Children.Add(Track(_left, _leftPeakLine));
        row.Children.Add(Track(_right, _rightPeakLine));
        _fader = new Slider
        {
            Orientation = Orientation.Vertical,
            Minimum = 0,
            Maximum = 1,
            Value = GainToSlider(Gain),
            Height = BarHeight,
            Width = 18,
            // WinUI snaps a slider to StepFrequency (default 1), which turned the 0..1
            // fader into a two-position switch.
            StepFrequency = 0.001,
            Margin = new Thickness(4, 0, 0, 0),
            Foreground = SilverBrush
        };
        _fader.ValueChanged += (_, _) =>
        {
            if (_syncing)
                return;
            Gain = SliderToGain(_fader.Value);
            FaderChanged?.Invoke(TargetId, Gain, Mute);
        };
        if (showFader)
            row.Children.Add(_fader);
        Children.Add(row);
        _dbText = new TextBlock
        {
            Text = "−∞ dB",
            FontSize = 10,
            Foreground = SilverBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0)
        };
        Children.Add(_dbText);
        _mute = new ToggleButton
        {
            Content = MuteGlyph(mute),
            FontFamily = IconFont,
            FontSize = 12,
            Width = 26,
            Height = 22,
            MinHeight = 0,
            Margin = new Thickness(0, 0, 2, 0),
            IsChecked = !mute
        };
        ToolTipService.SetToolTip(_mute, "Mute");
        // WINUI: the WPF handler read IsChecked inside Click; WinUI reports the new state
        // through Checked/Unchecked, and SyncFrom's IsChecked write is already under _syncing.
        _mute.Checked += (_, _) => CommitMute();
        _mute.Unchecked += (_, _) => CommitMute();
        _listen = new Button
        {
            Content = IconHeadphones,
            FontFamily = IconFont,
            FontSize = 12,
            Width = 26,
            Height = 22,
            MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        ToolTipService.SetToolTip(_listen, Loc.T("audio.listen"));
        _listen.Click += (_, _) => ListenRequested?.Invoke(this);
        SetListening(false);
        if (showListen)
            Children.Add(_listen);
        if (showRoutes)
        {
            Children.Add(_routes);
            _routes.Children.Add(_mute);
        }
        if (showOpen)
        {
            // WINUI: MouseLeftButtonDown has no ClickCount; a double tap is DoubleTapped.
            DoubleTapped += (_, _) => OpenRequested?.Invoke(TargetId);
        }
    }

    public static (float L, float R) PostPeak(float left, float right, float gain, bool mute)
    {
        if (mute)
            return (0, 0);
        var scale = gain < 0 ? 1 : gain;
        return (left * scale, right * scale);
    }

    public void SyncFrom(float gain, bool mute)
    {
        _syncing = true;
        Gain = gain < 0 ? 1 : gain;
        Mute = mute;
        _fader.Value = GainToSlider(Gain);
        _mute.IsChecked = !mute;
        _mute.Content = MuteGlyph(mute);
        _syncing = false;
    }

    public void SetLevels(float left, float right)
    {
        _leftDb = ToDb(left);
        _rightDb = ToDb(right);
        _leftPeak = Math.Max(_leftPeak * 0.82f, ToMeter(left));
        _rightPeak = Math.Max(_rightPeak * 0.82f, ToMeter(right));
        PaintSegments(_left, ref _leftLit, _leftPeak);
        PaintSegments(_right, ref _rightLit, _rightPeak);
        _leftPeakLine.Margin = new Thickness(0, 0, 0, Math.Clamp(_leftPeak * BarHeight - 2, 0, BarHeight - 2));
        _rightPeakLine.Margin = new Thickness(0, 0, 0, Math.Clamp(_rightPeak * BarHeight - 2, 0, BarHeight - 2));
        var peak = Math.Max(_leftDb, _rightDb);
        _dbText.Text = float.IsNegativeInfinity(peak) ? "−∞ dB" : $"{peak:0} dB";
    }

    private void CommitMute()
    {
        if (_syncing)
            return;
        Mute = _mute.IsChecked != true;
        _mute.Content = MuteGlyph(Mute);
        FaderChanged?.Invoke(TargetId, Gain, Mute);
    }

    private static float ToMeter(float linear)
    {
        if (linear <= 1e-5f)
            return 0;
        var db = 20f * MathF.Log10(linear);
        return Math.Clamp((db + 60f) / 60f, 0f, 1f);
    }

    private static float ToDb(float linear) =>
        linear <= 1e-5f ? float.NegativeInfinity : 20f * MathF.Log10(linear);

    public void Decay() => SetLevels(0, 0);

    public static float SliderToGain(double slider)
    {
        if (slider <= 0.001)
            return 0;
        var db = (float)(slider * 72.0 - 60.0);
        return MathF.Pow(10f, db / 20f);
    }

    public static double GainToSlider(float gain)
    {
        if (gain <= 1e-6f)
            return 0;
        var db = 20f * MathF.Log10(gain);
        return Math.Clamp((db + 60.0) / 72.0, 0, 1);
    }

    public void SetRoutes(IReadOnlyList<MixingUnitEntry> units, IReadOnlyList<ulong> selected, IReadOnlyList<ulong>? followed = null)
    {
        Routes = selected.ToArray();
        if (followed is not null)
            _followed = followed.ToArray();
        if (!_showRoutes)
            return;
        _routes.Children.Clear();
        if (Kind == MeterKind.Input)
        {
            foreach (var unit in units)
            {
                var unitId = unit.Id;
                var button = new Button
                {
                    Width = 44,
                    Height = 22,
                    MinHeight = 0,
                    Margin = new Thickness(0, 0, 2, 2),
                    Padding = new Thickness(0)
                };
                ToolTipService.SetToolTip(button, Loc.Format("audio.routeTip", unit.Name));
                PaintRoute(button, RouteShown(unitId), unit.Id);
                button.Click += (_, _) => ToggleRoute(button, unitId);
                _routes.Children.Add(button);
            }
        }
        _routes.Children.Add(_mute);
    }

    private bool RouteShown(ulong unitId) => Routes.Contains(unitId) || _followed.Contains(unitId);

    private void ToggleRoute(Button button, ulong unitId)
    {
        var shown = RouteShown(unitId);
        if (shown && _followed.Contains(unitId))
        {
            _followed = _followed.Where(id => id != unitId).ToArray();
            FollowCleared?.Invoke(TargetId, unitId);
        }
        var next = Routes.ToHashSet();
        if (shown)
            next.Remove(unitId);
        else
            next.Add(unitId);
        Routes = next.Order().ToArray();
        PaintRoute(button, RouteShown(unitId), unitId);
        RoutesChanged?.Invoke(TargetId, Routes);
    }

    public void SetListening(bool on)
    {
        OnOffLook.Apply(_listen, on);
        ToolTipService.SetToolTip(_listen, Loc.T(on ? "audio.listening" : "audio.listen"));
    }

    private static void PaintRoute(Button button, bool on, ulong unitId)
    {
        OnOffLook.Apply(button, on);
        button.FontSize = 11;
        button.Content = "MU" + unitId;
    }

    private static object MuteGlyph(bool muted) => muted ? IconMute : IconSpeaker;

    private static Grid ScaleMarks()
    {
        var grid = new Grid { Width = 22, Height = BarHeight, Margin = new Thickness(0, 0, 2, 0) };
        grid.Children.Add(Tick(0, "0"));
        grid.Children.Add(Tick(-20, "−20"));
        return grid;
    }

    private static Canvas Tick(float db, string label)
    {
        var y = BarHeight * (1.0 - ((db + 60.0) / 60.0));
        var canvas = new Canvas { Width = 22, Height = BarHeight };
        var line = new Line
        {
            X1 = 14,
            X2 = 22,
            Y1 = y,
            Y2 = y,
            Stroke = new SolidColorBrush(Color.FromArgb(255, 0x88, 0x88, 0x88)),
            StrokeThickness = 1
        };
        var text = new TextBlock
        {
            Text = label,
            FontSize = 9,
            Foreground = ThemeLookup.Brush("DimForeground") ?? new SolidColorBrush(Color.FromArgb(255, 0xAA, 0xAA, 0xAA))
        };
        Canvas.SetTop(text, Math.Max(0, y - 7));
        canvas.Children.Add(line);
        canvas.Children.Add(text);
        return canvas;
    }

    private static Border Track(Rectangle[] segments, Rectangle peakLine)
    {
        var track = new Border
        {
            Width = 10,
            Height = BarHeight,
            Background = ThemeLookup.Brush("ListBackground") ?? new SolidColorBrush(Color.FromArgb(255, 0x22, 0x22, 0x22)),
            Margin = new Thickness(2, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Bottom
        };
        var grid = new Grid { Width = 10, Height = BarHeight };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var segment in segments)
        {
            segment.Width = 10;
            segment.Height = (BarHeight / MeterSegments) - 1;
            segment.Margin = new Thickness(0, 0.5, 0, 0.5);
            stack.Children.Add(segment);
        }
        grid.Children.Add(stack);
        peakLine.Width = 10;
        peakLine.VerticalAlignment = VerticalAlignment.Bottom;
        grid.Children.Add(peakLine);
        var canvas = new Canvas { Width = 10, Height = BarHeight };
        canvas.Children.Add(MarkerLine(0));
        canvas.Children.Add(MarkerLine(-20));
        grid.Children.Add(canvas);
        track.Child = grid;
        return track;
    }

    private static void PaintSegments(Rectangle[] segments, ref int lit, float level)
    {
        var count = Math.Clamp((int)Math.Round(level * MeterSegments), 0, MeterSegments);
        if (count == lit)
            return;
        lit = count;
        for (var i = 0; i < MeterSegments; i++)
        {
            // Index 0 is the top of the bar, so the lit segments grow upwards from the bottom.
            var fromBottom = MeterSegments - 1 - i;
            var brush = fromBottom < count
                ? (i < 3 ? SegRed : i < 7 ? SegYellow : SegGreen)
                : SegOff;
            if (!ReferenceEquals(segments[i].Fill, brush))
                segments[i].Fill = brush;
        }
    }

    private static Line MarkerLine(float db)
    {
        var y = BarHeight * (1.0 - ((db + 60.0) / 60.0));
        return new Line
        {
            X1 = 0,
            X2 = 10,
            Y1 = y,
            Y2 = y,
            Stroke = new SolidColorBrush(Color.FromArgb(0xA0, 0xEE, 0xEE, 0xEE)),
            StrokeThickness = 1,
            StrokeDashArray = db == 0 ? null : new DoubleCollection { 1, 1 }
        };
    }

    private static LinearGradientBrush MeterFill()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 1),
            EndPoint = new Point(0, 0)
        };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0x43, 0xA0, 0x47), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0xF9, 0xA8, 0x25), Offset = 0.72 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0xC6, 0x28, 0x28), Offset = 1 });
        return brush;
    }

    private static Rectangle MakeBar() => new()
    {
        Fill = MeterFill(),
        Height = 1,
        VerticalAlignment = VerticalAlignment.Bottom
    };
}