using Microsoft.UI.Xaml;
using Eiviz.Host.Interop;

namespace Eiviz.Host;

/// <summary>A window that can be shown modally and report what the operator picked.</summary>
internal interface IModalDialog
{
    bool? Result { get; set; }
}

/// <summary>
/// WPF's blocking <c>ShowDialog</c> has no WinUI equivalent: modality is enforced by
/// disabling the owner and waiting for the dialog to close. Call sites await this instead
/// of blocking the UI thread, which is also why the owner stays responsive while the
/// dialog is up.
/// </summary>
internal static class ModalHost
{
    public static async Task<bool?> ShowAsync(Window? owner, Window dialog)
    {
        nint ownerHandle = 0;
        if (owner is not null)
        {
            ownerHandle = HostWindows.Handle(owner);
            NativeMethods.SetWindowLongPtr(HostWindows.Handle(dialog), NativeMethods.GwlpHwndParent, ownerHandle);
            NativeMethods.EnableWindow(ownerHandle, false);
        }

        var closed = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnClosed(object sender, WindowEventArgs args) =>
            closed.TrySetResult(dialog is IModalDialog modal ? modal.Result : null);
        dialog.Closed += OnClosed;
        try
        {
            dialog.Activate();
            // An always-on-top owner would otherwise cover its own dialog: the owner is
            // disabled while the dialog is up, so the dialog has to follow it into topmost.
            if (owner?.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { IsAlwaysOnTop: true }
                && dialog.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter dialogPresenter)
            {
                dialogPresenter.IsAlwaysOnTop = true;
            }
            return await closed.Task;
        }
        finally
        {
            dialog.Closed -= OnClosed;
            if (ownerHandle != 0)
            {
                NativeMethods.EnableWindow(ownerHandle, true);
                owner?.Activate();
            }
        }
    }
}