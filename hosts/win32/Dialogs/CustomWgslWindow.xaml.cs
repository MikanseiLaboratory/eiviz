using System.IO;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Eiviz.Host.Interop;

namespace Eiviz.Host.Dialogs;

public sealed partial class CustomWgslWindow : Window, IModalDialog
{
    public const string WgslTemplate =
        """
        fn user_transition(uv: vec2<f32>, t: f32) -> vec4<f32> {
            let a = textureSample(pgm_tex, src_samp, uv);
            let b = textureSample(pvw_tex, src_samp, uv);
            let prev = textureSample(prev_tex, src_samp, uv);
            let w = 1.0 - smoothstep(t - 0.04, t + 0.04, uv.x);
            return mix(mix(a, prev, 0.15 * t), b, w);
        }
        """;

    public CustomWgslWindow(Window? owner, string? wgsl)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 720, 520);
        HostWindows.CenterOnOwner(this, owner);
        Editor.Text = string.IsNullOrWhiteSpace(wgsl) ? WgslTemplate : wgsl;
        Validate(silent: true);
    }

    public string Wgsl { get; private set; } = "";
    public bool? Result { get; set; }

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        // WINUI: Microsoft.Win32.OpenFileDialog is gone; FilePicker is the WinUI chooser and it is async.
        var path = await FilePicker.PickOpenAsync(this, [".wgsl", "*"]);
        if (path is null)
            return;
        Editor.Text = File.ReadAllText(path);
        Validate(silent: false);
    }

    private void Validate_Click(object sender, RoutedEventArgs e) => Validate(silent: false);

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!Validate(silent: false))
            return;
        Wgsl = Editor.Text;
        Result = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private bool Validate(bool silent)
    {
        var code = MixerNative.ValidateCustomWgsl(Editor.Text);
        if (code == 0)
        {
            StatusText.Foreground = new SolidColorBrush(Colors.LightGreen);
            StatusText.Text = "Valid WGSL. user_transition will be used.";
            return true;
        }
        StatusText.Foreground = new SolidColorBrush(Colors.Salmon);
        var error = MixerNative.LastErrorText();
        StatusText.Text = string.IsNullOrWhiteSpace(error) ? "Invalid WGSL." : error;
        if (!silent)
            return false;
        return false;
    }
}
