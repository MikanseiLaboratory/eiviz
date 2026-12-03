using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Eiviz.Host.Controls;

/// <summary>
/// WinUI 3 has no WrapPanel and the Community Toolkit does not ship one. The scene strip
/// and a few dialog rows wrap their children horizontally, so the host keeps a small one
/// instead of pulling in another package.
/// </summary>
public sealed partial class WrapPanel : Panel
{
    public static readonly DependencyProperty ItemWidthProperty = DependencyProperty.Register(
        nameof(ItemWidth), typeof(double), typeof(WrapPanel), new PropertyMetadata(double.NaN));

    public static readonly DependencyProperty ItemHeightProperty = DependencyProperty.Register(
        nameof(ItemHeight), typeof(double), typeof(WrapPanel), new PropertyMetadata(double.NaN));

    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var lineWidth = 0.0;
        var lineHeight = 0.0;
        var totalWidth = 0.0;
        var totalHeight = 0.0;
        foreach (var child in Children)
        {
            var width = double.IsNaN(ItemWidth) ? availableSize.Width : ItemWidth;
            var height = double.IsNaN(ItemHeight) ? availableSize.Height : ItemHeight;
            child.Measure(new Size(width, height));
            var desired = child.DesiredSize;
            if (lineWidth + desired.Width > availableSize.Width && lineWidth > 0)
            {
                totalWidth = Math.Max(totalWidth, lineWidth);
                totalHeight += lineHeight;
                lineWidth = 0;
                lineHeight = 0;
            }
            lineWidth += desired.Width;
            lineHeight = Math.Max(lineHeight, desired.Height);
        }
        totalWidth = Math.Max(totalWidth, lineWidth);
        totalHeight += lineHeight;
        return new Size(totalWidth, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        var y = 0.0;
        var lineHeight = 0.0;
        foreach (var child in Children)
        {
            var desired = child.DesiredSize;
            if (x + desired.Width > finalSize.Width && x > 0)
            {
                x = 0;
                y += lineHeight;
                lineHeight = 0;
            }
            child.Arrange(new Rect(x, y, desired.Width, desired.Height));
            x += desired.Width;
            lineHeight = Math.Max(lineHeight, desired.Height);
        }
        return finalSize;
    }
}
