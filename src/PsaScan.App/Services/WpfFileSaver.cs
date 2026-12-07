using System.IO;
using System.Text;
using Microsoft.Win32;
using PsaScan.Presentation;

namespace PsaScan.App.Services;

/// <summary>Asks where to save with the standard Windows dialog and writes the text as UTF-8.</summary>
public sealed class WpfFileSaver : IFileSaver
{
    public async Task<bool> SaveTextAsync(string suggestedFileName, string content)
    {
        var extension = Path.GetExtension(suggestedFileName);
        var dialog = new SaveFileDialog
        {
            FileName = suggestedFileName,
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            Filter = extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                ? "JSON files (*.json)|*.json|All files (*.*)|*.*"
                : "Text files (*.txt)|*.txt|All files (*.*)|*.*",
        };

        if (dialog.ShowDialog() != true) return false;

        // Write errors propagate: the view-models catch them and show "Could not save …: reason".
        await File.WriteAllTextAsync(dialog.FileName, content, new UTF8Encoding(true));
        return true;
    }
}
