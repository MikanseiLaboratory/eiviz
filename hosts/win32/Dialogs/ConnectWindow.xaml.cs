using Microsoft.UI.Xaml;
using Eiviz.Host.I18n;

namespace Eiviz.Host.Dialogs;

public sealed partial class ConnectWindow : Window, IModalDialog
{
    public ConnectWindow(Window? owner, string url, string token)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 560, 280);
        HostWindows.SetResizeMode(this, resizable: false);
        HostWindows.CenterOnOwner(this, owner);
        // WINUI: Window.Title is not a bindable XAML target, so the localized title is set once.
        Title = Loc.T("connect.title");
        var (host, port) = RemoteEndpoint.Split(url);
        HostBox.Text = host;
        PortBox.Text = port.ToString();
        TokenBox.Password = token ?? "";
        // WINUI: Window has no Loaded event; the field's own Loaded is the first point to focus it.
        HostBox.Loaded += (_, _) =>
        {
            HostBox.Focus(FocusState.Programmatic);
            HostBox.SelectAll();
        };
    }

    public string Url { get; private set; } = "";
    public string Token => TokenBox.Password;
    public bool? Result { get; set; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!RemoteEndpoint.TryCompose(HostBox.Text, PortBox.Text, out var url))
            return;
        Url = url;
        Result = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// WPF returned through <c>out</c> parameters on a blocking <c>ShowDialog</c>; the WinUI
    /// dialog is awaited, so the same three values come back as a tuple.
    /// </summary>
    public static async Task<(bool Ok, string Url, string Token)> TryPromptAsync(
        Window? owner,
        string url,
        string token)
    {
        var dialog = new ConnectWindow(owner, url, token);
        if (await ModalHost.ShowAsync(owner, dialog) != true)
            return (false, "", "");
        return (!string.IsNullOrWhiteSpace(dialog.Url), dialog.Url, dialog.Token);
    }
}
