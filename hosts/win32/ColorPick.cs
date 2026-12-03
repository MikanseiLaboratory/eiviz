using CommunityToolkit.WinUI.Controls;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace Eiviz.Host;

internal static class ColorPick
{
    public static Button Swatch(Func<(float R, float G, float B)> get, Action<float, float, float> set)
    {
        var btn = new Button
        {
            Height = 26,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 4)
        };
        void Paint()
        {
            var (r, g, b) = get();
            var color = ToColor(r, g, b);
            btn.Background = new SolidColorBrush(color);
            btn.Content = $"  #{color.R:X2}{color.G:X2}{color.B:X2}";
            btn.Foreground = new SolidColorBrush(color.R + color.G + color.B > 380 ? Colors.Black : Colors.White);
        }
        Paint();
        btn.Click += async (_, _) =>
        {
            var (r, g, b) = get();
            var win = new Window { Title = "Color" };
            var red = new Slider { Minimum = 0, Maximum = 1, StepFrequency = 0.001, Value = Clamp01(r) };
            var green = new Slider { Minimum = 0, Maximum = 1, StepFrequency = 0.001, Value = Clamp01(g) };
            var blue = new Slider { Minimum = 0, Maximum = 1, StepFrequency = 0.001, Value = Clamp01(b) };
            var preview = new Border { Height = 28, Margin = new Thickness(0, 8, 0, 8) };
            void RefreshPreview() =>
                preview.Background = new SolidColorBrush(ToColor((float)red.Value, (float)green.Value, (float)blue.Value));
            red.ValueChanged += (_, _) => RefreshPreview();
            green.ValueChanged += (_, _) => RefreshPreview();
            blue.ValueChanged += (_, _) => RefreshPreview();
            RefreshPreview();
            // WINUI: Button has no IsDefault/IsCancel; accelerators keep Enter and Escape meaning the same.
            var ok = new Button { Content = "OK", Width = 72, Height = 26 };
            ok.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Enter });
            ok.Click += (_, _) =>
            {
                set((float)red.Value, (float)green.Value, (float)blue.Value);
                Paint();
                win.Close();
            };
            var cancel = new Button { Content = "Cancel", Width = 72, Height = 26, Margin = new Thickness(8, 0, 0, 0) };
            cancel.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Escape });
            cancel.Click += (_, _) => win.Close();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            var stack = new StackPanel { Margin = new Thickness(12) };
            stack.Children.Add(Row("R", red));
            stack.Children.Add(Row("G", green));
            stack.Children.Add(Row("B", blue));
            stack.Children.Add(preview);
            stack.Children.Add(buttons);
            win.Content = stack;
            var owner = OwnerWindow(btn);
            HostWindows.Init(win);
            HostDialog.Apply(win);
            HostWindows.SetOwner(win, owner);
            HostWindows.SetClientSize(win, 280, 200);
            HostWindows.SetResizeMode(win, resizable: false);
            HostWindows.CenterOnOwner(win, owner);
            await ModalHost.ShowAsync(owner, win);
        };
        return btn;
    }

    /// <summary>
    /// WPF's <c>Window.GetWindow(element)</c> has no WinUI equivalent: a XamlRoot does not
    /// name its window, so the registered windows are matched on their content root.
    /// </summary>
    private static Window? OwnerWindow(FrameworkElement element)
    {
        if (element.XamlRoot?.Content is not { } content)
            return null;
        foreach (var window in WindowRegistry.Snapshot())
        {
            if (ReferenceEquals(window.Content, content))
                return window;
        }
        return null;
    }

    private static DockPanel Row(string label, Slider slider)
    {
        slider.Width = 160;
        // WINUI: TextBox's default minimum width is 64, so MinWidth=0 keeps the 40px box of the WPF layout.
        var box = new TextBox { Width = 40, MinWidth = 0, Margin = new Thickness(8, 0, 0, 0), Text = ByteText(slider.Value) };
        slider.ValueChanged += (_, _) => box.Text = ByteText(slider.Value);
        box.LostFocus += (_, _) =>
        {
            if (int.TryParse(box.Text, out var n))
                slider.Value = Math.Clamp(n, 0, 255) / 255.0;
        };
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        row.Children.Add(new TextBlock
        {
            Text = label,
            Width = 18,
            VerticalAlignment = VerticalAlignment.Center,
            // WINUI: a Panel does not pass Foreground down, so the label asks for the themed colour.
            Foreground = HostDialog.Brush("TextForeground")
        });
        row.Children.Add(slider);
        row.Children.Add(box);
        return row;
    }

    private static string ByteText(double value) => ((int)Math.Round(Clamp01((float)value) * 255)).ToString();

    private static float Clamp01(float value) => Math.Clamp(value, 0, 1);

    private static Color ToColor(float r, float g, float b) =>
        Color.FromArgb(
            255,
            (byte)Math.Clamp(r * 255f, 0, 255),
            (byte)Math.Clamp(g * 255f, 0, 255),
            (byte)Math.Clamp(b * 255f, 0, 255));
}