namespace PsaScan.Presentation;

/// <summary>Lets a view-model ask the shell to save a text file, without knowing about dialogs.</summary>
public interface IFileSaver
{
    /// <summary>
    /// Asks where to save (the shell may show a dialog) and writes <paramref name="content"/>.
    /// Implementations must write UTF-8 (the reports contain characters such as "—" and "…").
    /// Returns false if the user cancels; throws if the file cannot be written.
    /// </summary>
    Task<bool> SaveTextAsync(string suggestedFileName, string content);
}
