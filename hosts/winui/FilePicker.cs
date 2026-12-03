using Microsoft.UI.Xaml;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Eiviz.Host;

/// <summary>
/// The file choosers. WinUI 3 pickers are WinRT objects that need the owning window before
/// they will show for an unpackaged app, and their API is async; the WPF host's
/// <c>Microsoft.Win32</c> dialogs were synchronous, so call sites await these.
/// </summary>
internal static class FilePicker
{
    public static async Task<string?> PickOpenAsync(
        Window? owner,
        IReadOnlyList<string>? extensions = null,
        string? suggestedFileName = null,
        string? commitButtonText = null)
    {
        var picker = new FileOpenPicker();
        Initialize(picker, owner);
        picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        if (commitButtonText is not null)
            picker.CommitButtonText = commitButtonText;
        foreach (var extension in extensions ?? [])
            picker.FileTypeFilter.Add(extension);
        if (picker.FileTypeFilter.Count == 0)
            picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickSaveAsync(
        Window? owner,
        string suggestedFileName,
        IReadOnlyList<string> extensions,
        string? commitButtonText = null)
    {
        var picker = new FileSavePicker();
        Initialize(picker, owner);
        picker.SuggestedFileName = suggestedFileName;
        if (commitButtonText is not null)
            picker.CommitButtonText = commitButtonText;
        foreach (var extension in extensions)
            picker.FileTypeChoices.Add(extension.TrimStart('.').ToUpperInvariant(), [extension]);
        if (picker.FileTypeChoices.Count == 0)
            picker.FileTypeChoices.Add("All files", ["*"]);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickFolderAsync(Window? owner, string? commitButtonText = null)
    {
        var picker = new FolderPicker();
        Initialize(picker, owner);
        if (commitButtonText is not null)
            picker.CommitButtonText = commitButtonText;
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    private static void Initialize(object picker, Window? owner)
    {
        if (owner is null)
            return;
        var handle = HostWindows.Handle(owner);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
    }
}
