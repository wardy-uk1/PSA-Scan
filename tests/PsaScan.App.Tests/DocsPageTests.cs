using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PsaScan.App.Docs;
using PsaScan.App.Views;
using PsaScan.Presentation;
using static PsaScan.App.Tests.PageTestHelpers;

namespace PsaScan.App.Tests;

/// <summary>
/// The Docs page on the headless platform. There is no real web engine here, so the embedded viewer is
/// a <see cref="FakeWebView"/> (or the factory returns null, as on a PC without one) and the Docs server
/// is a <see cref="FakeDocsServer"/>, except where the test is about the real server's port.
/// </summary>
public class DocsPageTests
{
    private const string FallbackText = "Docs open in your web browser";

    // ---- Fakes ----

    internal sealed class FakeDocsServer : IDocsServer
    {
        public int Starts { get; private set; }
        public bool Disposed { get; private set; }
        public List<(string? Vin, string? Search)> Navigations { get; } = new();
        public Uri EntryUrl { get; } = new("http://127.0.0.1:5555/index.html?t=test-token");
        public Task StartAsync() { Starts++; return Task.CompletedTask; }
        public void Navigate(string? vin, string? search) => Navigations.Add((vin, search));
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    internal sealed class RecordingHost : IDocsHost
    {
        public List<Uri> Opened { get; } = new();
        public Task<string?> SaveFileAsync(string suggestedName, string filter, byte[] content) => Task.FromResult<string?>(null);
        public Task<byte[]?> OpenFileAsync(string filter) => Task.FromResult<byte[]?>(null);
        public void OpenExternal(Uri url) => Opened.Add(url);
    }

    /// <summary>Stands in for the system web view: records what it was asked to load; the test says how loading went.</summary>
    internal sealed class FakeWebView : IDocsWebView
    {
        public Control Control { get; } = new Border { Name = "FakeWeb" };
        public List<Uri> Loads { get; } = new();
        public event EventHandler<bool>? LoadFinished;
        public event EventHandler<Uri>? ExternalLinkRequested;
        public void Load(Uri url) => Loads.Add(url);
        public void Finish(bool success) => LoadFinished?.Invoke(this, success);
        public void ClickLink(Uri url) => ExternalLinkRequested?.Invoke(this, url);
    }

    private sealed record Rig(ShellViewModel Shell, MainWindow Window, FakeDocsServer Server, RecordingHost Host, DocsSession Session);

    private static Rig Build(Func<IDocsWebView?> webView, string page = "Vehicle", TimeSpan? firstLoadTimeout = null)
    {
        var shell = TestShell.Build();
        var server = new FakeDocsServer();
        var host = new RecordingHost();
        var session = new DocsSession(() => server, host, webView) { FirstLoadTimeout = firstLoadTimeout ?? TimeSpan.FromMinutes(5) };
        var window = new MainWindow(shell, session);
        window.Show();
        Go(window, shell, page);
        return new Rig(shell, window, server, host, session);
    }

    private static async Task PumpUntilAsync(Func<bool> done, int ms = 3000)
    {
        for (var waited = 0; waited < ms && !done(); waited += 10)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static TextBlock FallbackTitle(Window w) => Find<TextBlock>(w, "FallbackTitle");
    private static Button OpenInBrowser(Window w) => Find<Button>(w, "OpenInBrowser");

    // ---- Browser fallback (Review Focus 3) ----

    [AvaloniaFact]
    public async Task Docs_NoWebView_ShowsBrowserFallback()
    {
        var rig = Build(() => null, "Docs");
        await PumpUntilAsync(() => rig.Host.Opened.Count > 0);

        var title = FallbackTitle(rig.Window);
        title.Text.Should().Be(FallbackText);
        title.IsEffectivelyVisible.Should().BeTrue();
        var button = OpenInBrowser(rig.Window);
        button.Content.Should().Be("Open in browser");
        button.IsEffectivelyVisible.Should().BeTrue();
        button.IsEnabled.Should().BeTrue();
        rig.Host.Opened.Should().Equal(rig.Server.EntryUrl);

        // Coming back to the page doesn't open another tab.
        Go(rig.Window, rig.Shell, "Faults");
        Go(rig.Window, rig.Shell, "Docs");
        await PumpUntilAsync(() => false, 100);
        rig.Host.Opened.Should().HaveCount(1);
        rig.Server.Starts.Should().Be(1);

        // The button opens it again on request.
        FaultsPageTests.Click(rig.Window, OpenInBrowser(rig.Window));
        rig.Host.Opened.Should().Equal(rig.Server.EntryUrl, rig.Server.EntryUrl);
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task Docs_WebViewFactoryThrows_FallsBackToBrowser()
    {
        var rig = Build(() => throw new DllNotFoundException("libwebkit2gtk-4.1.so.0"), "Docs");
        await PumpUntilAsync(() => rig.Host.Opened.Count > 0);

        FallbackTitle(rig.Window).IsEffectivelyVisible.Should().BeTrue();
        rig.Host.Opened.Should().Equal(rig.Server.EntryUrl);
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task Docs_WebViewLoadFails_FallsBackToBrowser()
    {
        var web = new FakeWebView();
        var rig = Build(() => web, "Docs");
        await PumpUntilAsync(() => web.Loads.Count > 0);
        web.Loads.Should().Equal(rig.Server.EntryUrl);

        web.Finish(false);
        await PumpUntilAsync(() => rig.Host.Opened.Count > 0);

        FallbackTitle(rig.Window).IsEffectivelyVisible.Should().BeTrue();
        rig.Window.GetVisualDescendants().Should().NotContain(web.Control, "the broken viewer is taken off the page");
        rig.Host.Opened.Should().Equal(rig.Server.EntryUrl);
        OpenInBrowser(rig.Window).IsEffectivelyVisible.Should().BeTrue();
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task Docs_WebViewNeverLoads_FallsBackAfterTimeout()
    {
        // e.g. Linux without WebKitGTK: the system web view just stays blank.
        var web = new FakeWebView();
        var rig = Build(() => web, "Docs", firstLoadTimeout: TimeSpan.FromMilliseconds(150));
        await PumpUntilAsync(() => rig.Host.Opened.Count > 0);

        FallbackTitle(rig.Window).IsEffectivelyVisible.Should().BeTrue();
        rig.Host.Opened.Should().Equal(rig.Server.EntryUrl);

        // A late load after giving up changes nothing.
        web.Finish(true);
        Dispatcher.UIThread.RunJobs();
        FallbackTitle(rig.Window).IsEffectivelyVisible.Should().BeTrue();
        rig.Host.Opened.Should().HaveCount(1);
        rig.Window.Close();
    }

    // ---- Built-in viewer ----

    [AvaloniaFact]
    public async Task Docs_WebViewLoads_ShowsItInPage_AndBrowserButtonStillWorks()
    {
        var web = new FakeWebView();
        var rig = Build(() => web, "Docs");
        await PumpUntilAsync(() => web.Loads.Count > 0);
        web.Finish(true);
        Dispatcher.UIThread.RunJobs();

        web.Control.IsEffectivelyVisible.Should().BeTrue();
        FallbackTitle(rig.Window).IsEffectivelyVisible.Should().BeFalse();
        rig.Host.Opened.Should().BeEmpty();
        var button = OpenInBrowser(rig.Window);
        button.IsEffectivelyVisible.Should().BeTrue();

        FaultsPageTests.Click(rig.Window, button);
        rig.Host.Opened.Should().Equal(rig.Server.EntryUrl);

        // Web links in the documents open in the browser; anything else is ignored.
        web.ClickLink(new Uri("https://example.org/page"));
        web.ClickLink(new Uri("file:///etc/passwd"));
        rig.Host.Opened.Should().Equal(rig.Server.EntryUrl, new Uri("https://example.org/page"));
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task Docs_ServerStartedLazily_OnlyWhenPageShown()
    {
        var web = new FakeWebView();
        var rig = Build(() => web, "Vehicle");
        await PumpUntilAsync(() => false, 100);
        rig.Server.Starts.Should().Be(0);
        web.Loads.Should().BeEmpty();

        Go(rig.Window, rig.Shell, "Docs");
        await PumpUntilAsync(() => rig.Server.Starts > 0);
        rig.Server.Starts.Should().Be(1);
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task Docs_WhileLoading_ShowsLoadingText_NotTheViewer()
    {
        var web = new FakeWebView();
        var rig = Build(() => web, "Docs");
        await PumpUntilAsync(() => web.Loads.Count > 0);

        // The system web view draws over everything, so it stays out of sight (1 x 1) until the page has loaded.
        var status = Find<TextBlock>(Find<DocsPage>(rig.Window, "DocsView"), "StatusText");
        status.IsEffectivelyVisible.Should().BeTrue();
        status.Text.Should().Be("Loading Docs…");
        web.Control.Bounds.Width.Should().BeLessOrEqualTo(1);
        web.Control.Bounds.Height.Should().BeLessOrEqualTo(1);
        FallbackTitle(rig.Window).IsEffectivelyVisible.Should().BeFalse();

        web.Finish(true);
        Dispatcher.UIThread.RunJobs();
        status.IsEffectivelyVisible.Should().BeFalse();
        web.Control.Bounds.Width.Should().BeGreaterThan(100);
        web.Control.Bounds.Height.Should().BeGreaterThan(100);
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task Docs_LeavingPageBeforeTimeout_DoesNotOpenBrowser()
    {
        var web = new FakeWebView();
        var rig = Build(() => web, "Docs", firstLoadTimeout: TimeSpan.FromMilliseconds(200));
        await PumpUntilAsync(() => web.Loads.Count > 0);

        Go(rig.Window, rig.Shell, "Vehicle");
        await PumpUntilAsync(() => false, 600);
        rig.Host.Opened.Should().BeEmpty("the user left the Docs page; a browser tab popping up later would be a surprise");

        // Back on the page and still blank: the wait starts again, then Docs opens in the browser.
        Go(rig.Window, rig.Shell, "Docs");
        await PumpUntilAsync(() => rig.Host.Opened.Count > 0);
        rig.Host.Opened.Should().Equal(rig.Server.EntryUrl);
        FallbackTitle(rig.Window).IsEffectivelyVisible.Should().BeTrue();
        web.Loads.Should().HaveCount(1, "the page isn't loaded twice");
        rig.Window.Close();
    }

    [Fact]
    public void Session_FirstLoadTimeout_IsShortForALocalPage() =>
        new DocsSession(() => new FakeDocsServer(), new RecordingHost(), () => null).FirstLoadTimeout
            .Should().Be(TimeSpan.FromSeconds(10));

    // ---- Navigation ----

    [AvaloniaFact]
    public async Task Docs_RepairInfo_NavigatesServer()
    {
        var web = new FakeWebView();
        var rig = Build(() => web, "Faults");
        await FaultsPageTests.ScanAllAsync(rig.Shell);
        rig.Server.Starts.Should().Be(0);
        var engine = rig.Shell.Faults.Modules.Single(m => m.Name.Contains("Engine"));
        var row = FaultsPageTests.ExpandRow(rig.Window, engine);

        FaultsPageTests.Click(rig.Window, row.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RepairInfo"));
        await PumpUntilAsync(() => rig.Server.Navigations.Count > 0);

        rig.Server.Starts.Should().Be(1);
        // "particulate" -> "particle filter" comes from data/docs/search-rules.json (DocsSearchRules).
        rig.Server.Navigations.Last().Should().Be((rig.Shell.Connection.Vin, "particle filter"));

        // A second click once the server is running goes straight through.
        Go(rig.Window, rig.Shell, "Faults");
        var abs = rig.Shell.Faults.Modules.Single(m => m.Name.Contains("ABS"));
        var absRow = FaultsPageTests.ExpandRow(rig.Window, abs);
        FaultsPageTests.Click(rig.Window, absRow.GetVisualDescendants().OfType<Button>().First(b => b.Name == "RepairInfo"));
        rig.Server.Navigations.Last().Vin.Should().Be(rig.Shell.Connection.Vin);
        rig.Server.Navigations.Last().Search.Should().Be(rig.Shell.Docs.Lookup!.SearchText);
        rig.Server.Starts.Should().Be(1);
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task Docs_VinRead_AutoOpensCar()
    {
        var web = new FakeWebView();
        var rig = Build(() => web, "Docs");
        await PumpUntilAsync(() => rig.Server.Starts > 0);
        rig.Server.Navigations.Should().BeEmpty("no VIN has been read yet");

        await ConnectSimulatorAsync(rig.Shell);
        await PumpUntilAsync(() => rig.Server.Navigations.Count > 0);

        rig.Shell.Connection.Vin.Should().NotBeNullOrEmpty();
        rig.Server.Navigations.Should().Equal((rig.Shell.Connection.Vin, (string?)null));
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task Docs_VinReadBeforePageShown_OpensCarWhenServerStarts()
    {
        var web = new FakeWebView();
        var rig = Build(() => web, "Vehicle");
        await ConnectSimulatorAsync(rig.Shell);
        rig.Server.Starts.Should().Be(0, "reading the VIN alone doesn't start the server");

        Go(rig.Window, rig.Shell, "Docs");
        await PumpUntilAsync(() => rig.Server.Navigations.Count > 0);

        rig.Server.Navigations.Should().Equal((rig.Shell.Connection.Vin, (string?)null));
        rig.Window.Close();
    }

    // ---- Binding errors (cross-platform plan, Review Focus 1) ----

    [AvaloniaFact]
    public async Task Docs_NoBindingErrors()
    {
        var sink = new BindingErrorSink();
        var previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            var web = new FakeWebView();
            var rig = Build(() => web, "Docs");
            await PumpUntilAsync(() => web.Loads.Count > 0);
            web.Finish(true);

            // After a scan, with a fault looked up, and with the lookup cleared again.
            Go(rig.Window, rig.Shell, "Faults");
            await FaultsPageTests.ScanAllAsync(rig.Shell);
            var engine = rig.Shell.Faults.Modules.Single(m => m.Name.Contains("Engine"));
            FaultsPageTests.Click(rig.Window, FaultsPageTests.ExpandRow(rig.Window, engine)
                .GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RepairInfo"));
            Dispatcher.UIThread.RunJobs();

            var lookup = Find<TextBlock>(rig.Window, "LookupText");
            lookup.IsEffectivelyVisible.Should().BeTrue();
            lookup.Text.Should().Contain("P2463").And.Contain("particle filter");
            Find<TextBlock>(rig.Window, "Hint").Text.Should().Contain(rig.Shell.Connection.Vin!);

            FaultsPageTests.Click(rig.Window, Find<Button>(rig.Window, "ClearLookup"));
            lookup.IsEffectivelyVisible.Should().BeFalse();
            rig.Window.Close();
        }
        finally
        {
            Logger.Sink = previous;
        }
        sink.Errors.Should().BeEmpty();
    }

    // ---- Shutdown (Review Focus 5) ----

    [AvaloniaFact]
    public async Task Shutdown_StopsDocsServer()
    {
        await using var real = await RealServer.CreateAsync();
        var shell = TestShell.Build();
        var host = new RecordingHost();
        DocsServer? started = null;
        var session = new DocsSession(() => started = real.Create(host), host, () => null);
        var window = new MainWindow(shell, session);
        window.Show();
        Go(window, shell, "Docs");
        await PumpUntilAsync(() => host.Opened.Count > 0);
        started.Should().NotBeNull();
        var port = started!.EntryUrl.Port;
        (await PortOpenAsync(port)).Should().BeTrue();

        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        await PumpUntilAsync(() => closed, 6000);

        closed.Should().BeTrue();
        (await PortOpenAsync(port)).Should().BeFalse("closing PSA Scan stops the Docs server and frees its port");
    }

    [AvaloniaFact]
    public async Task Shutdown_BeforeDocsUsed_NeverStartsServer()
    {
        var rig = Build(() => null, "Vehicle");
        var closed = false;
        rig.Window.Closed += (_, _) => closed = true;
        rig.Window.Close();
        await PumpUntilAsync(() => closed, 6000);

        closed.Should().BeTrue();
        rig.Server.Starts.Should().Be(0);
    }

    [Fact]
    public async Task Session_DisposeStopsStartedServer_AndStartFailureCanBeRetried()
    {
        var attempts = 0;
        var server = new FakeDocsServer();
        var session = new DocsSession(() => ++attempts == 1 ? throw new IOException("busy") : server, new RecordingHost(), () => null);

        await FluentActions.Awaiting(session.StartAsync).Should().ThrowAsync<IOException>();
        session.Server.Should().BeNull();
        (await session.StartAsync()).Should().BeSameAs(server);
        (await session.StartAsync()).Should().BeSameAs(server);
        server.Starts.Should().Be(1);

        await session.DisposeAsync();
        server.Disposed.Should().BeTrue();
        await FluentActions.Awaiting(session.StartAsync).Should().ThrowAsync<ObjectDisposedException>();
    }

    private static async Task<bool> PortOpenAsync(int port)
    {
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(IPAddress.Loopback, port);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>A real <see cref="DocsServer"/> over a tiny ServiceBook folder in temp.</summary>
    private sealed class RealServer : IAsyncDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "psascan-docspage-" + Guid.NewGuid().ToString("N"));
        private readonly HttpClient _http = new();
        private readonly List<DocsServer> _servers = new();

        public static Task<RealServer> CreateAsync()
        {
            var real = new RealServer();
            Directory.CreateDirectory(Path.Combine(real._dir, "servicebook"));
            File.WriteAllText(Path.Combine(real._dir, "servicebook", "index.html"), "<!doctype html><html><head></head><body></body></html>");
            return Task.FromResult(real);
        }

        public DocsServer Create(IDocsHost host)
        {
            var files = new ServiceBookFiles(Path.Combine(_dir, "user"), Path.Combine(_dir, "servicebook"));
            var packs = new ServiceBookPacks(_http, files);
            var server = new DocsServer(files.AppDir, packs, new DocsBridge(files, packs, host), () => _http, "http://live.test/");
            _servers.Add(server);
            return server;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var s in _servers) await s.DisposeAsync();
            _http.Dispose();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }
}
