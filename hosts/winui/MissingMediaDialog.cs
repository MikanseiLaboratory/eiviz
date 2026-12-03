using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Eiviz.Host.I18n;
using Windows.System;

namespace Eiviz.Host;

internal sealed class MissingMediaDialog : Window, IModalDialog
{
    // Read the live document: App.ReplaceDocument swaps the object when the mixer reports a change.
    private Session _session => ((App)Application.Current).Session;
    private readonly Window? _owner;
    private readonly ListBox _list = new() { Height = 180, Margin = new Thickness(12, 8, 12, 8) };

    public bool? Result { get; set; }

    public MissingMediaDialog(Session session, Window? owner = null)
    {
        _owner = owner;
        Title = Loc.T("input.missingTitle");
        var folder = new Button
        {
            Content = Loc.T("input.relinkFolder"),
            MinWidth = 160,
            Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(0, 0, 8, 0)
        };
        folder.Click += async (_, _) => await RelinkFolderAsync();
        var file = new Button
        {
            Content = Loc.T("input.relinkFile"),
            MinWidth = 140,
            Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(0, 0, 8, 0)
        };
        file.Click += async (_, _) => await RelinkSelectedFileAsync();
        var close = new Button { Content = Loc.T("dialog.ok"), Width = 88 };
        // WINUI: WinUI has no IsDefault; an Enter accelerator keeps the WPF behaviour.
        close.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Enter });
        close.Click += (_, _) =>
        {
            Result = true;
            Close();
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 0, 12, 12)
        };
        buttons.Children.Add(folder);
        buttons.Children.Add(file);
        buttons.Children.Add(close);
        var hint = new TextBlock
        {
            Text = Loc.T("input.missingHint"),
            Margin = new Thickness(12, 12, 12, 0),
            TextWrapping = TextWrapping.Wrap
        };
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(hint);
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(_list);
        Content = root;
        HostWindows.Init(this);
        HostDialog.Apply(this);
        HostWindows.SetClientSize(this, 620, 380);
        HostWindows.SetResizeMode(this, false);
        HostWindows.CenterOnOwner(this, owner);
        // WINUI: Tapped events are raised for the primary pointer only, so the WPF
        // left-button check is inherent to the event.
        _list.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler(OnRowDoubleTapped), true);
        Refresh();
    }

    private void OnRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        _ = RelinkSelectedFileAsync();

    private void Refresh()
    {
        var selected = SelectedInput()?.Id;
        _list.Items.Clear();
        foreach (var input in SessionStore.MissingMedia(_session))
        {
            var row = new Row(input);
            _list.Items.Add(row);
            if (selected is ulong id && input.Id == id)
                _list.SelectedItem = row;
        }
        if (_list.SelectedItem is null && _list.Items.Count > 0)
            _list.SelectedIndex = 0;
    }

    private InputEntry? SelectedInput() => _list.SelectedItem is Row row ? row.Input : null;

    private async Task RelinkFolderAsync()
    {
        // WINUI: the folder picker has no Title, so the same label becomes the commit text.
        var folder = await FilePicker.PickFolderAsync(this, Loc.T("input.relinkFolder"));
        if (folder is null)
            return;
        SessionStore.RelinkMissingMedia(_session, [folder]);
        SessionStore.Publish(_session);
        Refresh();
    }

    private async Task RelinkSelectedFileAsync()
    {
        if (SelectedInput() is not InputEntry input || HostWindow() is not { } owner)
            return;
        // WINUI: PickRelinkFile is awaited because the WinUI pickers are async.
        var path = await owner.PickRelinkFile(input, this);
        if (string.IsNullOrEmpty(path))
            return;
        if (!SessionStore.RelinkInput(input, path))
            return;
        SessionStore.Publish(_session);
        Refresh();
    }

    private MainWindow? HostWindow() =>
        _owner as MainWindow ?? ((Application.Current as App)?.MainWindow as MainWindow);

    private sealed class Row(InputEntry input)
    {
        public InputEntry Input { get; } = input;
        public override string ToString() => $"{Input.ListLabel} — {Input.PathOrAddress}";
    }
}
