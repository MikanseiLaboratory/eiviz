using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Eiviz.Host.Interop;
// WINUI: System.IO is imported globally, so the shape has to be named explicitly.
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Eiviz.Host.Dialogs;

/// <summary>
/// Draws the recorded waveform of one angle, centred on where the channel is now:
/// everything left of the middle already happened, everything right of it is still
/// ahead. Each column is the min/max of the audio buckets it covers, which is how a
/// replay operator spots a quiet gap to cut on.
/// </summary>
/// <remarks>
/// WINUI: WinUI has no <c>OnRender(DrawingContext)</c>, so the strip is a <c>Canvas</c>
/// whose children are the marks, the shaded range and one <c>Path</c> holding the
/// per-column segments; they are rebuilt whenever the size or one of the values changes.
/// The waveform maths is the WPF control's, unchanged.
/// </remarks>
internal sealed class ReplayWaveform : Canvas
{
    private float[] _mins = [];
    private float[] _maxes = [];
    private uint _buckets;
    /// Buckets the mixer had to evict, so bucket 0 here is `_dropped` in absolute
    /// numbering.
    private uint _dropped;
    private uint _rate = 20;
    private double _fps = 60.0;
    private ulong _inFrame;
    private ulong _outFrame;
    private ulong _positionFrame;
    private bool _hasIn;
    private bool _hasOut;

    // WINUI: WPF drew with Pen/Brush; WinUI shapes carry the brush and the thickness.
    private static readonly Brush BackgroundBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x18, 0x18, 0x1C));
    private static readonly Brush WaveBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x6C, 0xD4, 0x8C));
    private static readonly Brush MarkBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xD1, 0x54));
    private static readonly Brush PlayheadBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xE0, 0x60, 0x60));
    /// <summary>The band between the marks: the clip being cut, at a glance.</summary>
    private static readonly Brush RangeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x33, 0x2C, 0x12));
    private static readonly Brush MiddleBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x40, 0x40, 0x48));

    private readonly Path _wave = new() { Stroke = WaveBrush, StrokeThickness = 1, IsHitTestVisible = false };
    private readonly Rectangle _range = new() { Fill = RangeBrush, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Line _inMark = new() { Stroke = MarkBrush, StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Line _outMark = new() { Stroke = MarkBrush, StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Line _playhead = new() { Stroke = PlayheadBrush, StrokeThickness = 2, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Line _middle = new() { Stroke = MiddleBrush, StrokeThickness = 1, IsHitTestVisible = false };
    /// <summary>WINUI: <c>ClipToBounds</c> is WPF-only; a clip rectangle does the same job.</summary>
    private readonly RectangleGeometry _clip = new();

    /// <summary>Raised while the operator drags across the waveform.</summary>
    public event Action<ulong>? SeekRequested;

    /// <summary>Shift-click: mark In on the frame under the pointer.</summary>
    public event Action<ulong>? InRequested;

    /// <summary>Ctrl-click: mark Out on the frame under the pointer.</summary>
    public event Action<ulong>? OutRequested;

    public ReplayWaveform()
    {
        MinHeight = 56;
        Background = BackgroundBrush;
        Clip = _clip;
        // The waveform is the seek bar: an operator who wants a different frame points
        // at it rather than nudging with a jog wheel.
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
        IsTabStop = true;
        Children.Add(_wave);
        Children.Add(_range);
        Children.Add(_inMark);
        Children.Add(_outMark);
        Children.Add(_playhead);
        Children.Add(_middle);
        // WINUI: no OnRender, so the strip is laid out by hand on every size change.
        SizeChanged += (_, _) => Render();
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => _captured = false;
    }

    /// <summary>
    /// Seconds drawn on each side of the playhead. Ten seconds reads like a jog wheel
    /// and still shows enough of the recording to find a cut.
    /// </summary>
    public double WindowSeconds { get; set; } = 10.0;

    public ulong InFrame
    {
        get => _inFrame;
        set { _inFrame = value; Render(); }
    }

    public ulong OutFrame
    {
        get => _outFrame;
        set { _outFrame = value; Render(); }
    }

    public ulong PositionFrame
    {
        get => _positionFrame;
        set { _positionFrame = value; Render(); }
    }

    public bool HasIn
    {
        get => _hasIn;
        set { _hasIn = value; Render(); }
    }

    public bool HasOut
    {
        get => _hasOut;
        set { _hasOut = value; Render(); }
    }

    /// Pulls the current waveform for an angle and repaints. Returns the number of
    /// buckets the mixer holds for it.
    public uint Refresh(uint angleId, double fps)
    {
        _fps = fps <= 0 ? 60.0 : fps;
        _rate = MixerNative.ReplayPeakRate();
        uint dropped = 0;
        uint count;
        unsafe
        {
            count = MixerNative.ReplayPeakCount(angleId, &dropped);
            if (_mins.Length < count)
            {
                _mins = new float[count];
                _maxes = new float[count];
            }
            if (count > 0)
            {
                fixed (float* mins = _mins)
                fixed (float* maxes = _maxes)
                {
                    var copied = MixerNative.ReplayCopyPeaks(angleId, 0, mins, maxes, count);
                    count = copied > 0 ? (uint)copied : 0;
                }
            }
        }
        _dropped = dropped;
        _buckets = count;
        Render();
        return _buckets;
    }

    /// The newest frame the waveform knows about.
    private double LatestFrame => _rate == 0 ? 0.0 : (_dropped + _buckets) * _fps / _rate;

    /// The frame drawn at the middle of the control: where the channel is, or the live
    /// edge when nothing is playing.
    private double CenterFrame =>
        _positionFrame != 0 ? Math.Min(_positionFrame, Math.Max(0.0, LatestFrame)) : LatestFrame;

    /// The frame under an x coordinate. Left of the middle is the past, right is what
    /// has not played yet.
    public ulong FrameAt(double x) =>
        FrameAtWindow(
            ActualWidth <= 0 ? 0.5 : Math.Clamp(x / ActualWidth, 0.0, 1.0),
            CenterFrame,
            Math.Max(1.0, WindowSeconds * _fps),
            LatestFrame);

    /// Maps a position across the drawn window to a recording frame: `ratio` 0 is the
    /// left edge (past), 1 the right edge (future). Clamped to what has been recorded.
    internal static ulong FrameAtWindow(double ratio, double center, double half, double latest)
    {
        var clamped = Math.Clamp(ratio, 0.0, 1.0);
        var frame = center - half + clamped * half * 2.0;
        var bounded = Math.Clamp(frame, 0.0, Math.Max(0.0, latest));
        return (ulong)Math.Max(0, bounded);
    }

    /// <summary>How close to a mark a press has to be, in pixels, to grab it.</summary>
    private const double GrabRadius = 6.0;

    /// <summary>Which mark the pointer is dragging, if any.</summary>
    private int _dragging;

    /// <summary>True while this control holds the pointer, the way <c>IsMouseCaptured</c> did.</summary>
    private bool _captured;

    /// <summary>Pixel position of a frame in the window the waveform is showing.</summary>
    private double PixelOf(ulong frame)
    {
        var center = CenterFrame;
        var half = Math.Max(1.0, WindowSeconds * _fps);
        var framesPerColumn = (2 * half) / Math.Max(1.0, ActualWidth);
        return (frame - (center - half)) / framesPerColumn;
    }

    /// <summary>The mark under a horizontal position, or 0 for none.</summary>
    private int MarkAt(double x)
    {
        if (_hasIn && Math.Abs(PixelOf(_inFrame) - x) <= GrabRadius)
            return 1;
        if (_hasOut && Math.Abs(PixelOf(_outFrame) - x) <= GrabRadius)
            return 2;
        return 0;
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var position = e.GetCurrentPoint(this).Position;
        var shift = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0;
        // A press on a mark grabs it, so the range can be trimmed where it is visible. A press
        // on the mark also seeks there, which is how an operator checks a cut point.
        var grabbed = MarkAt(position.X);
        if (grabbed != 0 && !shift)
        {
            _dragging = grabbed;
            _captured = CapturePointer(e.Pointer);
            Focus(FocusState.Programmatic);
            SeekRequested?.Invoke(grabbed == 1 ? _inFrame : _outFrame);
            e.Handled = true;
            return;
        }
        var frame = FrameAt(position.X);
        // A plain click moves the playhead, which is how an operator finds a quiet
        // moment. Shift marks In there and Ctrl marks Out there, so a cut can be struck
        // straight off the waveform: the waveform is where the quiet moment is visible,
        // and the frame under the pointer is the one being looked at. Without this an
        // operator had to seek, look away to the buttons, and press one; the playhead
        // kept running in between, so the cut landed somewhere other than the gap.
        if (shift)
        {
            InRequested?.Invoke(frame);
            e.Handled = true;
            return;
        }
        if ((e.KeyModifiers & VirtualKeyModifiers.Control) != 0)
        {
            OutRequested?.Invoke(frame);
            e.Handled = true;
            return;
        }
        _captured = CapturePointer(e.Pointer);
        Focus(FocusState.Programmatic);
        SeekRequested?.Invoke(frame);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_captured)
        {
            // The pointer over a mark is a handle, so it says so.
            ProtectedCursor = InputSystemCursor.Create(
                MarkAt(e.GetCurrentPoint(this).Position.X) != 0
                    ? InputSystemCursorShape.SizeWestEast
                    : InputSystemCursorShape.Arrow);
            return;
        }
        var frame = FrameAt(e.GetCurrentPoint(this).Position.X);
        if (_dragging == 1)
        {
            // In cannot pass Out: a clip with a negative length is not a clip.
            if (!_hasOut || frame < _outFrame)
                InRequested?.Invoke(frame);
            e.Handled = true;
            return;
        }
        if (_dragging == 2)
        {
            if (!_hasIn || frame > _inFrame)
                OutRequested?.Invoke(frame);
            e.Handled = true;
            return;
        }
        SeekRequested?.Invoke(frame);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        _dragging = 0;
        if (_captured)
            ReleasePointerCapture(e.Pointer);
        _captured = false;
        e.Handled = true;
    }

    /// Bucket index of a video frame, in absolute numbering.
    public long BucketOf(ulong frame) =>
        _rate == 0 ? 0 : (long)(frame * _rate / _fps);

    /// <summary>
    /// Paints the strip: the columns of the waveform, the shaded range, the two marks,
    /// the playhead and the middle line, in the order the WPF control drew them.
    /// </summary>
    private void Render()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 2 || height < 4)
            return;
        _clip.Rect = new Windows.Foundation.Rect(0, 0, width, height);
        var middle = height / 2;
        var columns = (int)width;
        _middle.X1 = 0;
        _middle.Y1 = middle;
        _middle.X2 = width;
        _middle.Y2 = middle;

        if (_buckets > 0)
        {
            var center = CenterFrame;
            var half = Math.Max(1.0, WindowSeconds * _fps);
            var from = center - half;
            var to = center + half;
            var framesPerColumn = (to - from) / columns;
            var first = (long)_dropped;
            var last = first + _buckets;
            var geometry = new PathGeometry();
            for (var column = 0; column < columns; column++)
            {
                var frameFrom = from + column * framesPerColumn;
                var frameTo = frameFrom + framesPerColumn;
                var bucketFrom = Math.Max(first, BucketOfFrame(frameFrom));
                var bucketTo = Math.Min(last, BucketOfFrame(frameTo) + 1);
                if (bucketTo <= bucketFrom)
                    continue;
                var low = float.MaxValue;
                var high = float.MinValue;
                for (var bucket = bucketFrom; bucket < bucketTo; bucket++)
                {
                    var index = (int)(bucket - first);
                    if (index < 0 || index >= _buckets)
                        continue;
                    low = Math.Min(low, _mins[index]);
                    high = Math.Max(high, _maxes[index]);
                }
                if (low > high)
                    continue;
                var scale = middle - 2;
                var y1 = middle - high * scale;
                var y2 = middle - low * scale;
                // One figure per column, so the columns stay apart instead of being joined
                // by the diagonals a single polyline would draw between them.
                geometry.Figures.Add(new PathFigure
                {
                    StartPoint = new Point(column + 0.5, y1),
                    Segments = { new LineSegment { Point = new Point(column + 0.5, y2) } },
                });
            }
            _wave.Data = geometry;
            // The clip being cut, shaded. The marks alone are two hairlines; the band is what
            // says "this stretch is my highlight" without the operator tracing either one.
            if (_hasIn && _hasOut && _outFrame > _inFrame)
            {
                var left = Math.Max(from, (double)_inFrame);
                var right = Math.Min(to, (double)_outFrame);
                if (right > left)
                {
                    var x0 = (left - from) / framesPerColumn;
                    var x1 = (right - from) / framesPerColumn;
                    Canvas.SetLeft(_range, x0);
                    Canvas.SetTop(_range, 0);
                    _range.Width = x1 - x0;
                    _range.Height = height;
                    _range.Visibility = Visibility.Visible;
                }
                else
                {
                    _range.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                _range.Visibility = Visibility.Collapsed;
            }
            DrawMarker(_inMark, _inFrame, from, to, height, _hasIn);
            DrawMarker(_outMark, _outFrame, from, to, height, _hasOut);
            DrawMarker(_playhead, _positionFrame, from, to, height, _positionFrame != 0);
        }
        else
        {
            _wave.Data = null;
            _range.Visibility = Visibility.Collapsed;
            _inMark.Visibility = Visibility.Collapsed;
            _outMark.Visibility = Visibility.Collapsed;
            _playhead.Visibility = Visibility.Collapsed;
        }
    }

    private long BucketOfFrame(double frame) =>
        _rate == 0 ? 0 : (long)(frame * _rate / Math.Max(1.0, _fps));

    private void DrawMarker(
        Line line,
        ulong frame,
        double from,
        double to,
        double height,
        bool visible)
    {
        if (!visible || to <= from || frame < from || frame > to)
        {
            line.Visibility = Visibility.Collapsed;
            return;
        }
        var x = (frame - from) * ActualWidth / (to - from);
        line.X1 = x;
        line.Y1 = 0;
        line.X2 = x;
        line.Y2 = height;
        line.Visibility = Visibility.Visible;
    }
}
