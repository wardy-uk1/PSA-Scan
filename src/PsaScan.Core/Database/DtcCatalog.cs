using System.Text.Json;
using PsaScan.Core.Protocols;

namespace PsaScan.Core.Database;

/// <summary>
/// Plain-English meanings of fault codes. A module's own list wins; then the files in
/// data/dtc, with generic.json first and the rest in name order (the first file to describe a
/// code wins). A file is either a plain { "code": "text" } object, or
/// { "source": "…", "codes": { "code": "text" } }.
/// </summary>
public class DtcCatalog
{
    public const string NoDescription = "No description yet";

    private readonly Dictionary<string, string> _generic;

    private DtcCatalog(Dictionary<string, string> generic) => _generic = generic;

    public int Count => _generic.Count;

    /// <summary>One file (used by tests and older callers).</summary>
    public static DtcCatalog Load(string path)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        AddFile(all, path);
        return new DtcCatalog(all);
    }

    /// <summary>Every *.json file in the folder: generic.json first, then the others by name.</summary>
    public static DtcCatalog LoadFolder(string folder)
    {
        if (!Directory.Exists(folder)) throw new DatabaseException(folder, "fault code folder not found");
        var files = Directory.GetFiles(folder, "*.json")
            .OrderBy(f => Path.GetFileName(f).Equals("generic.json", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files) AddFile(all, f);
        return new DtcCatalog(all);
    }

    private static void AddFile(Dictionary<string, string> all, string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new DatabaseException(path, "expected a JSON object");
            var codes = root.TryGetProperty("codes", out var c) && c.ValueKind == JsonValueKind.Object ? c : root;
            foreach (var p in codes.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String) continue; // "source", "about" etc. at the top of a plain file
                var text = p.Value.GetString();
                if (!string.IsNullOrWhiteSpace(text)) all.TryAdd(p.Name, text);
            }
        }
        catch (JsonException ex)
        {
            throw new DatabaseException(path, "invalid JSON: " + ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DatabaseException(path, "cannot read file: " + ex.Message, ex);
        }
    }

    public string Describe(Dtc dtc, ModuleDefinition module)
    {
        // Module dictionaries built by hand may not be case-insensitive, so compare explicitly.
        foreach (var (key, text) in module.Dtcs)
            if (string.Equals(key, dtc.Code, StringComparison.OrdinalIgnoreCase)) return text;
        return _generic.TryGetValue(dtc.Code, out var generic) ? generic : NoDescription;
    }
}
