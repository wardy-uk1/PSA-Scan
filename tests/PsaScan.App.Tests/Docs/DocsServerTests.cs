using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using PsaScan.App.Docs;

namespace PsaScan.App.Tests.Docs;

/// <summary>
/// The Docs localhost server, driven with a real HttpClient (and raw sockets where HttpClient would
/// tidy the request up). Live fetches go to a fake handler: these tests never touch the network.
/// </summary>
public sealed class DocsServerTests : IAsyncLifetime
{
    private const string LiveBase = "http://live.test/";
    private const string Repo = "ds-test";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "psascan-docs-" + Guid.NewGuid().ToString("N"));
    private readonly FakeLive _live = new();
    private readonly FakeHost _host = new();
    private string _root = "";
    private ServiceBookFiles _files = null!;
    private ServiceBookPacks _packs = null!;
    private DocsServer _server = null!;
    private HttpClient _web = null!;
    private HttpClient _liveClient = null!;

    public async Task InitializeAsync()
    {
        _root = Path.Combine(_dir, "servicebook");
        Directory.CreateDirectory(Path.Combine(_root, "js"));
        Directory.CreateDirectory(Path.Combine(_root, "shared", "renderer"));
        File.WriteAllText(Path.Combine(_root, "index.html"),
            "<!doctype html>\n<html><head>\n<meta charset=\"utf-8\">\n<script type=\"module\" src=\"js/app.js\"></script>\n</head><body></body></html>");
        File.WriteAllText(Path.Combine(_root, "app.css"), "body{color:red}");
        File.WriteAllText(Path.Combine(_root, "VERSION"), "1.2.3");
        File.WriteAllText(Path.Combine(_root, "js", "lib.js"), "export const dataBase = (repo) => `sb://app/data/${repo}/data/`;");
        File.WriteAllText(Path.Combine(_root, "shared", "renderer", "doc.html"), "<html><head></head><body>doc</body></html>");
        File.WriteAllText(Path.Combine(_dir, "secret.txt"), "TOP SECRET");

        _files = new ServiceBookFiles(Path.Combine(_dir, "user"), _root);
        _liveClient = new HttpClient(_live);
        _packs = new ServiceBookPacks(_liveClient, _files);
        _server = new DocsServer(_root, _packs, new DocsBridge(_files, _packs, _host), () => _liveClient, LiveBase);
        await _server.StartAsync();
        _web = new HttpClient(new HttpClientHandler { UseCookies = true, CookieContainer = new CookieContainer() });
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _web.Dispose();
        _liveClient.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private int Port => _server.EntryUrl.Port;
    private string Token => _server.EntryUrl.Query.Split("t=")[1];
    private Uri At(string path) => new($"http://127.0.0.1:{Port}{path}");

    /// <summary>Loads the entry page, so the client has the cookie.</summary>
    private async Task SignInAsync() => (await _web.GetAsync(_server.EntryUrl)).EnsureSuccessStatusCode();

    private async Task<JsonObject> CallAsync(string method, params JsonNode?[] args)
    {
        var body = new JsonObject { ["id"] = 7, ["method"] = method, ["args"] = new JsonArray(args) };
        var res = await _web.PostAsync(At("/api/call"), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (JsonObject)JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
    }

    /// <summary>Sends a request exactly as written, with no tidying of the path.</summary>
    private async Task<(int Status, string Body)> RawGetAsync(string target)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, Port);
        await using var stream = tcp.GetStream();
        var request = $"GET {target} HTTP/1.1\r\nHost: 127.0.0.1:{Port}\r\nCookie: {_server.CookieName}={Token}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = await reader.ReadToEndAsync();
        var status = int.Parse(text.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
        return (status, text);
    }

    [Fact]
    public async Task Assets_ServedWithToken()
    {
        _server.EntryUrl.ToString().Should().StartWith($"http://127.0.0.1:{Port}/index.html?t=");
        var first = await _web.GetAsync(_server.EntryUrl);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        first.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
        var page = await first.Content.ReadAsStringAsync();
        page.Should().Contain("<script src=\"/__psascan/sbhost.js\"></script>", "sbhost.js has to run before ServiceBook's own scripts");
        page.IndexOf("sbhost.js", StringComparison.Ordinal).Should().BeLessThan(page.IndexOf("js/app.js", StringComparison.Ordinal));
        var cookie = string.Join(";", first.Headers.GetValues("Set-Cookie"));
        cookie.Should().Contain("HttpOnly").And.Contain("SameSite=Strict").And.Contain(_server.CookieName);

        // From then on the cookie is enough.
        var css = await _web.GetAsync(At("/app.css"));
        css.StatusCode.Should().Be(HttpStatusCode.OK);
        (await css.Content.ReadAsStringAsync()).Should().Be("body{color:red}");
        var shim = await _web.GetAsync(At("/__psascan/sbhost.js"));
        shim.StatusCode.Should().Be(HttpStatusCode.OK);
        (await shim.Content.ReadAsStringAsync()).Should().Contain("window.sbHost").And.Contain("EventSource");
    }

    [Fact]
    public async Task NoToken_Rejected403()
    {
        using var stranger = new HttpClient();
        (await stranger.GetAsync(At("/index.html"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await stranger.GetAsync(At("/index.html?t=wrong"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await stranger.GetAsync(At("/api/events"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // Another local web page posting to the API, without the token.
        var post = new HttpRequestMessage(HttpMethod.Post, At("/api/call"))
        {
            Content = new StringContent("{\"id\":1,\"method\":\"store:get\",\"args\":[\"garage\"]}", Encoding.UTF8, "application/json"),
        };
        post.Headers.Add("Origin", "http://evil.example");
        (await stranger.SendAsync(post)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ApiCall_ForeignOriginOrWrongShape_Rejected()
    {
        await SignInAsync();
        var foreign = new HttpRequestMessage(HttpMethod.Post, At("/api/call"))
        {
            Content = new StringContent("{\"id\":1,\"method\":\"app:info\",\"args\":[]}", Encoding.UTF8, "application/json"),
        };
        foreign.Headers.Add("Origin", "http://localhost:" + Port);
        (await _web.SendAsync(foreign)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var form = new StringContent("{\"id\":1,\"method\":\"app:info\",\"args\":[]}", Encoding.UTF8, "text/plain");
        (await _web.PostAsync(At("/api/call"), form)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        (await _web.GetAsync(At("/api/call"))).StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);

        var same = new HttpRequestMessage(HttpMethod.Post, At("/api/call"))
        {
            Content = new StringContent("{\"id\":1,\"method\":\"app:info\",\"args\":[]}", Encoding.UTF8, "application/json"),
        };
        same.Headers.Add("Origin", $"http://127.0.0.1:{Port}");
        (await _web.SendAsync(same)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("evil.example")]
    [InlineData("127.0.0.1")]
    public async Task WrongHost_Rejected(string host)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, _server.EntryUrl);
        req.Headers.Host = host == "127.0.0.1" ? host : $"{host}:{Port}";
        var res = await _web.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        res.Headers.Contains("Set-Cookie").Should().BeFalse();
        (await res.Content.ReadAsStringAsync()).Should().NotContain("sbhost.js");
    }

    [Theory]
    [InlineData("/../secret.txt")]
    [InlineData("/../../etc/passwd")]
    [InlineData("/%2e%2e/secret.txt")]
    [InlineData("/%2E%2E/%2E%2E/etc/passwd")]
    [InlineData("/js/..%2f..%2fsecret.txt")]
    [InlineData("/js/%2e%2e%2f%2e%2e%2fsecret.txt")]
    [InlineData("/..%5csecret.txt")]
    [InlineData("/data/ds-test/data/..%2f..%2f..%2f..%2fsecret.txt")]
    [InlineData("/data/ds-test/data/%2e%2e/%2e%2e/%2e%2e/secret.txt")]
    public async Task PathTraversal_404(string target)
    {
        var (status, body) = await RawGetAsync(target);
        status.Should().Be(404);
        body.Should().NotContain("TOP SECRET").And.NotContain("root:");
        _live.Requests.Should().BeEmpty("a path with .. in it must never be sent to the live site either");
    }

    [Fact]
    public async Task LibJs_SbSchemeRewritten()
    {
        await SignInAsync();
        var lib = await _web.GetStringAsync(At("/js/lib.js"));
        lib.Should().NotContain("sb://").And.Contain("`/data/${repo}/data/`");
    }

    [Fact]
    public async Task DataRoute_PrefersPack_ElseLiveFetch()
    {
        await SignInAsync();
        var pack = Path.Combine(_files.PacksDir, Repo);
        Directory.CreateDirectory(Path.Combine(pack, "docs"));
        File.WriteAllText(Path.Combine(pack, ".complete"), "10");
        File.WriteAllText(Path.Combine(pack, "docs", "A.json"), "{\"from\":\"pack\"}");
        _live.Respond = req => req.RequestUri!.AbsolutePath.EndsWith("missing.json", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"from\":\"live\"}") };

        var a = await _web.GetAsync(At($"/data/{Repo}/data/docs/A.json"));
        a.StatusCode.Should().Be(HttpStatusCode.OK);
        (await a.Content.ReadAsStringAsync()).Should().Be("{\"from\":\"pack\"}");
        a.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        _live.Requests.Should().BeEmpty();

        var b = await _web.GetAsync(At($"/data/{Repo}/data/docs/B%20C.json"));
        b.StatusCode.Should().Be(HttpStatusCode.OK);
        (await b.Content.ReadAsStringAsync()).Should().Be("{\"from\":\"live\"}");
        _live.Requests.Should().ContainSingle().Which.Should().Be($"{LiveBase}{Repo}/data/docs/B%20C.json");

        (await _web.GetAsync(At($"/data/{Repo}/data/docs/missing.json"))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // No pack and no internet (a fault clicked before any download): 503, which ServiceBook explains.
        _live.Respond = _ => throw new HttpRequestException("offline");
        (await _web.GetAsync(At("/data/ds-other/data/docs/X.json"))).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task ApiCall_StoreSetThenGet_RoundTrips()
    {
        await SignInAsync();
        var garage = new JsonArray(new JsonObject { ["vin"] = "VF7UA9HZC12345678", ["name"] = "Picasso" });
        var set = await CallAsync("store:set", "garage", garage);
        set["id"]!.GetValue<int>().Should().Be(7);
        set["result"]!.GetValue<bool>().Should().BeTrue();

        var get = await CallAsync("store:get", "garage");
        get["error"].Should().BeNull();
        get["result"]!.ToJsonString().Should().Be(garage.ToJsonString());
        File.Exists(Path.Combine(_files.UserDir, "garage.json")).Should().BeTrue();

        var info = await CallAsync("app:info");
        info["result"]!["version"]!.GetValue<string>().Should().Be("1.2.3 (inside PSA Scan)");
    }

    [Fact]
    public async Task ApiCall_UnknownMethod_ReturnsError()
    {
        await SignInAsync();
        var reply = await CallAsync("shell:run", "rm -rf /");
        reply["id"]!.GetValue<int>().Should().Be(7);
        reply["error"]!.GetValue<string>().Should().Contain("shell:run");
        reply.ContainsKey("result").Should().BeFalse();
    }

    [Fact]
    public async Task ApiCall_PrintAndPdf_AskThePageToPrintALightCopy()
    {
        await SignInAsync();
        var doc = new JsonObject { ["base"] = "/data/ds-test/data/", ["ldp"] = "1CH5", ["variant"] = "B0D=B0DAF", ["ref"] = "R1", ["title"] = "Brakes" };
        foreach (var method in new[] { "doc:print", "doc:pdf" })
        {
            var reply = await CallAsync(method, doc.DeepClone());
            var url = reply["result"]!["print"]!.GetValue<string>();
            url.Should().StartWith("/shared/renderer/doc.html?base=%2Fdata%2Fds-test%2Fdata%2F&ldp=1CH5&variant=B0D%3DB0DAF&ref=R1")
                .And.Contain("theme=light");
        }
        var foreign = new JsonObject { ["base"] = "https://evil.example/", ["ldp"] = "X", ["ref"] = "R" };
        (await CallAsync("doc:print", foreign))["error"].Should().NotBeNull();
    }

    [Fact]
    public async Task ApiCall_OpenExternal_OnlyHttps()
    {
        await SignInAsync();
        await CallAsync("open:external", "file:///etc/passwd");
        await CallAsync("open:external", "https://example.com/parts");
        _host.Opened.Should().ContainSingle().Which.Should().Be(new Uri("https://example.com/parts"));
    }

    [Fact]
    public async Task Events_NavigatePushesPsascanOpen()
    {
        await SignInAsync();
        using var res = await _web.GetAsync(At("/api/events"), HttpCompletionOption.ResponseHeadersRead);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        res.Content.Headers.ContentType!.MediaType.Should().Be("text/event-stream");
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync());
        (await reader.ReadLineAsync()).Should().StartWith(":"); // the server's hello: the stream is open

        _server.Navigate("VF7UA9HZC12345678", "brake pad");
        var lines = new List<string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var line = await reader.ReadLineAsync(cts.Token);
            if (line is null) break;
            if (line.Length == 0 && lines.Any(l => l.StartsWith("data:", StringComparison.Ordinal))) break;
            if (line.Length > 0 && !line.StartsWith(':')) lines.Add(line);
        }
        lines.Should().Contain("event: psascan:open");
        var data = JsonNode.Parse(lines.Single(l => l.StartsWith("data:", StringComparison.Ordinal))["data:".Length..])!;
        data["vin"]!.GetValue<string>().Should().Be("VF7UA9HZC12345678");
        data["search"]!.GetValue<string>().Should().Be("brake pad");
    }

    /// <summary>Reads the stream until an event named <paramref name="name"/> arrives; returns its data.</summary>
    private static async Task<JsonNode> NextEventAsync(StreamReader reader, string name)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        string? current = null;
        while (true)
        {
            var line = await reader.ReadLineAsync(cts.Token) ?? throw new EndOfStreamException();
            if (line.StartsWith("event: ", StringComparison.Ordinal)) current = line["event: ".Length..];
            else if (line.StartsWith("data: ", StringComparison.Ordinal) && current == name) return JsonNode.Parse(line["data: ".Length..])!;
            else if (line.Length == 0) current = null;
        }
    }

    [Fact]
    public async Task Events_PacksStateIsBroadcast()
    {
        await SignInAsync();
        using var res = await _web.GetAsync(At("/api/events"), HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync());
        (await reader.ReadLineAsync()).Should().StartWith(":");

        // A downloaded model appears, then the page deletes another: ServiceBook's packs:state event follows.
        var pack = Path.Combine(_files.PacksDir, Repo);
        Directory.CreateDirectory(pack);
        File.WriteAllText(Path.Combine(pack, ".complete"), "1234");
        (await CallAsync("packs:delete", "ds-none"))["error"].Should().BeNull();

        var state = await NextEventAsync(reader, "packs:state");
        state["installed"]![Repo]!.GetValue<long>().Should().Be(1234);
        state["jobs"].Should().BeOfType<JsonObject>();
    }

    [Fact]
    public async Task DataRoute_NeedsTokenAndIsSandboxed()
    {
        var pack = Path.Combine(_files.PacksDir, Repo);
        Directory.CreateDirectory(Path.Combine(pack, "docs"));
        File.WriteAllText(Path.Combine(pack, ".complete"), "10");
        File.WriteAllText(Path.Combine(pack, "docs", "A.json"), "{\"from\":\"pack\"}");
        File.WriteAllText(Path.Combine(pack, "docs", "evil.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");

        using var stranger = new HttpClient();
        var refused = await stranger.GetAsync(At($"/data/{Repo}/data/docs/A.json"));
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await refused.Content.ReadAsStringAsync()).Should().NotContain("pack");
        (await stranger.GetAsync(At("/data/ds-other/data/docs/X.json"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _live.Requests.Should().BeEmpty();

        await SignInAsync();
        var svg = await _web.GetAsync(At($"/data/{Repo}/data/docs/evil.svg"));
        svg.StatusCode.Should().Be(HttpStatusCode.OK);
        svg.Headers.GetValues("Content-Security-Policy").Should().ContainSingle().Which.Should().Be("sandbox");
        var css = await _web.GetAsync(At("/app.css"));
        css.Headers.Contains("Content-Security-Policy").Should().BeFalse("ServiceBook's own screens must still run");
    }

    [Fact]
    public async Task UnreadableFile_Answers500WithoutDetails()
    {
        if (OperatingSystem.IsWindows()) return; // file modes are a Unix thing
        var file = Path.Combine(_root, "locked.css");
        File.WriteAllText(file, "x");
        File.SetUnixFileMode(file, UnixFileMode.None);
        try
        {
            try
            {
                File.ReadAllBytes(file);
                return; // running as root: the file can't be made unreadable, nothing to test
            }
            catch (UnauthorizedAccessException) { }

            await SignInAsync();
            var res = await _web.GetAsync(At("/locked.css"));
            res.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
            var body = await res.Content.ReadAsStringAsync();
            body.Should().NotBeEmpty().And.NotContain(_dir).And.NotContain("locked.css");
        }
        finally
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public async Task Dispose_FreesPort()
    {
        var port = Port;
        await SignInAsync();
        // An open event stream must not keep the server alive.
        using var events = await _web.GetAsync(At("/api/events"), HttpCompletionOption.ResponseHeadersRead);
        await _server.DisposeAsync();

        var probe = new TcpListener(IPAddress.Loopback, port);
        probe.Start();
        probe.Stop();
        using var after = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        await FluentActions.Awaiting(() => after.GetAsync(At("/index.html"))).Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public void ServiceBookFiles_UserFolderPerOs()
    {
        ServiceBookFiles.UserDirFor(OSPlatform.Windows, "/home/alan", @"C:\Users\alan\AppData\Roaming")
            .Should().Be(Path.Combine(@"C:\Users\alan\AppData\Roaming", "ServiceBook"));
        // On Linux .NET's ApplicationData is $XDG_CONFIG_HOME, or ~/.config without it.
        ServiceBookFiles.UserDirFor(OSPlatform.Linux, "/home/alan", "/home/alan/.config")
            .Should().Be(Path.Combine("/home/alan/.config", "ServiceBook"));
        ServiceBookFiles.UserDirFor(OSPlatform.Linux, "/home/alan", "/xdg")
            .Should().Be(Path.Combine("/xdg", "ServiceBook"));
        ServiceBookFiles.UserDirFor(OSPlatform.OSX, "/Users/alan", "/ignored")
            .Should().Be(Path.Combine("/Users/alan", "Library", "Application Support", "ServiceBook"));
        var files = new ServiceBookFiles("/u/ServiceBook", "/app/servicebook");
        files.PacksDir.Should().Be(Path.Combine("/u/ServiceBook", "packs"));
    }

    private sealed class FakeLive : HttpMessageHandler
    {
        public List<string> Requests { get; } = new();
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(Respond(request));
        }
    }

    private sealed class FakeHost : IDocsHost
    {
        public List<Uri> Opened { get; } = new();
        public Task<string?> SaveFileAsync(string suggestedName, string filter, byte[] content) => Task.FromResult<string?>(null);
        public Task<byte[]?> OpenFileAsync(string filter) => Task.FromResult<byte[]?>(null);
        public void OpenExternal(Uri url) => Opened.Add(url);
    }
}
