using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Eiviz.Host.I18n;
using Eiviz.Host.Preview;

namespace Eiviz.Host.Dialogs;

internal sealed class AudioInputWindow : Window
{
    private readonly InputEntry _input;
    private readonly IReadOnlyList<MixingUnitEntry> _units;
    private readonly MeterStrip _pre;
    private readonly MeterStrip _post;

    public ulong InputId => _input.Id;
    public event Action<InputEntry, IReadOnlyList<ulong>, float, bool>? Changed;
    public event Action<MeterStrip>? ListenRequested;
    public event Action<ulong, ulong>? FollowCleared;

    public AudioInputWindow(InputEntry input, IReadOnlyList<MixingUnitEntry> units, Window? owner = null)
    {
        _input = input;
        _units = units;
        Title = Loc.Format("audio.inputTitle", input.ListLabel);

        _pre = new MeterStrip(
            MeterKind.Input, input.Id, Loc.T("audio.pre"), input.Gain, input.Mute,
            showFader: false, showOpen: false, showRoutes: false, showListen: false);
        _post = new MeterStrip(
            MeterKind.Input, input.Id, Loc.T("audio.post"), input.Gain, input.Mute,
            showFader: true, showOpen: false, showRoutes: input.Kind != InputKind.Mix);
        if (input.Kind != InputKind.Mix)
            _post.SetRoutes(units, input.AudioUnits);
        _post.FaderChanged += (_, gain, mute) =>
            Changed?.Invoke(_input, _post.Routes, gain, mute);
        _post.RoutesChanged += (_, routes) =>
            Changed?.Invoke(_input, routes, _post.Gain, _post.Mute);
        _post.FollowCleared += (inputId, unitId) => FollowCleared?.Invoke(inputId, unitId);
        _post.ListenRequested += strip => ListenRequested?.Invoke(strip);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        row.Children.Add(_pre);
        row.Children.Add(_post);
        // WINUI: the WPF window carried Background/Foreground itself; a WinUI Window has
        // neither, so the dialog colour moves to the content root.
        Content = new Border
        {
            Background = ThemeLookup.Brush("WindowBackground") ?? new SolidColorBrush(Color.FromArgb(255, 0x11, 0x11, 0x11)),
            Padding = new Thickness(12, 10, 2, 10),
            Child = row
        };
        // WINUI: WPF had Width = 420 with SizeToContent = Height. Both strips have a fixed
        // height, so the client size is pinned instead of measured before their templates
        // have been applied. Init runs after Content so the theme reaches the root element.
        HostWindows.Init(this);
        HostWindows.SetOwner(this, owner);
        HostWindows.SetResizeMode(this, false);
        HostWindows.SetShowInTaskbar(this, false);
        HostWindows.SetClientSize(this, 420, 240);
        HostWindows.CenterOnOwner(this, owner);
    }

    public void SetPeaks(float left, float right)
    {
        _pre.SetLevels(left, right);
        var post = MeterStrip.PostPeak(left, right, _post.Gain, _post.Mute);
        _post.SetLevels(post.L, post.R);
    }

    public void Sync(float gain, bool mute, IReadOnlyList<ulong> routes, IReadOnlyList<ulong>? followed = null)
    {
        _pre.SyncFrom(gain, mute);
        _post.SyncFrom(gain, mute);
        if (!SameRoutes(_post.Routes, routes) || followed is not null)
            _post.SetRoutes(_units, routes, followed);
    }

    public void SetRoutes(IReadOnlyList<ulong> routes, IReadOnlyList<ulong>? followed = null) =>
        _post.SetRoutes(_units, routes, followed);

    public void SetListening(bool on) => _post.SetListening(on);

    private static bool SameRoutes(IReadOnlyList<ulong> left, IReadOnlyList<ulong> right) =>
        left.Count == right.Count && left.Order().SequenceEqual(right.Order());
}
