using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace DiffBeacon.App;

internal static class ArchiveWritePicker
{
    internal static async Task<string?> SaveAsync(TopLevel owner, FilePickerSaveOptions options)
        => (await owner.StorageProvider.SaveFilePickerAsync(options))?.TryGetLocalPath();

    internal static async Task<string?> FileAsync(TopLevel owner, FilePickerOpenOptions options)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(options);
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    internal static async Task<string?> FolderAsync(TopLevel owner, FolderPickerOpenOptions options)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(options);
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }
}
