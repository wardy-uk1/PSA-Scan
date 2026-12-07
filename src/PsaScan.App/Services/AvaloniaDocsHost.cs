using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PsaScan.App.Docs;

namespace PsaScan.App.Services;

/// <summary>The Docs bridge's desktop side on Avalonia: the system file dialogs and the system launcher.</summary>
public sealed class AvaloniaDocsHost : IDocsHost
{
    private readonly Func<TopLevel?> _owner;

    public AvaloniaDocsHost(Func<TopLevel?> owner) => _owner = owner;

    private TopLevel Owner => _owner() ?? throw new InvalidOperationException("The main window is not open.");

    public async Task<string?> SaveFileAsync(string suggestedName, string filter, byte[] content)
    {
        var type = ParseFilter(filter);
        var picked = await Owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(suggestedName).TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { type },
        });
        if (picked is null) return null;
        using var file = picked;
        await using (var stream = await file.OpenWriteAsync())
        {
            if (stream.CanSeek) stream.SetLength(0);
            await stream.WriteAsync(content);
        }
        return file.TryGetLocalPath() ?? file.Name;
    }

    public async Task<byte[]?> OpenFileAsync(string filter)
    {
        var picked = await Owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = new[] { ParseFilter(filter), new FilePickerFileType("All files") { Patterns = new[] { "*" } } },
        });
        if (picked.Count == 0) return null;
        using var file = picked[0];
        await using var stream = await file.OpenReadAsync();
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    public void OpenExternal(Uri url)
    {
        if (!MayOpen(url) || _owner() is not { } top) return;
        var launch = url.IsFile
            ? top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(url.LocalPath))
            : top.Launcher.LaunchUriAsync(url);
        // Nothing to tell the user if the browser or file manager doesn't open; just don't leave the fault unobserved.
        _ = launch.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>Web pages (https), this run's Docs server (http on 127.0.0.1) and folders (file:). Nothing else.</summary>
    public static bool MayOpen(Uri url) =>
        url.IsAbsoluteUri && (url.Scheme == Uri.UriSchemeHttps
                              || url.IsFile
                              || (url.Scheme == Uri.UriSchemeHttp && url.Host == "127.0.0.1"));

    /// <summary>"Description|*.ext;*.ext2" (or just "*.ext") as a file dialog filter.</summary>
    public static FilePickerFileType ParseFilter(string filter)
    {
        var bar = filter.IndexOf('|');
        var name = bar < 0 ? filter : filter[..bar];
        var patterns = (bar < 0 ? filter : filter[(bar + 1)..])
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new FilePickerFileType(name.Trim()) { Patterns = patterns };
    }
}
