using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PsaScan.Presentation;

namespace PsaScan.App.Services;

/// <summary>Asks where to save with the system save dialog and writes the text as UTF-8 with a BOM.</summary>
public sealed class AvaloniaFileSaver : IFileSaver
{
    private readonly Func<TopLevel?> _owner;

    public AvaloniaFileSaver(Func<TopLevel?> owner) => _owner = owner;

    public async Task<bool> SaveTextAsync(string suggestedFileName, string content)
    {
        var top = _owner() ?? throw new InvalidOperationException("The main window is not open.");
        var extension = Path.GetExtension(suggestedFileName);
        var isJson = extension.Equals(".json", StringComparison.OrdinalIgnoreCase);
        var picked = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedFileName,
            DefaultExtension = extension.TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = new[]
            {
                isJson
                    ? new FilePickerFileType("JSON files") { Patterns = new[] { "*.json" } }
                    : new FilePickerFileType("Text files") { Patterns = new[] { "*.txt" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });
        if (picked is null) return false;
        using var file = picked;

        // Write errors propagate: the view-models catch them and show "Could not save …: reason".
        await using var stream = await file.OpenWriteAsync();
        await WriteTextAsync(stream, content);
        return true;
    }

    /// <summary>Replaces the stream's contents with the text as UTF-8 with a BOM.</summary>
    public static async Task WriteTextAsync(Stream stream, string content)
    {
        if (stream.CanSeek) stream.SetLength(0);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(true), leaveOpen: true);
        await writer.WriteAsync(content);
    }
}
