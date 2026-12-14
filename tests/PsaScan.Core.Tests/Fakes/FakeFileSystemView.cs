using PsaScan.Core.Adapters.UsbSerial;

namespace PsaScan.Core.Tests.Fakes;

/// <summary>In-memory file tree: files with text, directories, devices we do or don't have read/write access to.</summary>
public sealed class FakeFileSystemView : IFileSystemView
{
    private readonly Dictionary<string, string> _files = new();
    private readonly HashSet<string> _dirs = new();
    private readonly HashSet<string> _accessible = new();
    private readonly List<string> _unreadable = new();

    public FakeFileSystemView File(string path, string text = "")
    {
        _files[path] = text;
        AddParents(path);
        return this;
    }

    public FakeFileSystemView Dir(string path)
    {
        _dirs.Add(path.TrimEnd('/'));
        AddParents(path.TrimEnd('/'));
        return this;
    }

    public FakeFileSystemView Accessible(string devicePath)
    {
        _accessible.Add(devicePath);
        return this;
    }

    /// <summary>Any access under this prefix throws UnauthorizedAccessException.</summary>
    public FakeFileSystemView Unreadable(string prefix)
    {
        _unreadable.Add(prefix);
        return this;
    }

    private void AddParents(string path)
    {
        var i = path.LastIndexOf('/');
        while (i > 0)
        {
            path = path[..i];
            _dirs.Add(path);
            i = path.LastIndexOf('/');
        }
    }

    private void Check(string p)
    {
        if (_unreadable.Any(u => p.StartsWith(u, StringComparison.Ordinal)))
            throw new UnauthorizedAccessException($"Access to the path '{p}' is denied.");
    }

    public bool FileExists(string p) { Check(p); return _files.ContainsKey(p); }
    public bool DirectoryExists(string p) { Check(p); return _dirs.Contains(p.TrimEnd('/')); }

    public IEnumerable<string> ListDirectory(string p)
    {
        Check(p);
        p = p.TrimEnd('/');
        if (!_dirs.Contains(p)) throw new DirectoryNotFoundException(p);
        return _files.Keys.Concat(_dirs)
            .Where(x => x.StartsWith(p + "/", StringComparison.Ordinal) && !x[(p.Length + 1)..].Contains('/'))
            .Distinct()
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
    }

    public string? ReadAllText(string p) { Check(p); return _files.TryGetValue(p, out var t) ? t : null; }
    public bool HasReadWriteAccess(string path) => _accessible.Contains(path);
}
