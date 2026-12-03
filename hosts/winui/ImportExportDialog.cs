using System.IO;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Eiviz.Host.I18n;
using Windows.System;

namespace Eiviz.Host;

internal sealed class ImportExportDialog : Window, IModalDialog
{
    public bool? Result { get; set; }
    public string SessionPath { get; private set; } = "";
    public string MediaDirectory { get; private set; } = "";

    public ImportExportDialog(string exportPath, Window? owner = null)
    {
        Title = Loc.T("chrome.importExport");
        var stem = Path.GetFileNameWithoutExtension(exportPath);
        var parent = Path.GetDirectoryName(exportPath) ?? "";
        var sessionBox = new TextBox
        {
            Text = Path.Combine(parent, stem + ".eivz"),
            Margin = new Thickness(12, 4, 12, 8)
        };
        var mediaBox = new TextBox
        {
            Text = Path.Combine(parent, stem + ".media"),
            Margin = new Thickness(12, 4, 12, 8)
        };
        var sessionBrowse = new Button { Content = Loc.T("dialog.browse"), Width = 88, Margin = new Thickness(0, 0, 12, 8) };
        sessionBrowse.Click += async (_, _) =>
        {
            // WINUI: the WPF filter string maps to the extension list the save picker takes.
            var path = await FilePicker.PickSaveAsync(this, Path.GetFileName(sessionBox.Text), [".eivz"]);
            if (path is not null)
                sessionBox.Text = path;
        };
        var mediaBrowse = new Button { Content = Loc.T("dialog.browse"), Width = 88, Margin = new Thickness(0, 0, 12, 8) };
        mediaBrowse.Click += async (_, _) =>
        {
            // WINUI: the folder picker has no Title, so the same label becomes the commit text.
            var folder = await FilePicker.PickFolderAsync(this, Loc.T("chrome.importMedia"));
            if (folder is not null)
                mediaBox.Text = folder;
        };
        var ok = new Button { Content = Loc.T("dialog.ok"), Width = 88, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Loc.T("dialog.cancel"), Width = 88 };
        // WINUI: WinUI has no IsDefault/IsCancel; the accelerators and the explicit result
        // keep the WPF keyboard behaviour.
        ok.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Enter });
        cancel.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Escape });
        ok.Click += (_, _) =>
        {
            SessionPath = sessionBox.Text.Trim();
            MediaDirectory = mediaBox.Text.Trim();
            if (string.IsNullOrEmpty(SessionPath) || string.IsNullOrEmpty(MediaDirectory))
                return;
            Result = true;
            Close();
        };
        cancel.Click += (_, _) =>
        {
            Result = false;
            Close();
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 0, 12, 12)
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var sessionRow = new DockPanel();
        DockPanel.SetDock(sessionBrowse, Dock.Right);
        sessionRow.Children.Add(sessionBrowse);
        sessionRow.Children.Add(sessionBox);
        var mediaRow = new DockPanel();
        DockPanel.SetDock(mediaBrowse, Dock.Right);
        mediaRow.Children.Add(mediaBrowse);
        mediaRow.Children.Add(mediaBox);
        var root = new StackPanel();
        root.Children.Add(new TextBlock
        {
            Text = Loc.T("chrome.importExportHint"),
            Margin = new Thickness(12, 12, 12, 8),
            TextWrapping = TextWrapping.Wrap
        });
        root.Children.Add(new TextBlock { Text = Loc.T("chrome.importSession"), Margin = new Thickness(12, 0, 12, 0) });
        root.Children.Add(sessionRow);
        root.Children.Add(new TextBlock { Text = Loc.T("chrome.importMedia"), Margin = new Thickness(12, 0, 12, 0) });
        root.Children.Add(mediaRow);
        root.Children.Add(buttons);
        Content = root;
        HostWindows.Init(this);
        HostDialog.Apply(this);
        HostWindows.SetClientSize(this, 560, 240);
        HostWindows.SetResizeMode(this, false);
        HostWindows.CenterOnOwner(this, owner);
    }
}
