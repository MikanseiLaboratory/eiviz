using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Eiviz.Host;

public partial class MainWindow
{
    /// <summary>
    /// Pin the three audio-bar panels before a splitter drag so only the two
    /// columns next to the splitter change. The meter column is a star column;
    /// without pinning it would absorb the width change and the meters would
    /// move while the operator drags the overlay/stream boundary.
    /// </summary>
    private void AudioSplitter_DragStarted(object sender, PointerRoutedEventArgs e)
    {
        if (!TryAudioColumns(sender, out var meter, out var overlay, out var stream))
            return;
        meter.Width = new GridLength(meter.ActualWidth);
        overlay.Width = new GridLength(overlay.ActualWidth);
        stream.Width = new GridLength(stream.ActualWidth);
    }

    /// <summary>
    /// Let the meter column take the remaining width again. The overlay and
    /// stream columns keep the widths the operator chose.
    /// </summary>
    private void AudioSplitter_DragCompleted(object sender, PointerRoutedEventArgs e)
    {
        if (!TryAudioColumns(sender, out var meter, out _, out _))
            return;
        meter.Width = new GridLength(1, GridUnitType.Star);
    }

    // WINUI: the ported XAML keeps the audio-bar columns unnamed (WPF addressed them as
    // MeterColumn/OverlayColumn/StreamColumn), so the same three ColumnDefinitions are read
    // from the splitter's parent grid by their unchanged indexes instead of generated fields.
    private static bool TryAudioColumns(
        object sender,
        out ColumnDefinition meter,
        out ColumnDefinition overlay,
        out ColumnDefinition stream)
    {
        meter = overlay = stream = null!;
        if (sender is not FrameworkElement splitter || splitter.Parent is not Grid grid)
            return false;
        var columns = grid.ColumnDefinitions;
        if (columns.Count < 5)
            return false;
        meter = columns[0];
        overlay = columns[2];
        stream = columns[4];
        return true;
    }
}
