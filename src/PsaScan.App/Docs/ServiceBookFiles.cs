using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PsaScan.App.Docs;

/// <summary>
/// Where ServiceBook's things live. PSA Scan shares ServiceBook for Windows' own folder
/// (%APPDATA%\ServiceBook), so My garage, bookmarks, service history and offline model
/// downloads are the same in both programs.
/// </summary>
public static class ServiceBookFiles
{
    /// <summary>ServiceBook's screens, copied next to PsaScan.exe.</summary>
    public static string AppDir { get; } = Path.Combine(AppContext.BaseDirectory, "servicebook");

    /// <summary>ServiceBook for Windows' app-data folder (Electron's userData for "ServiceBook").</summary>
    public static string UserDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ServiceBook");

    public static string PacksDir { get; } = Path.Combine(UserDir, "packs");

    /// <summary>WebView2's own cache: PSA Scan's, so it never clashes with ServiceBook's.</summary>
    public static string WebViewDataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSA Scan", "WebView2");

    public static string Version
    {
        get
        {
            try { return File.ReadAllText(Path.Combine(AppDir, "VERSION")).Trim(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "unknown"; }
        }
    }

    private static string StoreFile(string name) =>
        Path.Combine(UserDir, Regex.Replace(name, "[^a-zA-Z0-9-]", "") + ".json");

    /// <summary>Same as ServiceBook's store:get: the saved JSON, or null.</summary>
    public static JsonNode? StoreGet(string name)
    {
        try { return JsonNode.Parse(File.ReadAllText(StoreFile(name))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Same as ServiceBook's store:set: written to a temporary file, then swapped in.</summary>
    public static void StoreSet(string name, JsonNode? value)
    {
        var file = StoreFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, value?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "null");
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>A file from an offline model download, if that model has been downloaded.</summary>
    public static string? PackFile(string repo, string relative)
    {
        var root = Path.GetFullPath(Path.Combine(PacksDir, repo));
        if (!File.Exists(Path.Combine(root, ".complete"))) return null;
        var file = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(file)
            ? file : null;
    }
}
