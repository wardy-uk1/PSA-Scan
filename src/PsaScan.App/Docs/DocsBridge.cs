using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PsaScan.App.Docs;

/// <summary>
/// The other end of sbhost.js: carries out what ServiceBook's screens ask for (window.sbHost),
/// in place of ServiceBook for Windows' main process. <see cref="DocsServer"/> passes it each
/// POST /api/call; anything that needs the desktop goes through <see cref="IDocsHost"/>.
/// </summary>
public sealed class DocsBridge
{
    private static readonly Regex DataBase = new(@"^/data/[a-z0-9-]+/data/?$", RegexOptions.CultureInvariant);
    private const string BackupFilter = "ServiceBook backup|*.json";

    private readonly ServiceBookFiles _files;
    private readonly ServiceBookPacks _packs;
    private readonly IDocsHost _host;

    public DocsBridge(ServiceBookFiles files, ServiceBookPacks packs, IDocsHost host)
    {
        _files = files;
        _packs = packs;
        _host = host;
    }

    private static string Arg(JsonArray args, int i) => args.Count > i && args[i] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    /// <summary>Carries out one sbHost call. Throws, with a message for the page, if it can't.</summary>
    public async Task<JsonNode?> CallAsync(string method, JsonArray args)
    {
        switch (method)
        {
            case "app:info":
                return new JsonObject
                {
                    ["version"] = $"{_files.Version} (inside PSA Scan)",
                    ["packaged"] = true,
                    ["userData"] = _files.UserDir,
                };
            case "store:get":
                return _files.StoreGet(Arg(args, 0));
            case "store:set":
                _files.StoreSet(Arg(args, 0), args.Count > 1 ? args[1]?.DeepClone() : null);
                return true;
            case "doc:pdf":
            case "doc:print":
                // The page prints a light copy of the document itself; "Save as PDF" is in the print dialog.
                return PrintInstruction(Doc(args));
            case "packs:state":
                return _packs.State();
            case "packs:download":
                _packs.Download(Arg(args, 0), args.Count > 1 && args[1] is JsonValue est && est.TryGetValue<double>(out var d) ? (long)d : 0);
                return null;
            case "packs:cancel":
                _packs.Cancel(Arg(args, 0));
                return null;
            case "packs:delete":
                _packs.Delete(Arg(args, 0));
                return null;
            case "packs:folder":
                Directory.CreateDirectory(_files.PacksDir);
                _host.OpenExternal(new Uri(Path.GetFullPath(_files.PacksDir)));
                return null;
            case "open:external":
                if (Uri.TryCreate(Arg(args, 0), UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps)
                    _host.OpenExternal(url);
                return null;
            case "backup:save":
                return await SaveBackupAsync(args.Count > 0 ? args[0] : null, Arg(args, 1));
            case "backup:open":
                return await OpenBackupAsync();
            default:
                throw new InvalidOperationException($"PSA Scan can't do “{method}” yet.");
        }
    }

    private static DocRequest Doc(JsonArray args)
    {
        var o = args.Count > 0 ? args[0] as JsonObject : null;
        string? S(string k) => o?[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        return new DocRequest(S("base") ?? "", S("ldp") ?? "", S("variant"), S("ref") ?? "", S("title"));
    }

    private static string SafeName(DocRequest o)
    {
        var name = string.Join(" ", (o.Title ?? o.Ref).Split(Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':' }).ToArray(),
            StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (name.Length > 100) name = name[..100];
        return name.Length > 0 ? name : "document";
    }

    /// <summary>
    /// Tells sbhost.js which page to print: the document on its own, in light colours, as
    /// ServiceBook for Windows' PDF does. Only documents served by PSA Scan itself.
    /// </summary>
    private static JsonObject PrintInstruction(DocRequest o)
    {
        if (!DataBase.IsMatch(o.Base) || o.Ref.Length == 0)
            throw new InvalidOperationException("That document can't be printed from here.");
        var query = string.Join("&", new[]
        {
            ("base", o.Base), ("ldp", o.Ldp), ("variant", o.Variant ?? ""), ("ref", o.Ref), ("theme", "light"), ("lang", "en_GB"),
        }.Select(p => $"{p.Item1}={Uri.EscapeDataString(p.Item2)}"));
        return new JsonObject { ["print"] = $"/shared/renderer/doc.html?{query}", ["title"] = SafeName(o) };
    }

    /// <summary>Plain UTF-8 JSON (no BOM), the same file ServiceBook for Windows writes and reads.</summary>
    private async Task<JsonNode?> SaveBackupAsync(JsonNode? json, string name)
    {
        var text = json?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "null";
        var file = await _host.SaveFileAsync(string.IsNullOrWhiteSpace(name) ? "ServiceBook-backup.json" : name,
            BackupFilter, new UTF8Encoding(false).GetBytes(text));
        return file;
    }

    private async Task<JsonNode?> OpenBackupAsync()
    {
        var bytes = await _host.OpenFileAsync(BackupFilter);
        if (bytes is null) return null;
        try { return JsonNode.Parse(Encoding.UTF8.GetString(bytes).TrimStart('﻿')); }
        catch (JsonException) { throw new InvalidOperationException("That isn’t a ServiceBook backup."); }
    }
}

/// <summary>What ServiceBook passes to savePdf / printDoc.</summary>
public sealed record DocRequest(string Base, string Ldp, string? Variant, string Ref, string? Title);
