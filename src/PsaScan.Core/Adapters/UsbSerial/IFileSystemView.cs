namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>Read-only view of the file system, so probes can be tested with a fake tree.</summary>
public interface IFileSystemView
{
    bool FileExists(string p);
    bool DirectoryExists(string p);

    /// <summary>Full paths of the entries (files and folders) directly inside <paramref name="p"/>.</summary>
    IEnumerable<string> ListDirectory(string p);

    /// <summary>File text, or null when the file doesn't exist.</summary>
    string? ReadAllText(string p);

    /// <summary>True when the device can be opened for reading and writing (i.e. we have permission).</summary>
    bool CanOpenReadWrite(string devicePath);
}

public sealed class RealFileSystemView : IFileSystemView
{
    public bool FileExists(string p) => File.Exists(p);
    public bool DirectoryExists(string p) => Directory.Exists(p);
    public IEnumerable<string> ListDirectory(string p) => Directory.EnumerateFileSystemEntries(p).ToList();
    public string? ReadAllText(string p) => File.Exists(p) ? File.ReadAllText(p) : null;

    public bool CanOpenReadWrite(string devicePath)
    {
        try
        {
            using var _ = File.Open(devicePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
