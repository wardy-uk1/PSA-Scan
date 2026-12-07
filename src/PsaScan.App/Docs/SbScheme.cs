using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace PsaScan.App.Docs;

/// <summary>
/// Serves ServiceBook's private sb:// scheme in WebView2, as ServiceBook for Windows' main.js does:
/// sb://app/data/&lt;repo&gt;/data/&lt;path&gt; is documentation (from an offline download when there is
/// one, otherwise from the community backup online); anything else is ServiceBook's own screens.
/// </summary>
public sealed class SbScheme
{
    public const string Origin = "sb://app/";
    private const string Owner = "citroen-documentation-modern-backup";
    private static readonly Regex DataPath = new(@"^/data/([a-z0-9-]+)/data/(.+)$", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, string> Mime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8", [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml", [".png"] = "image/png", [".avif"] = "image/avif", [".gif"] = "image/gif",
        [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".ico"] = "image/x-icon",
    };

    private readonly HttpClient _http;

    public SbScheme(HttpClient http) => _http = http;

    public static CoreWebView2CustomSchemeRegistration Registration() =>
        new("sb") { TreatAsSecure = true, HasAuthorityComponent = true };

    public void Attach(CoreWebView2 core)
    {
        core.AddWebResourceRequestedFilter("sb://*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                var (status, reason, type, bytes) = await ServeAsync(e.Request.Uri);
                e.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(bytes), status, reason, $"Content-Type: {type}\r\nCache-Control: no-cache");
            }
            catch (Exception ex)
            {
                e.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ex.Message)), 500, "Error", "Content-Type: text/plain");
            }
            finally
            {
                deferral.Complete();
            }
        };
    }

    private static string TypeOf(string path) => Mime.TryGetValue(Path.GetExtension(path), out var t) ? t : "application/octet-stream";

    private static (int, string, string, byte[]) Text(int status, string reason, string text) =>
        (status, reason, "text/plain; charset=utf-8", System.Text.Encoding.UTF8.GetBytes(text));

    private async Task<(int Status, string Reason, string Type, byte[] Body)> ServeAsync(string uri)
    {
        var url = new Uri(uri);
        if (!url.Host.Equals("app", StringComparison.OrdinalIgnoreCase)) return Text(404, "Not Found", "Not found");
        var path = Uri.UnescapeDataString(url.AbsolutePath);

        var m = DataPath.Match(path);
        if (m.Success)
        {
            var repo = m.Groups[1].Value;
            var rel = m.Groups[2].Value;
            var local = ServiceBookFiles.PackFile(repo, rel);
            if (local is not null) return (200, "OK", TypeOf(rel), await File.ReadAllBytesAsync(local));
            try
            {
                using var res = await _http.GetAsync($"https://{Owner}.github.io/{repo}/data/{rel}");
                if (!res.IsSuccessStatusCode) return Text((int)res.StatusCode, "Not Found", $"HTTP {(int)res.StatusCode}");
                return (200, "OK", TypeOf(rel), await res.Content.ReadAsByteArrayAsync());
            }
            catch (HttpRequestException)
            {
                return Text(503, "Offline", "Offline");
            }
            catch (TaskCanceledException)
            {
                return Text(503, "Offline", "Offline");
            }
        }

        // ServiceBook's own screens, from the servicebook folder next to PsaScan.exe.
        var root = Path.GetFullPath(ServiceBookFiles.AppDir);
        var file = Path.GetFullPath(Path.Combine(root, (path == "/" ? "index.html" : path.TrimStart('/')).Replace('/', Path.DirectorySeparatorChar)));
        if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            return Text(404, "Not Found", "Not found");
        return (200, "OK", TypeOf(file), await File.ReadAllBytesAsync(file));
    }
}
