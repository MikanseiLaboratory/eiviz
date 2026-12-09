using Microsoft.UI.Xaml;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

internal enum HostMessageButtons
{
    Ok,
    OkCancel,
    YesNo,
    YesNoCancel
}

internal enum HostMessageIcon
{
    None,
    Warning,
    Error,
    Information,
    Question
}

internal enum HostMessageResult
{
    Ok,
    Cancel,
    Yes,
    No
}

/// <summary>
/// WinUI has no message box. Calling <c>MessageBoxW</c> keeps the exact dialog the operator
/// already sees — same button order, same icons, same modality over its owner — instead of
/// re-styling every confirmation as a ContentDialog.
/// </summary>
internal static class HostMessage
{
    public static HostMessageResult Show(string text) =>
        Show(null, text, string.Empty, HostMessageButtons.Ok, HostMessageIcon.None);

    public static HostMessageResult Show(string text, string caption) =>
        Show(null, text, caption, HostMessageButtons.Ok, HostMessageIcon.None);

    public static HostMessageResult Show(Window? owner, string text) =>
        Show(owner, text, string.Empty, HostMessageButtons.Ok, HostMessageIcon.None);

    public static HostMessageResult Show(Window? owner, string text, string caption) =>
        Show(owner, text, caption, HostMessageButtons.Ok, HostMessageIcon.None);

    public static HostMessageResult Show(
        string text,
        string caption,
        HostMessageButtons buttons,
        HostMessageIcon icon) =>
        Show(null, text, caption, buttons, icon);

    public static HostMessageResult Show(
        Window? owner,
        string text,
        string caption,
        HostMessageButtons buttons,
        HostMessageIcon icon)
    {
        var type = buttons switch
        {
            HostMessageButtons.OkCancel => NativeMethods.MbOkCancel,
            HostMessageButtons.YesNo => NativeMethods.MbYesNo,
            HostMessageButtons.YesNoCancel => NativeMethods.MbYesNoCancel,
            _ => NativeMethods.MbOk
        };
        type |= icon switch
        {
            HostMessageIcon.Warning => NativeMethods.MbIconWarning,
            HostMessageIcon.Error => NativeMethods.MbIconError,
            HostMessageIcon.Information => NativeMethods.MbIconInformation,
            HostMessageIcon.Question => NativeMethods.MbIconQuestion,
            _ => 0u
        };
        var ownerHandle = owner is null ? 0 : HostWindows.Handle(owner);
        var answer = NativeMethods.MessageBox(ownerHandle, text, caption, type);
        return answer switch
        {
            NativeMethods.IdYes => HostMessageResult.Yes,
            NativeMethods.IdNo => HostMessageResult.No,
            NativeMethods.IdCancel => HostMessageResult.Cancel,
            _ => HostMessageResult.Ok
        };
    }
}
