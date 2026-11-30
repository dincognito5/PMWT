using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace TickScope.Desktop;

/// <summary>File and folder choosers, and opening files and folders with the system's own programs.</summary>
public static class Pickers
{
    /// <summary>Asks where to save a file; the chosen path, or null if cancelled.</summary>
    public static async Task<string?> SaveFile(Window owner, string title, string suggestedName, string typeName, string extension,
        string? startFolder = null)
    {
        var sp = owner.StorageProvider;
        var options = new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = [$"*.{extension}"] }],
        };
        if (startFolder != null && Directory.Exists(startFolder)) options.SuggestedStartLocation = await sp.TryGetFolderFromPathAsync(startFolder);
        var file = await sp.SaveFilePickerAsync(options);
        return file?.TryGetLocalPath();
    }

    /// <summary>Asks for a file to open; the chosen path, or null if cancelled.</summary>
    public static async Task<string?> OpenFile(Window owner, string title, string typeName, string extension, string? startFolder = null)
    {
        var sp = owner.StorageProvider;
        var options = new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = [$"*.{extension}"] }, FilePickerFileTypes.All],
        };
        if (startFolder != null && Directory.Exists(startFolder)) options.SuggestedStartLocation = await sp.TryGetFolderFromPathAsync(startFolder);
        var files = await sp.OpenFilePickerAsync(options);
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    /// <summary>Asks for a folder; its path, or null if cancelled.</summary>
    public static async Task<string?> OpenFolder(Window owner, string title)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    /// <summary>Opens a file (e.g. a PDF report) in the program the system uses for it.</summary>
    public static Task<bool> Launch(Window owner, string path) => owner.Launcher.LaunchFileInfoAsync(new FileInfo(path));

    /// <summary>Shows a folder in the system's file manager.</summary>
    public static Task<bool> ShowFolder(Window owner, string folder) => owner.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
}
