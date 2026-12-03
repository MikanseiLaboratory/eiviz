using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Eiviz.Host.I18n;
using Windows.System;

namespace Eiviz.Host;

internal sealed class RelinkMediaDialog : Window, IModalDialog
{
    public bool? Result { get; set; }
    public string Directory { get; private set; } = "";

    public RelinkMediaDialog(string? title = null, string? hint = null, Window? owner = null)
    {
        Title = title ?? Loc.T("input.relinkFolder");
        var box = new TextBox { Margin = new Thickness(12, 12, 12, 8) };
        var ok = new Button { Content = Loc.T("dialog.ok"), Width = 88, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Loc.T("dialog.cancel"), Width = 88 };
        // WINUI: WinUI has no IsDefault/IsCancel; the accelerators and the explicit result
        // keep the WPF keyboard behaviour.
        ok.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Enter });
        cancel.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Escape });
        ok.Click += (_, _) =>
        {
            Directory = box.Text.Trim();
            if (string.IsNullOrEmpty(Directory))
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
        var hintBlock = new TextBlock
        {
            Text = hint ?? Loc.T("input.relinkDir"),
            Margin = new Thickness(12, 0, 12, 0)
        };
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(hintBlock, Dock.Top);
        root.Children.Add(buttons);
        root.Children.Add(hintBlock);
        root.Children.Add(box);
        Content = root;
        HostWindows.Init(this);
        HostDialog.Apply(this);
        HostWindows.SetClientSize(this, 480, 160);
        HostWindows.SetResizeMode(this, false);
        HostWindows.CenterOnOwner(this, owner);
        // WINUI: Window has no Loaded, so the root element's Loaded is the same moment.
        root.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
    }
}
