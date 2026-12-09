using System.Globalization;
using System.Text.Json;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Eiviz.Host.I18n;
using Windows.System;

namespace Eiviz.Host;

internal sealed class SessionHistoryDialog : Window, IModalDialog
{
    public bool? Result { get; set; }
    public uint? HistoryIndex { get; private set; }

    public SessionHistoryDialog(IReadOnlyList<SessionHistoryEntry> entries, Window? owner = null)
    {
        Title = Loc.T("history.title");
        var list = new ListBox { Margin = new Thickness(12) };
        list.Items.Add(new ListBoxItem { Content = Loc.T("history.latest"), Tag = null });
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var when = DateTimeOffset.FromUnixTimeMilliseconds((long)entry.UnixMs)
                .ToLocalTime()
                .ToString("g", CultureInfo.CurrentCulture);
            list.Items.Add(new ListBoxItem
            {
                Content = Loc.Format("history.entry", i + 1, when),
                Tag = entry.Index
            });
        }
        list.SelectedIndex = 0;
        var ok = new Button { Content = Loc.T("history.open"), Width = 88, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Loc.T("history.cancel"), Width = 88 };
        // WINUI: WinUI has no IsDefault/IsCancel; the accelerators and the explicit result
        // keep the WPF keyboard behaviour.
        ok.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Enter });
        cancel.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Escape });
        ok.Click += (_, _) =>
        {
            HistoryIndex = (list.SelectedItem as ListBoxItem)?.Tag is uint index ? index : null;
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
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(list);
        Content = root;
        HostWindows.Init(this);
        HostDialog.Apply(this);
        HostWindows.SetClientSize(this, 420, 320);
        HostWindows.SetResizeMode(this, false);
        HostWindows.CenterOnOwner(this, owner);
    }

    public static IReadOnlyList<SessionHistoryEntry> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "[]")
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<SessionHistoryEntry>>(json, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            }) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

internal sealed class SessionHistoryEntry
{
    public uint Index { get; set; }
    public ulong UnixMs { get; set; }
    public ulong Revision { get; set; }
}
