using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PsaScan.App.Docs;

/// <summary>
/// Where ServiceBook's things live. PSA Scan shares ServiceBook's own user folder, so My garage,
/// bookmarks, service history and offline model downloads are the same in both programs:
/// <c>%APPDATA%\ServiceBook</c> on Windows, <c>~/.config/ServiceBook</c> on Linux and
/// <c>~/Library/Application Support/ServiceBook</c> on macOS (Electron's userData folders).
/// </summary>
public sealed class ServiceBookFiles
{
    /// <param name="userDir">ServiceBook's user folder (see <see cref="UserDirFor"/>).</param>
    /// <param name="appDir">ServiceBook's screens; defaults to the servicebook folder next to PSA Scan.</param>
    public ServiceBookFiles(string userDir, string? appDir = null)
    {
        UserDir = userDir;
        AppDir = appDir ?? DefaultAppDir;
    }

    /// <summary>ServiceBook's screens, copied next to the PSA Scan executable.</summary>
    public static string DefaultAppDir { get; } = Path.Combine(AppContext.BaseDirectory, "servicebook");

    /// <summary>ServiceBook's own user folder for this user on this computer.</summary>
    public static ServiceBookFiles ForCurrentUser() => new(UserDirFor(
        CurrentOs(),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));

    /// <summary>ServiceBook's user folder on the given system.</summary>
    /// <param name="os">The operating system.</param>
    /// <param name="home">The user's home folder (used on macOS).</param>
    /// <param name="appData">.NET's ApplicationData folder: %APPDATA% on Windows; on Linux $XDG_CONFIG_HOME,
    /// or ~/.config without it (the same folder Electron gives ServiceBook).</param>
    public static string UserDirFor(OSPlatform os, string home, string appData)
    {
        if (os == OSPlatform.OSX) return Path.Combine(home, "Library", "Application Support", "ServiceBook");
        return Path.Combine(appData, "ServiceBook"); // Windows, Linux and other Unix systems
    }

    private static OSPlatform CurrentOs() =>
        OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsMacOS() ? OSPlatform.OSX : OSPlatform.Linux;

    public string AppDir { get; }

    public string UserDir { get; }

    public string PacksDir => Path.Combine(UserDir, "packs");

    /// <summary>The version of ServiceBook's screens, from their VERSION file.</summary>
    public string Version
    {
        get
        {
            try { return File.ReadAllText(Path.Combine(AppDir, "VERSION")).Trim(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "unknown"; }
        }
    }

    /// <summary>File names compare without case on Windows and macOS, with case elsewhere.</summary>
    internal static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>The full path of <paramref name="relative"/> inside <paramref name="root"/>, or null if it would land outside it.</summary>
    internal static string? Inside(string root, string relative)
    {
        if (relative.Contains('\0')) return null;
        var full = Path.GetFullPath(root);
        var file = Path.GetFullPath(Path.Combine(full, relative.Replace('/', Path.DirectorySeparatorChar)));
        return file.StartsWith(full + Path.DirectorySeparatorChar, PathComparison) ? file : null;
    }

    private string StoreFile(string name) =>
        Path.Combine(UserDir, Regex.Replace(name, "[^a-zA-Z0-9-]", "") + ".json");

    /// <summary>Same as ServiceBook's store:get: the saved JSON, or null.</summary>
    public JsonNode? StoreGet(string name)
    {
        try { return JsonNode.Parse(File.ReadAllText(StoreFile(name))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Same as ServiceBook's store:set: written to a temporary file, then swapped in.
    /// Plain UTF-8 (no BOM), as ServiceBook writes it, so both programs can read it.</summary>
    public void StoreSet(string name, JsonNode? value)
    {
        var file = StoreFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, value?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "null");
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>A file from an offline model download, if that model has been downloaded.</summary>
    public string? PackFile(string repo, string relative)
    {
        var root = Path.GetFullPath(Path.Combine(PacksDir, repo));
        if (!File.Exists(Path.Combine(root, ".complete"))) return null;
        var file = Inside(root, relative);
        return file is not null && File.Exists(file) ? file : null;
    }
}
