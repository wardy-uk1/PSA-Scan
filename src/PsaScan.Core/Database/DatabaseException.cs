namespace PsaScan.Core.Database;

/// <summary>A data file could not be loaded; says which file and why.</summary>
public class DatabaseException : Exception
{
    public string File { get; }
    public string Reason { get; }

    public DatabaseException(string file, string reason, Exception? inner = null)
        : base($"{file}: {reason}", inner)
    {
        File = file;
        Reason = reason;
    }
}
