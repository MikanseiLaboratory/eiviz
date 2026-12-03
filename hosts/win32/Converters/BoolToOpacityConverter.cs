using Microsoft.UI.Xaml.Data;

namespace Eiviz.Host;

/// <summary>
/// Replaces the WPF <c>DataTrigger</c> that dimmed unavailable inputs in the list. WinUI
/// has no data triggers, so the opacity is bound through a converter instead.
/// </summary>
public sealed partial class BoolToOpacityConverter : IValueConverter
{
    public double WhenTrue { get; set; } = 0.45;
    public double WhenFalse { get; set; } = 1.0;

    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? WhenTrue : WhenFalse;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
