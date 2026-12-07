using System.Text.Json;
using System.Text.RegularExpressions;

namespace PsaScan.Core.Database;

/// <summary>
/// Turns a fault into words to search the car's workshop documents with (data/docs/search-rules.json).
/// Citroën's documents never mention fault codes, so the fault's description is matched against
/// rules that name the part; failing that, the module's own search words, then its name.
/// </summary>
public class DocsSearchRules
{
    private readonly IReadOnlyList<(Regex Match, string Search)> _rules;

    private DocsSearchRules(IReadOnlyList<(Regex, string)> rules) => _rules = rules;

    public static DocsSearchRules Empty { get; } = new(Array.Empty<(Regex, string)>());

    public int Count => _rules.Count;

    public static DocsSearchRules Load(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var rules = new List<(Regex, string)>();
            if (doc.RootElement.TryGetProperty("rules", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in list.EnumerateArray())
                {
                    var match = r.TryGetProperty("match", out var m) ? m.GetString() : null;
                    var search = r.TryGetProperty("search", out var s) ? s.GetString() : null;
                    if (string.IsNullOrWhiteSpace(match) || string.IsNullOrWhiteSpace(search))
                        throw new DatabaseException(path, "each rule needs 'match' and 'search'");
                    Regex regex;
                    try { regex = new Regex(match, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
                    catch (ArgumentException ex) { throw new DatabaseException(path, $"invalid pattern '{match}'", ex); }
                    rules.Add((regex, search));
                }
            }
            return new DocsSearchRules(rules);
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

    /// <summary>Search words for a fault with this description, found by this module.</summary>
    public string For(string? description, ModuleDefinition module)
    {
        if (!string.IsNullOrWhiteSpace(description) && description != DtcCatalog.NoDescription)
            foreach (var (match, search) in _rules)
                if (match.IsMatch(description)) return search;
        return string.IsNullOrWhiteSpace(module.DocsSearch) ? module.Name : module.DocsSearch;
    }
}
