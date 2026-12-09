using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Eiviz.Host.Preview;

/// <summary>
/// Lays a single child out at a fixed 16:9 (or whichever ratio the caller sets) inside the
/// space it is given, centred, with an optional header strip reserved at the top. WinUI's
/// <c>Viewbox</c> scales but does not letterbox a live surface, so the host keeps the WPF
/// control's arithmetic.
/// </summary>
public sealed partial class AspectBox : Panel
{
    public static readonly DependencyProperty RatioWidthProperty = DependencyProperty.Register(
        nameof(RatioWidth), typeof(double), typeof(AspectBox), new PropertyMetadata(16.0));

    public static readonly DependencyProperty RatioHeightProperty = DependencyProperty.Register(
        nameof(RatioHeight), typeof(double), typeof(AspectBox), new PropertyMetadata(9.0));

    public static readonly DependencyProperty HeaderHeightProperty = DependencyProperty.Register(
        nameof(HeaderHeight), typeof(double), typeof(AspectBox), new PropertyMetadata(0.0));

    public double RatioWidth
    {
        get => (double)GetValue(RatioWidthProperty);
        set => SetValue(RatioWidthProperty, value);
    }

    public double RatioHeight
    {
        get => (double)GetValue(RatioHeightProperty);
        set => SetValue(RatioHeightProperty, value);
    }

    public double HeaderHeight
    {
        get => (double)GetValue(HeaderHeightProperty);
        set => SetValue(HeaderHeightProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = Snap(Fit(availableSize));
        foreach (var child in Children)
            child.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = Snap(Fit(finalSize));
        var x = Math.Max(0, Math.Floor((finalSize.Width - size.Width) / 2));
        var y = Math.Max(0, Math.Floor((finalSize.Height - size.Height) / 2));
        foreach (var child in Children)
            child.Arrange(new Rect(x, y, size.Width, size.Height));
        return finalSize;
    }

    private Size Fit(Size limit)
    {
        var header = Math.Max(0, HeaderHeight);
        var ratioWidth = Math.Max(1, RatioWidth);
        var ratioHeight = Math.Max(1, RatioHeight);
        var aspect = ratioWidth / ratioHeight;
        var width = double.IsInfinity(limit.Width) ? ratioWidth : Math.Max(2, limit.Width);
        var height = double.IsInfinity(limit.Height) ? ratioHeight + header : Math.Max(2 + header, limit.Height);
        var videoHeight = Math.Max(2, height - header);
        if (width / videoHeight > aspect)
            return new Size(videoHeight * aspect, videoHeight + header);
        return new Size(width, width / aspect + header);
    }

    private Size Snap(Size size)
    {
        var scale = Math.Max(1e-6, XamlRoot?.RasterizationScale ?? 1.0);
        return new Size(
            Math.Max(2, Math.Floor(size.Width * scale) / scale),
            Math.Max(2, Math.Floor(size.Height * scale) / scale));
    }
}
