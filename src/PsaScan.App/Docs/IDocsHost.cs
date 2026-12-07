namespace PsaScan.App.Docs;

/// <summary>
/// What the Docs bridge needs from the desktop: file dialogs and opening things outside PSA Scan.
/// Kept apart from <see cref="DocsBridge"/> and <see cref="DocsServer"/> so neither depends on a UI toolkit.
/// </summary>
public interface IDocsHost
{
    /// <summary>Asks where to save <paramref name="content"/> and writes it there.</summary>
    /// <param name="suggestedName">The file name to offer, e.g. "ServiceBook-backup.json".</param>
    /// <param name="filter">"Description|*.ext", e.g. "ServiceBook backup|*.json".</param>
    /// <returns>The saved file's path, or null if the user cancelled.</returns>
    Task<string?> SaveFileAsync(string suggestedName, string filter, byte[] content);

    /// <summary>Asks for a file to open and reads it.</summary>
    /// <param name="filter">"Description|*.ext", e.g. "ServiceBook backup|*.json".</param>
    /// <returns>The file's bytes, or null if the user cancelled.</returns>
    Task<byte[]?> OpenFileAsync(string filter);

    /// <summary>Opens a web page in the browser, or a folder (file: URL) in the file manager.</summary>
    void OpenExternal(Uri url);
}
