using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Eiviz.Host.Dialogs;

public sealed partial class ColorPickWindow : Window, IModalDialog
{
    private bool? _accepted;

    public ColorPickWindow(Window? owner, string title, RgbColor color)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 360, 260);
        HostWindows.SetResizeMode(this, resizable: false);
        HostWindows.CenterOnOwner(this, owner);
        Title = title;
        PromptText.Text = title;
        Result = color.Clone();
        RSlider.Value = color.R;
        GSlider.Value = color.G;
        BSlider.Value = color.B;
        Paint();
    }

    public RgbColor Result { get; private set; }

    // WINUI: WPF's DialogResult is IModalDialog.Result; this window's own Result is the
    // picked colour, so the interface member is implemented explicitly to keep that name.
    bool? IModalDialog.Result
    {
        get => _accepted;
        set => _accepted = value;
    }

    private void Colour_Changed(object sender, RangeBaseValueChangedEventArgs e) => Paint();

    private void Paint()
    {
        if (Swatch is null)
            return;
        Result = new RgbColor
        {
            R = (byte)RSlider.Value,
            G = (byte)GSlider.Value,
            B = (byte)BSlider.Value
        };
        Swatch.Background = new SolidColorBrush(Color.FromArgb(255, Result.R, Result.G, Result.B));
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        _accepted = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
