using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using App.Localization;

namespace App.Services;

/// <summary>
/// Wraps Avalonia's native folder picker. Pulled out of MainWindow's code-behind so it can be
/// exercised directly (e.g. from HeadlessPreview) — this project's headless Avalonia platform has
/// no real file-dialog backend, so calling this in that environment is expected to return null
/// quickly rather than open anything; it exists mainly so that expectation is checked instead of
/// assumed (a previous assumption like that, about LibVLCSharp, turned out to hang instead).
/// </summary>
public static class LibraryFolderPicker
{
    public static async Task<string?> PickAsync(TopLevel? topLevel)
    {
        var storageProvider = topLevel?.StorageProvider;
        if (storageProvider is null)
        {
            return null;
        }

        System.Collections.Generic.IReadOnlyList<IStorageFolder> folders;
        try
        {
            folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = Strings.ChooseLibraryDialogTitle,
                AllowMultiple = false,
            });
        }
        catch
        {
            return null;
        }

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
