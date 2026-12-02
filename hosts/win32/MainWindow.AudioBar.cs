using System.Windows;
using System.Windows.Controls.Primitives;

namespace Eiviz.Host;

public partial class MainWindow
{
    /// <summary>
    /// Pin the three audio-bar panels before a splitter drag so only the two
    /// columns next to the splitter change. The meter column is a star column;
    /// without pinning it would absorb the width change and the meters would
    /// move while the operator drags the overlay/stream boundary.
    /// </summary>
    private void AudioSplitter_DragStarted(object sender, DragStartedEventArgs e)
    {
        MeterColumn.Width = new GridLength(MeterColumn.ActualWidth);
        OverlayColumn.Width = new GridLength(OverlayColumn.ActualWidth);
        StreamColumn.Width = new GridLength(StreamColumn.ActualWidth);
    }

    /// <summary>
    /// Let the meter column take the remaining width again. The overlay and
    /// stream columns keep the widths the operator chose.
    /// </summary>
    private void AudioSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        MeterColumn.Width = new GridLength(1, GridUnitType.Star);
    }
}
