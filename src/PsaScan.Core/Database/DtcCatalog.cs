using System.Text.Json;
using PsaScan.Core.Protocols;

namespace PsaScan.Core.Database;

public class DtcCatalog
{
    public const string NoDescription = "No description yet";

    private readonly Dictionary<string, string> _generic;

    private DtcCatalog(Dictionary<string, string> generic) => _generic = generic;

    public static DtcCatalog Load(string genericPath)
    {
        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(genericPath))
                      ?? throw new DatabaseException(genericPath, "file is empty");
            return new DtcCatalog(new Dictionary<string, string>(raw, StringComparer.OrdinalIgnoreCase));
        }
        catch (JsonException ex)
        {
            throw new DatabaseException(genericPath, "invalid JSON: " + ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DatabaseException(genericPath, "cannot read file: " + ex.Message, ex);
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
