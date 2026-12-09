using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Windows.ApplicationModel.DataTransfer;
using Eiviz.Host.I18n;

namespace Eiviz.Host.Controls;

public sealed partial class TokenSecretField : UserControl
{
    private readonly DispatcherQueueTimer _copiedTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private long _pressedToken;
    private bool _revealing;

    public TokenSecretField()
    {
        InitializeComponent();
        _copiedTimer.Interval = TimeSpan.FromSeconds(1.5);
        _copiedTimer.IsRepeating = true;
        _copiedTimer.Tick += CopiedTimer_Tick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public string Password
    {
        get => _revealing ? PlainBox.Text ?? "" : SecretBox.Password ?? "";
        set
        {
            var text = value ?? "";
            SecretBox.Password = text;
            PlainBox.Text = text;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // WINUI: DependencyPropertyDescriptor does not exist; watch ButtonBase.IsPressed
        // through the property-changed callback instead.
        if (_pressedToken != 0)
            RevealButton.UnregisterPropertyChangedCallback(ButtonBase.IsPressedProperty, _pressedToken);
        _pressedToken = RevealButton.RegisterPropertyChangedCallback(
            ButtonBase.IsPressedProperty,
            OnRevealPressedChanged);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        RevealButton.UnregisterPropertyChangedCallback(ButtonBase.IsPressedProperty, _pressedToken);
        _pressedToken = 0;
        _copiedTimer.Stop();
        SetRevealed(false);
    }

    private void OnRevealPressedChanged(DependencyObject sender, DependencyProperty dp) =>
        SetRevealed(RevealButton.IsPressed);

    private void SetRevealed(bool reveal)
    {
        if (_revealing == reveal)
            return;
        if (reveal)
        {
            PlainBox.Text = SecretBox.Password;
            PlainBox.Visibility = Visibility.Visible;
            SecretBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            SecretBox.Password = PlainBox.Text ?? "";
            PlainBox.Visibility = Visibility.Collapsed;
            SecretBox.Visibility = Visibility.Visible;
        }
        _revealing = reveal;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var value = Password;
        try
        {
            if (value.Length == 0)
            {
                Clipboard.Clear();
            }
            else
            {
                var package = new DataPackage();
                package.SetText(value);
                Clipboard.SetContent(package);
            }
        }
        catch (ExternalException)
        {
            return;
        }
        CopyButton.Content = Loc.T("token.copied");
        _copiedTimer.Stop();
        _copiedTimer.Start();
    }

    private void CopiedTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        _copiedTimer.Stop();
        // WINUI: no SetResourceReference; rebuild the Loc binding the way the XAML extension does.
        CopyButton.SetBinding(Button.ContentProperty, new Binding
        {
            Path = new PropertyPath("[token.copy]"),
            Source = Loc.Source,
            Mode = BindingMode.OneWay
        });
    }
}
