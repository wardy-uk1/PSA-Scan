using System.Runtime.InteropServices;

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

    /// <summary>
    /// False only when the OS says we lack read/write permission on <paramref name="path"/>. Never opens it
    /// (opening a tty can block on carrier detect and toggles DTR/RTS, which can reset an adapter).
    /// </summary>
    bool HasReadWriteAccess(string path);
}

public sealed class RealFileSystemView : IFileSystemView
{
    public bool FileExists(string p) => File.Exists(p);
    public bool DirectoryExists(string p) => Directory.Exists(p);
    public IEnumerable<string> ListDirectory(string p) => Directory.EnumerateFileSystemEntries(p).ToList();
    public string? ReadAllText(string p) => File.Exists(p) ? File.ReadAllText(p) : null;

    private const int R_OK = 4, W_OK = 2;   // same values on Linux and macOS
    private const int EPERM = 1, EACCES = 13; // same values on Linux and macOS

    [DllImport("libc", EntryPoint = "access", SetLastError = true)]
    private static extern int Access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);

    /// <summary>
    /// Uses libc <c>access(path, R_OK|W_OK)</c>. Only EACCES/EPERM count as "no access"; any other error
    /// (or Windows, where this isn't used) returns true so we never claim a permission problem we can't prove.
    /// </summary>
    public bool HasReadWriteAccess(string path)
    {
        if (OperatingSystem.IsWindows()) return true;
        try
        {
            if (Access(path, R_OK | W_OK) == 0) return true;
            var errno = Marshal.GetLastPInvokeError();
            return errno is not (EACCES or EPERM);
        }
        catch
        {
            return true;
        }
    }
}
