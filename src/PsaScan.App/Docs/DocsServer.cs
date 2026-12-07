using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PsaScan.App.Docs;

/// <summary>
/// A private web server on 127.0.0.1 (Kestrel) that shows ServiceBook's screens in any web view or
/// browser, in place of WebView2's sb:// scheme and chrome.webview bridge:
/// <list type="bullet">
/// <item><c>GET /*</c>: ServiceBook's screens (sbhost.js is added to every page; lib.js's sb://app/ becomes /).</item>
/// <item><c>GET /data/&lt;repo&gt;/data/&lt;path&gt;</c>: documentation, from an offline download if there is one, otherwise from the community backup online.</item>
/// <item><c>POST /api/call</c>: <c>{id, method, args}</c> → <c>{id, result}</c> or <c>{id, error}</c>, carried out by <see cref="DocsBridge"/>.</item>
/// <item><c>GET /api/events</c>: server-sent events <c>packs:state</c> and <c>psascan:open</c>.</item>
/// </list>
/// Only this run of PSA Scan can use it: every request needs a random token (in the entry URL, then a
/// cookie), the Host header must be 127.0.0.1:&lt;port&gt;, and the API takes same-origin JSON POSTs only.
/// Kestrel rather than HttpListener, because HttpListener on Windows goes through http.sys, which
/// refuses ordinary users without a URL reservation.
/// </summary>
public sealed class DocsServer : IAsyncDisposable
{
    public const string DefaultLiveBase = "https://citroen-documentation-modern-backup.github.io/";
    private const string ShimPath = "/__psascan/sbhost.js";
    private const long MaxBody = 32L * 1024 * 1024;
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(20);
    private static readonly Regex DataPath = new(@"^/data/([a-z0-9-]+)/data/(.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex HeadTag = new(@"<head(\s[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Lazy<HttpClient> SharedHttp = new(CreateDefaultHttp);
    private static readonly Lazy<byte[]> Shim = new(ReadShim);

    private static readonly Dictionary<string, string> Mime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8", [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml", [".png"] = "image/png", [".avif"] = "image/avif", [".gif"] = "image/gif",
        [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".ico"] = "image/x-icon", [".webp"] = "image/webp",
        [".woff2"] = "font/woff2", [".txt"] = "text/plain; charset=utf-8",
    };

    private readonly string _root;
    private readonly ServiceBookPacks _packs;
    private readonly DocsBridge _bridge;
    private readonly Func<HttpClient> _http;
    private readonly string _liveBase;
    private readonly string _token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private readonly CancellationTokenSource _stop = new();
    private readonly object _lock = new();
    private readonly List<EventClient> _clients = new();
    private WebApplication? _app;
    private JsonObject? _pendingOpen;
    private int _port;
    private bool _disposed;

    /// <param name="servicebookRoot">The folder with ServiceBook's screens (index.html, js/, shared/…).</param>
    /// <param name="packs">Offline model downloads; its changes are pushed to the page.</param>
    /// <param name="bridge">Carries out the page's sbHost calls.</param>
    /// <param name="http">The HTTP client for live documentation (one with a 60 s timeout by default).</param>
    /// <param name="liveBase">Where live documentation comes from: <c>&lt;liveBase&gt;&lt;repo&gt;/data/&lt;path&gt;</c>.</param>
    public DocsServer(string servicebookRoot, ServiceBookPacks packs, DocsBridge bridge, Func<HttpClient>? http = null, string? liveBase = null)
    {
        _root = Path.GetFullPath(servicebookRoot);
        _packs = packs;
        _bridge = bridge;
        _http = http ?? (() => SharedHttp.Value);
        _liveBase = (liveBase ?? DefaultLiveBase).TrimEnd('/') + "/";
        _packs.Changed += OnPacksChanged;
    }

    /// <summary>The address to open: <c>http://127.0.0.1:&lt;port&gt;/index.html?t=&lt;token&gt;</c>.</summary>
    public Uri EntryUrl => _port == 0
        ? throw new InvalidOperationException("The Docs server hasn't started.")
        : new Uri($"http://127.0.0.1:{_port}/index.html?t={_token}");

    /// <summary>The cookie that carries the token after the first page load (one per port, so two copies of PSA Scan don't clash).</summary>
    public string CookieName => $"psascan_{_port}";

    private string ExpectedHost => $"127.0.0.1:{_port}";

    private string ExpectedOrigin => $"http://127.0.0.1:{_port}";

    public static HttpClient CreateDefaultHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PSA-Scan");
        return http;
    }

    private static byte[] ReadShim()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PsaScan.App.Docs.sbhost.js")
                           ?? throw new FileNotFoundException("sbhost.js is missing from PSA Scan.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Starts listening on a free port on 127.0.0.1.</summary>
    public async Task StartAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_app is not null) return;

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = Array.Empty<string>(),
            ContentRootPath = _root,
            EnvironmentName = Environments.Production,
        });
        builder.Logging.ClearProviders(); // PSA Scan is a desktop app: no console chatter
        builder.Services.AddSingleton<IHostLifetime, QuietLifetime>(); // Ctrl+C and SIGTERM stay the app's own
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(5));
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.Listen(IPAddress.Loopback, 0); // 127.0.0.1 only; the system picks a free port
            o.AddServerHeader = false;
            o.Limits.MaxRequestBodySize = MaxBody;
            o.Limits.MaxRequestHeadersTotalSize = 64 * 1024;
        });
        var app = builder.Build();
        app.Run(HandleAsync);
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault()
                      ?? throw new InvalidOperationException("The Docs server didn't say which port it's on.");
        _port = new Uri(address).Port;
        _app = app;
    }

    /// <summary>A host lifetime that leaves the process's signals alone (the default one would catch Ctrl+C).</summary>
    private sealed class QuietLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>Opens the car with this VIN (or ServiceBook's home) and searches its documents.
    /// Kept until a page is listening, if none is yet.</summary>
    public void Navigate(string? vin, string? search)
    {
        var value = new JsonObject { ["vin"] = vin, ["search"] = search };
        lock (_lock)
        {
            if (_clients.Count == 0)
            {
                _pendingOpen = value;
                return;
            }
        }
        _ = BroadcastAsync("psascan:open", value);
    }

    private void OnPacksChanged(JsonObject state) => _ = BroadcastAsync("packs:state", state);

    private async Task HandleAsync(HttpContext context)
    {
        var req = context.Request;
        var res = context.Response;
        try
        {
            res.Headers.CacheControl = "no-store";
            res.Headers.XContentTypeOptions = "nosniff";
            res.Headers.XFrameOptions = "SAMEORIGIN";
            res.Headers["Referrer-Policy"] = "no-referrer";

            // 1. Only this address (stops DNS rebinding: a web site whose name points at 127.0.0.1).
            if (!string.Equals(req.Headers.Host.ToString(), ExpectedHost, StringComparison.OrdinalIgnoreCase))
            {
                await TextAsync(res, 403, "Forbidden");
                return;
            }

            // 2. Only this run of PSA Scan: the token, first in the URL, then in the cookie.
            var viaQuery = req.Query.TryGetValue("t", out var t) && t.Count == 1 && Matches(t[0]);
            if (!viaQuery && !Matches(req.Cookies[CookieName]))
            {
                await TextAsync(res, 403, "Forbidden");
                return;
            }
            if (viaQuery) res.Headers.Append("Set-Cookie", $"{CookieName}={_token}; Path=/; HttpOnly; SameSite=Strict");

            // The path exactly as sent (Kestrel's own Path has dot segments already folded away), decoded once.
            var raw = context.Features.Get<IHttpRequestFeature>()?.RawTarget ?? "/";
            var q = raw.IndexOf('?');
            var path = Uri.UnescapeDataString(q < 0 ? raw : raw[..q]);
            if (!path.StartsWith('/') || path.Contains('\0'))
            {
                await TextAsync(res, 404, "Not found");
                return;
            }

            switch (path)
            {
                case "/api/call":
                    await ApiCallAsync(context);
                    return;
                case "/api/events":
                    await EventsAsync(context);
                    return;
            }
            if (path.StartsWith("/api/", StringComparison.Ordinal))
            {
                await TextAsync(res, 404, "Not found");
                return;
            }
            if (!HttpMethods.IsGet(req.Method))
            {
                await TextAsync(res, 405, "Method not allowed");
                return;
            }
            if (path == ShimPath)
            {
                await SendAsync(res, 200, Mime[".js"], Shim.Value);
                return;
            }
            var data = DataPath.Match(path);
            if (data.Success) await DataAsync(context, data.Groups[1].Value, data.Groups[2].Value);
            else await AssetAsync(res, path);
        }
        catch (Exception) when (context.RequestAborted.IsCancellationRequested || res.HasStarted)
        {
            context.Abort(); // the page went away mid-reply, or the reply was already on its way
        }
        catch (Exception)
        {
            // Nothing about files or paths goes back to the page.
            await TextAsync(res, 500, "Something went wrong in PSA Scan.");
        }
    }

    private bool Matches(string? candidate) =>
        candidate is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(candidate), Encoding.ASCII.GetBytes(_token));

    private static string TypeOf(string path) => Mime.TryGetValue(Path.GetExtension(path), out var t) ? t : "application/octet-stream";

    private static Task TextAsync(HttpResponse res, int status, string text) =>
        SendAsync(res, status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

    private static async Task SendAsync(HttpResponse res, int status, string type, byte[] body)
    {
        res.StatusCode = status;
        res.ContentType = type;
        res.ContentLength = body.Length;
        await res.Body.WriteAsync(body);
    }

    /// <summary>Reads a file; a missing one is a 404, any other trouble a 500 (never an empty 200).</summary>
    private static async Task<byte[]?> ReadOrAnswerAsync(HttpResponse res, string file)
    {
        try
        {
            return await File.ReadAllBytesAsync(file);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            await TextAsync(res, 404, "Not found");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await TextAsync(res, 500, "Couldn't read that file.");
        }
        return null;
    }

    // ------------------------------------------------------------------ ServiceBook's screens --

    private async Task AssetAsync(HttpResponse res, string path)
    {
        var file = ServiceBookFiles.Inside(_root, path == "/" ? "index.html" : path.TrimStart('/'));
        if (file is null || !File.Exists(file))
        {
            await TextAsync(res, 404, "Not found");
            return;
        }
        var bytes = await ReadOrAnswerAsync(res, file);
        if (bytes is null) return;
        var name = Path.GetFileName(file);
        if (name.Equals("lib.js", StringComparison.OrdinalIgnoreCase))
            bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("sb://app/", "/", StringComparison.Ordinal));
        else if (Path.GetExtension(name).Equals(".html", StringComparison.OrdinalIgnoreCase))
            bytes = Encoding.UTF8.GetBytes(WithShim(Encoding.UTF8.GetString(bytes)));
        await SendAsync(res, 200, TypeOf(file), bytes);
    }

    /// <summary>Puts sbhost.js first in the page's head, so it runs before ServiceBook's own scripts.</summary>
    private static string WithShim(string html)
    {
        const string tag = "<script src=\"" + ShimPath + "\"></script>";
        var head = HeadTag.Match(html);
        return head.Success ? html.Insert(head.Index + head.Length, "\n" + tag) : tag + "\n" + html;
    }

    // ------------------------------------------------------------------ documentation --

    /// <summary>The offline download's copy if there is one, otherwise the live site's (503 when offline).</summary>
    private async Task DataAsync(HttpContext context, string repo, string rel)
    {
        var res = context.Response;
        // Documentation is data: even if a file is HTML or SVG, it may not run scripts against the bridge.
        res.Headers.ContentSecurityPolicy = "sandbox";
        var segments = rel.Split('/');
        if (rel.Contains('\\') || segments.Any(s => s is "" or "." or ".."))
        {
            await TextAsync(res, 404, "Not found");
            return;
        }
        var local = _packs.Files.PackFile(repo, rel);
        if (local is not null)
        {
            var bytes = await ReadOrAnswerAsync(res, local);
            if (bytes is not null) await SendAsync(res, 200, TypeOf(rel), bytes);
            return;
        }
        var url = $"{_liveBase}{repo}/data/{string.Join("/", segments.Select(Uri.EscapeDataString))}";
        byte[] body;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, context.RequestAborted);
            using var live = await _http().GetAsync(url, cts.Token);
            if (!live.IsSuccessStatusCode)
            {
                await TextAsync(res, (int)live.StatusCode, $"HTTP {(int)live.StatusCode}");
                return;
            }
            body = await live.Content.ReadAsByteArrayAsync(cts.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !context.RequestAborted.IsCancellationRequested)
        {
            await TextAsync(res, 503, "Offline");
            return;
        }
        await SendAsync(res, 200, TypeOf(rel), body);
    }

    // ------------------------------------------------------------------ the bridge --

    private async Task ApiCallAsync(HttpContext context)
    {
        var req = context.Request;
        var res = context.Response;
        if (!HttpMethods.IsPost(req.Method))
        {
            await TextAsync(res, 405, "Method not allowed");
            return;
        }
        if (req.Headers.TryGetValue("Origin", out var origin) && origin.ToString() != ExpectedOrigin)
        {
            await TextAsync(res, 403, "Forbidden");
            return;
        }
        var type = (req.ContentType ?? "").Split(';')[0].Trim();
        if (!type.Equals("application/json", StringComparison.OrdinalIgnoreCase))
        {
            await TextAsync(res, 415, "JSON only");
            return;
        }
        if (req.ContentLength > MaxBody)
        {
            await TextAsync(res, 413, "Too big");
            return;
        }

        JsonObject call;
        try
        {
            using var body = new MemoryStream();
            var buffer = new byte[1 << 16];
            int n;
            while ((n = await req.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
            {
                if (body.Length + n > MaxBody)
                {
                    await TextAsync(res, 413, "Too big");
                    return;
                }
                body.Write(buffer, 0, n);
            }
            call = JsonNode.Parse(body.ToArray()) as JsonObject ?? throw new JsonException("not an object");
        }
        catch (BadHttpRequestException ex)
        {
            await TextAsync(res, ex.StatusCode, "Bad request");
            return;
        }
        catch (JsonException)
        {
            await TextAsync(res, 400, "Bad request");
            return;
        }

        var reply = new JsonObject { ["id"] = call["id"]?.DeepClone() };
        try
        {
            var method = call["method"] is JsonValue m && m.TryGetValue<string>(out var s) ? s : "";
            reply["result"] = await _bridge.CallAsync(method, call["args"] as JsonArray ?? new JsonArray());
        }
        catch (Exception ex)
        {
            reply["error"] = ex.Message; // the bridge's own messages, written for the page
        }
        await SendAsync(res, 200, Mime[".json"], Encoding.UTF8.GetBytes(reply.ToJsonString()));
    }

    // ------------------------------------------------------------------ events --

    private sealed class EventClient(HttpResponse response)
    {
        public HttpResponse Response { get; } = response;
        public SemaphoreSlim Lock { get; } = new(1, 1);
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task EventsAsync(HttpContext context)
    {
        var res = context.Response;
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            await TextAsync(res, 405, "Method not allowed");
            return;
        }
        res.StatusCode = 200;
        res.ContentType = "text/event-stream; charset=utf-8";
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        var client = new EventClient(res);
        JsonObject? pending;
        lock (_lock)
        {
            if (_stop.IsCancellationRequested) return;
            _clients.Add(client);
            pending = _pendingOpen;
            _pendingOpen = null;
        }
        using var gone = context.RequestAborted.Register(() => client.Done.TrySetResult());
        try
        {
            await WriteAsync(client, ": PSA Scan\nretry: 2000\n\n");
            if (pending is not null) await WriteAsync(client, Event("psascan:open", pending));
            while (!client.Done.Task.IsCompleted)
            {
                var beat = Task.Delay(Heartbeat, _stop.Token);
                if (await Task.WhenAny(client.Done.Task, beat) == beat) await WriteAsync(client, ": still here\n\n");
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
        finally
        {
            lock (_lock) _clients.Remove(client);
            // Wait out any write in progress and stop later ones: the response is finished once this returns.
            await client.Lock.WaitAsync();
            client.Done.TrySetResult();
            client.Lock.Release();
        }
    }

    private static string Event(string name, JsonNode value) => $"event: {name}\ndata: {value.ToJsonString()}\n\n";

    private static async Task WriteAsync(EventClient client, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await client.Lock.WaitAsync();
        try
        {
            if (client.Done.Task.IsCompleted) return;
            await client.Response.Body.WriteAsync(bytes);
            await client.Response.Body.FlushAsync();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            client.Done.TrySetResult(); // the page went away
        }
        finally
        {
            client.Lock.Release();
        }
    }

    private async Task BroadcastAsync(string name, JsonNode value)
    {
        EventClient[] clients;
        lock (_lock) clients = _clients.ToArray();
        var text = Event(name, value);
        foreach (var client in clients) await WriteAsync(client, text);
    }

    /// <summary>Stops the server, ends open event streams and frees the port.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _packs.Changed -= OnPacksChanged;
        EventClient[] clients;
        lock (_lock)
        {
            _stop.Cancel();
            clients = _clients.ToArray();
        }
        foreach (var client in clients) client.Done.TrySetResult();
        if (_app is { } app)
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
