using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace PsaScan.App.Docs;

/// <summary>
/// The other end of sbhost.js: carries out what ServiceBook's screens ask for (window.sbHost),
/// in place of ServiceBook for Windows' main process.
/// </summary>
public sealed class DocsBridge
{
    private readonly CoreWebView2 _core;
    private readonly SbScheme _scheme;
    private readonly ServiceBookPacks _packs;

    public DocsBridge(CoreWebView2 core, SbScheme scheme, HttpClient http)
    {
        _core = core;
        _scheme = scheme;
        _packs = new ServiceBookPacks(http, state =>
            Application.Current?.Dispatcher.InvokeAsync(() => Send(new JsonObject
            {
                ["kind"] = "event", ["channel"] = "packs:state", ["value"] = state,
            })));
        _core.WebMessageReceived += OnMessage;
        // If the document frame posts to PSA Scan rather than its parent, hand its message back.
        _core.FrameCreated += (frameSource, created) =>
            created.Frame.WebMessageReceived += (frame, m) => Forward(m.WebMessageAsJson);
    }

    private void Send(JsonNode message)
    {
        try { _core.PostWebMessageAsJson(message.ToJsonString()); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { /* page closing */ }
    }

    private void Forward(string json)
    {
        JsonNode? value;
        try { value = JsonNode.Parse(json); } catch (JsonException) { return; }
        Send(new JsonObject { ["kind"] = "frame", ["value"] = value });
    }

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonNode? msg;
        try { msg = JsonNode.Parse(e.WebMessageAsJson); } catch (JsonException) { return; }
        if (msg is not JsonObject obj) return;
        if (obj["kind"]?.GetValue<string>() != "call")
        {
            Forward(e.WebMessageAsJson); // a document-frame message that arrived here
            return;
        }
        var id = obj["id"]?.GetValue<int>() ?? 0;
        var method = obj["method"]?.GetValue<string>() ?? "";
        var args = obj["args"] as JsonArray ?? new JsonArray();
        var reply = new JsonObject { ["kind"] = "reply", ["id"] = id };
        try
        {
            reply["value"] = await CallAsync(method, args);
        }
        catch (Exception ex)
        {
            reply["error"] = ex.Message;
        }
        Send(reply);
    }

    private static string Arg(JsonArray args, int i) => args.Count > i && args[i] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private async Task<JsonNode?> CallAsync(string method, JsonArray args)
    {
        switch (method)
        {
            case "app:info":
                return new JsonObject
                {
                    ["version"] = $"{ServiceBookFiles.Version} (inside PSA Scan)",
                    ["packaged"] = true,
                    ["userData"] = ServiceBookFiles.UserDir,
                };
            case "store:get":
                return ServiceBookFiles.StoreGet(Arg(args, 0));
            case "store:set":
                ServiceBookFiles.StoreSet(Arg(args, 0), args.Count > 1 ? args[1]?.DeepClone() : null);
                return true;
            case "doc:pdf":
                return await SavePdfAsync(Doc(args));
            case "doc:print":
                return await PrintAsync(Doc(args));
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
                Directory.CreateDirectory(ServiceBookFiles.PacksDir);
                Open(ServiceBookFiles.PacksDir);
                return null;
            case "open:external":
                var url = Arg(args, 0);
                if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) Open(url);
                return null;
            case "backup:save":
                return SaveBackup(args.Count > 0 ? args[0] : null, Arg(args, 1));
            case "backup:open":
                return OpenBackup();
            default:
                throw new InvalidOperationException($"PSA Scan can't do “{method}” yet.");
        }
    }

    private static void Open(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    private static DocRequest Doc(JsonArray args)
    {
        var o = args.Count > 0 ? args[0] as JsonObject : null;
        string? S(string k) => o?[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        return new DocRequest(S("base") ?? "", S("ldp") ?? "", S("variant"), S("ref") ?? "", S("title"));
    }

    private static string SafeName(DocRequest o)
    {
        var name = string.Join(" ", (o.Title ?? o.Ref).Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (name.Length > 100) name = name[..100];
        return name.Length > 0 ? name : "document";
    }

    private async Task<JsonNode?> SavePdfAsync(DocRequest o)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save as PDF",
            FileName = SafeName(o) + ".pdf",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
        };
        if (dialog.ShowDialog() != true) return null;
        await DocPdf.RenderAsync(_core.Environment, _scheme, o, dialog.FileName);
        Process.Start("explorer.exe", $"/select,\"{dialog.FileName}\"");
        return dialog.FileName;
    }

    /// <summary>Makes the A4 PDF and opens it in the PDF viewer, which shows a preview and prints it.</summary>
    private async Task<JsonNode?> PrintAsync(DocRequest o)
    {
        var dir = Path.Combine(Path.GetTempPath(), "PSA Scan print");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{SafeName(o)}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
        await DocPdf.RenderAsync(_core.Environment, _scheme, o, file);
        Open(file);
        return true;
    }

    private static JsonNode? SaveBackup(JsonNode? json, string name)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Back up ServiceBook",
            FileName = string.IsNullOrWhiteSpace(name) ? "ServiceBook-backup.json" : name,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Filter = "ServiceBook backup (*.json)|*.json",
            DefaultExt = ".json",
        };
        if (dialog.ShowDialog() != true) return null;
        File.WriteAllText(dialog.FileName, json?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "null");
        return dialog.FileName;
    }

    private static JsonNode? OpenBackup()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Restore from backup",
            Filter = "ServiceBook backup (*.json)|*.json|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog() != true) return null;
        try { return JsonNode.Parse(File.ReadAllText(dialog.FileName)); }
        catch (JsonException) { throw new InvalidOperationException("That isn’t a ServiceBook backup."); }
    }
}
