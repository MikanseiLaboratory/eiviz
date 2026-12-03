using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Eiviz.Host.Preview;

internal enum StripLamp
{
    Off,
    On,
    Warn,
    Fault
}

/// <summary>
/// One stream or overlay on/off strip with its lamp colour. WinUI has no
/// <c>FrameworkElementFactory</c>, so the WPF template built in code is gone; the app-wide
/// ToggleButton template already draws the same flat lamp, and this control only sets the
/// brushes and the label.
/// </summary>
internal sealed class OverlayStrip : StackPanel
{
    private static readonly SolidColorBrush WarnBrush = Brush(Color.FromArgb(255, 0xF9, 0xA8, 0x25));
    private static readonly SolidColorBrush FaultBrush = Brush(Color.FromArgb(255, 0xC6, 0x28, 0x28));
    private static readonly SolidColorBrush WarnText = Brush(Color.FromArgb(255, 0x11, 0x11, 0x11));
    private static readonly SolidColorBrush FaultText = Brush(Colors.White);

    private readonly ToggleButton _button;
    private StripLamp _lamp = StripLamp.On;
    private string? _tip;

    public OverlayStrip(string name, bool enabled, Action<bool> changed)
    {
        Width = 56;
        Margin = new Thickness(0, 0, 10, 0);
        Orientation = Orientation.Vertical;
        Children.Add(new TextBlock
        {
            Text = name,
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(Colors.Silver),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _button = new ToggleButton
        {
            IsChecked = enabled,
            Height = 88,
            Width = 36,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Content = enabled ? "ON" : "OFF",
            FontSize = 11
        };
        var ready = false;
        _button.Checked += (_, _) =>
        {
            _button.Content = "ON";
            Paint();
            if (ready)
                changed(true);
        };
        _button.Unchecked += (_, _) =>
        {
            _button.Content = "OFF";
            Paint();
            if (ready)
                changed(false);
        };
        Children.Add(_button);
        Loaded += (_, _) =>
        {
            ready = true;
            Paint();
        };
        Paint();
    }

    public void SetLamp(StripLamp lamp, string? tip)
    {
        if (_lamp == lamp && _tip == tip)
            return;
        _lamp = lamp;
        _tip = tip;
        ToolTipService.SetToolTip(_button, string.IsNullOrWhiteSpace(tip) ? null : tip);
        Paint();
    }

    private void Paint()
    {
        var on = _button.IsChecked == true && _lamp != StripLamp.Off;
        if (!on)
        {
            _button.Background = ThemeLookup.Brush("ToggleOffBackground");
            _button.BorderBrush = ThemeLookup.Brush("ToggleOffBorder");
            _button.Foreground = ThemeLookup.Brush("ToggleOffForeground");
            _button.FontWeight = FontWeights.Normal;
            return;
        }
        _button.FontWeight = FontWeights.Bold;
        switch (_lamp)
        {
            case StripLamp.Warn:
                _button.Background = WarnBrush;
                _button.BorderBrush = WarnBrush;
                _button.Foreground = WarnText;
                break;
            case StripLamp.Fault:
                _button.Background = FaultBrush;
                _button.BorderBrush = FaultBrush;
                _button.Foreground = FaultText;
                break;
            default:
                _button.Background = ThemeLookup.Brush("ToggleOnBackground");
                _button.BorderBrush = ThemeLookup.Brush("ToggleOnBorder");
                _button.Foreground = ThemeLookup.Brush("ToggleOnForeground");
                break;
        }
    }

    private static SolidColorBrush Brush(Color color) => new(color);
}
