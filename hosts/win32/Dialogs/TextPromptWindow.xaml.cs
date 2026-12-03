using Microsoft.UI.Xaml;

namespace Eiviz.Host.Dialogs;

public sealed partial class TextPromptWindow : Window, IModalDialog
{
    private bool? _accepted;

    public TextPromptWindow(Window? owner, string title, string prompt, string initial)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 360, 168);
        HostWindows.SetResizeMode(this, resizable: false);
        HostWindows.CenterOnOwner(this, owner);
        Title = title;
        PromptText.Text = prompt;
        ValueBox.Text = initial;
        // WINUI: Window has no Loaded event; the field's own Loaded is the first point to focus it.
        ValueBox.Loaded += (_, _) =>
        {
            ValueBox.Focus(FocusState.Programmatic);
            ValueBox.SelectAll();
        };
    }

    public string Result => ValueBox.Text;

    // WINUI: WPF's DialogResult is IModalDialog.Result; this window's own Result is the
    // entered name, so the interface member is implemented explicitly to keep that name.
    bool? IModalDialog.Result
    {
        get => _accepted;
        set => _accepted = value;
    }

    /// <summary>
    /// WPF returned through an <c>out</c> parameter on a blocking <c>ShowDialog</c>; the
    /// WinUI dialog is awaited, so the normalized name (or null) is the result.
    /// </summary>
    public static async Task<string?> TryPromptAsync(
        Window? owner,
        string title,
        string prompt,
        string initial)
    {
        var dialog = new TextPromptWindow(owner, title, prompt, initial);
        if (await ModalHost.ShowAsync(owner, dialog) != true)
            return null;
        return TagCatalog.Normalize(dialog.Result);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (TagCatalog.Normalize(ValueBox.Text) is null)
            return;
        _accepted = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
