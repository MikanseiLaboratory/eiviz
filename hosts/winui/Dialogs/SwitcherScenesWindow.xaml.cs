using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Eiviz.Host.I18n;

namespace Eiviz.Host.Dialogs;

public sealed partial class SwitcherScenesWindow : Window, IModalDialog
{
    private readonly MixingUnitEntry _unit;
    // The live document: App.ReplaceDocument swaps the Session object whenever the mixer reports a change, so a window that keeps the instance it was opened with writes its edits back into an outdated copy.
    private Session _session => ((App)Application.Current).Session;
    private bool _suppress;

    public SwitcherScenesWindow(Window? owner, MixingUnitEntry unit, Session session)
    {
        InitializeComponent();
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetClientSize(this, 360, 420);
        HostWindows.SetResizeMode(this, resizable: false, minimizable: false);
        HostWindows.CenterOnOwner(this, owner);
        _unit = unit;

        Title = Loc.T("switcher.manageScenes");
        AllBox.Content = Loc.T("switcher.allScenes");
        IncludeBox.Content = Loc.T("switcher.onlyThese");
        ExcludeBox.Content = Loc.T("switcher.hideThese");
        _suppress = true;
        AllBox.IsChecked = unit.SwitcherSceneFilter == SwitcherSceneFilter.All;
        IncludeBox.IsChecked = unit.SwitcherSceneFilter == SwitcherSceneFilter.Include;
        ExcludeBox.IsChecked = unit.SwitcherSceneFilter == SwitcherSceneFilter.Exclude;
        _suppress = false;
        FillList();
    }

    /// <summary>WPF's <c>DialogResult</c>; <see cref="ModalHost"/> reports it to the caller.</summary>
    public bool? Result { get; set; }

    private SwitcherSceneFilter SelectedFilter =>
        IncludeBox.IsChecked == true
            ? SwitcherSceneFilter.Include
            : ExcludeBox.IsChecked == true
                ? SwitcherSceneFilter.Exclude
                : SwitcherSceneFilter.All;

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppress)
            return;
        FillList();
    }

    private void FillList()
    {
        SceneList.Items.Clear();
        var filter = SelectedFilter;
        SceneList.IsHitTestVisible = filter != SwitcherSceneFilter.All;
        SceneList.Opacity = filter == SwitcherSceneFilter.All ? 0.65 : 1;
        foreach (var scene in _session.Scenes)
        {
            var selected = filter == SwitcherSceneFilter.All
                || _unit.SwitcherSceneIds.Contains(scene.Id);
            SceneList.Items.Add(new CheckBox
            {
                Content = scene.Name,
                Tag = scene.Id,
                IsChecked = selected,
                Foreground = new SolidColorBrush(Colors.WhiteSmoke),
                Margin = new Thickness(0, 2, 0, 2)
            });
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Accept();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Cancel();

    private void Accept()
    {
        _unit.SwitcherSceneFilter = SelectedFilter;
        _unit.SwitcherSceneIds.Clear();
        if (_unit.SwitcherSceneFilter != SwitcherSceneFilter.All)
        {
            foreach (CheckBox box in SceneList.Items)
            {
                if (box.IsChecked == true && box.Tag is ulong id)
                    _unit.SwitcherSceneIds.Add(id);
            }
        }
        Result = true;
        Close();
    }

    private void Cancel()
    {
        Result = false;
        Close();
    }
}
