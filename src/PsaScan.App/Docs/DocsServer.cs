using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PsaScan.App.Docs;

/// <summary>
/// A private web server on 127.0.0.1 that shows ServiceBook's screens in any web view or browser,
/// in place of WebView2's sb:// scheme and chrome.webview bridge:
/// <list type="bullet">
/// <item><c>GET /*</c>: ServiceBook's screens (sbhost.js is added to every page; lib.js's sb://app/ becomes /).</item>
/// <item><c>GET /data/&lt;repo&gt;/data/&lt;path&gt;</c>: documentation, from an offline download if there is one, otherwise from the community backup online.</item>
/// <item><c>POST /api/call</c>: <c>{id, method, args}</c> → <c>{id, result}</c> or <c>{id, error}</c>, carried out by <see cref="DocsBridge"/>.</item>
/// <item><c>GET /api/events</c>: server-sent events <c>packs:state</c> and <c>psascan:open</c>.</item>
/// </list>
/// Only this run of PSA Scan can use it: every request needs a random token (in the entry URL, then a
/// cookie), the Host header must be 127.0.0.1:&lt;port&gt;, and the API takes same-origin JSON POSTs only.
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
    private HttpListener? _listener;
    private Task _acceptLoop = Task.CompletedTask;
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

    private string Host => $"127.0.0.1:{_port}";

    private string Origin => $"http://127.0.0.1:{_port}";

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
    public Task StartAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_listener is not null) return Task.CompletedTask;
        for (var attempt = 1; ; attempt++)
        {
            var port = FreePort();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
            }
            catch (HttpListenerException) when (attempt < 5)
            {
                listener.Close(); // another program took the port first: try another
                continue;
            }
            _listener = listener;
            _port = port;
            break;
        }
        _acceptLoop = AcceptLoopAsync(_listener);
        return Task.CompletedTask;
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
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

    private async Task AcceptLoopAsync(HttpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return; // stopped
            }
            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var req = context.Request;
        var res = context.Response;
        var keepOpen = false;
        try
        {
            res.Headers["Cache-Control"] = "no-store";
            res.Headers["X-Content-Type-Options"] = "nosniff";
            res.Headers["X-Frame-Options"] = "SAMEORIGIN";
            res.Headers["Referrer-Policy"] = "no-referrer";

            // 1. Only this address (stops DNS rebinding: a web site whose name points at 127.0.0.1).
            if (!string.Equals(req.Headers["Host"], Host, StringComparison.OrdinalIgnoreCase))
            {
                await TextAsync(res, 403, "Forbidden");
                return;
            }

            // 2. Only this run of PSA Scan: the token, first in the URL, then in the cookie.
            var viaQuery = Matches(req.QueryString["t"]);
            if (!viaQuery && !Matches(req.Cookies[CookieName]?.Value))
            {
                await TextAsync(res, 403, "Forbidden");
                return;
            }
            if (viaQuery) res.AppendHeader("Set-Cookie", $"{CookieName}={_token}; Path=/; HttpOnly; SameSite=Strict");

            var raw = req.RawUrl ?? "/";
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
                    await ApiCallAsync(req, res);
                    return;
                case "/api/events":
                    keepOpen = true;
                    await EventsAsync(req, res);
                    return;
            }
            if (path.StartsWith("/api/", StringComparison.Ordinal))
            {
                await TextAsync(res, 404, "Not found");
                return;
            }
            if (req.HttpMethod != "GET")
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
            if (data.Success) await DataAsync(res, data.Groups[1].Value, data.Groups[2].Value);
            else await AssetAsync(res, path);
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
        {
            // the page went away mid-reply
        }
        catch (Exception ex)
        {
            try { await TextAsync(res, 500, ex.Message); } catch (Exception inner) when (inner is HttpListenerException or IOException or InvalidOperationException or ObjectDisposedException) { }
        }
        finally
        {
            if (!keepOpen) Close(res);
        }
    }

    private bool Matches(string? candidate) =>
        candidate is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(candidate), Encoding.ASCII.GetBytes(_token));

    private static void Close(HttpListenerResponse res)
    {
        try { res.Close(); }
        catch (Exception ex) when (ex is HttpListenerException or IOException or InvalidOperationException or ObjectDisposedException) { }
    }

    private static string TypeOf(string path) => Mime.TryGetValue(Path.GetExtension(path), out var t) ? t : "application/octet-stream";

    private static Task TextAsync(HttpListenerResponse res, int status, string text) =>
        SendAsync(res, status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

    private static async Task SendAsync(HttpListenerResponse res, int status, string type, byte[] body)
    {
        res.StatusCode = status;
        res.ContentType = type;
        res.ContentLength64 = body.Length;
        await res.OutputStream.WriteAsync(body);
    }

    // ------------------------------------------------------------------ ServiceBook's screens --

    private async Task AssetAsync(HttpListenerResponse res, string path)
    {
        var file = ServiceBookFiles.Inside(_root, path == "/" ? "index.html" : path.TrimStart('/'));
        if (file is null || !File.Exists(file))
        {
            await TextAsync(res, 404, "Not found");
            return;
        }
        var bytes = await File.ReadAllBytesAsync(file);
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
    private async Task DataAsync(HttpListenerResponse res, string repo, string rel)
    {
        var segments = rel.Split('/');
        if (rel.Contains('\\') || segments.Any(s => s is "" or "." or ".."))
        {
            await TextAsync(res, 404, "Not found");
            return;
        }
        var local = _packs.Files.PackFile(repo, rel);
        if (local is not null)
        {
            await SendAsync(res, 200, TypeOf(rel), await File.ReadAllBytesAsync(local));
            return;
        }
        var url = $"{_liveBase}{repo}/data/{string.Join("/", segments.Select(Uri.EscapeDataString))}";
        byte[] body;
        try
        {
            using var live = await _http().GetAsync(url, _stop.Token);
            if (!live.IsSuccessStatusCode)
            {
                await TextAsync(res, (int)live.StatusCode, $"HTTP {(int)live.StatusCode}");
                return;
            }
            body = await live.Content.ReadAsByteArrayAsync(_stop.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await TextAsync(res, 503, "Offline");
            return;
        }
        await SendAsync(res, 200, TypeOf(rel), body);
    }

    // ------------------------------------------------------------------ the bridge --

    private async Task ApiCallAsync(HttpListenerRequest req, HttpListenerResponse res)
    {
        if (req.HttpMethod != "POST")
        {
            await TextAsync(res, 405, "Method not allowed");
            return;
        }
        var origin = req.Headers["Origin"];
        if (origin is not null && origin != Origin)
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
        if (req.ContentLength64 > MaxBody)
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
            while ((n = await req.InputStream.ReadAsync(buffer)) > 0)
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
            reply["error"] = ex.Message;
        }
        await SendAsync(res, 200, Mime[".json"], Encoding.UTF8.GetBytes(reply.ToJsonString()));
    }

    // ------------------------------------------------------------------ events --

    private sealed class EventClient(HttpListenerResponse response)
    {
        public HttpListenerResponse Response { get; } = response;
        public SemaphoreSlim Lock { get; } = new(1, 1);
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task EventsAsync(HttpListenerRequest req, HttpListenerResponse res)
    {
        if (req.HttpMethod != "GET")
        {
            await TextAsync(res, 405, "Method not allowed");
            Close(res);
            return;
        }
        res.StatusCode = 200;
        res.ContentType = "text/event-stream; charset=utf-8";
        res.SendChunked = true;
        var client = new EventClient(res);
        JsonObject? pending;
        lock (_lock)
        {
            if (_stop.IsCancellationRequested)
            {
                Close(res);
                return;
            }
            _clients.Add(client);
            pending = _pendingOpen;
            _pendingOpen = null;
        }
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
            Close(res);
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
            await client.Response.OutputStream.WriteAsync(bytes);
            await client.Response.OutputStream.FlushAsync();
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException)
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
        var listener = _listener;
        if (listener is not null)
        {
            try { listener.Stop(); } catch (ObjectDisposedException) { }
            listener.Close();
        }
        await _acceptLoop;
    }
}
