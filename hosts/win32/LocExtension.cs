using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Eiviz.Host.I18n;

namespace Eiviz.Host;

/// <summary>
/// <c>{host:Loc Key=chrome.new}</c> — the WinUI replacement for
/// <c>{Binding [key], Source={x:Static i18n:Loc.Source}}</c>. WinUI 3 has no
/// <c>x:Static</c>, but a markup extension can hand XAML the same one-way binding to
/// <see cref="Loc.Source"/>, so a language switch still updates every label at once.
/// </summary>
[MarkupExtensionReturnType(ReturnType = typeof(Binding))]
public sealed class LocExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    protected override object ProvideValue() => new Binding
    {
        Path = new PropertyPath($"[{Key}]"),
        Source = Loc.Source,
        Mode = BindingMode.OneWay
    };
}
