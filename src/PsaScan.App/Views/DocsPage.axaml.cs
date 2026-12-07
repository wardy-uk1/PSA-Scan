using Avalonia.Controls;
using PsaScan.App.Docs;
using PsaScan.Presentation;

namespace PsaScan.App.Views;

/// <summary>
/// Shows ServiceBook's screens from PSA Scan's private web server (<see cref="IDocsServer"/>). The first
/// time the page is shown it starts the server and loads the start page in the built-in viewer. Where
/// there's no viewer, or it doesn't show the page, Docs opens in the web browser instead (once), and the
/// page says so. "Open in browser" works either way.
/// </summary>
public partial class DocsPage : UserControl
{
    private DocsViewModel? _vm;
    private IDocsServer? _server;
    private IDocsWebView? _web;
    private bool _starting;
    private bool _firstLoadDone;
    private bool _browserOpened;

    public DocsPage()
    {
        InitializeComponent();
        OpenInBrowser.Click += (_, _) => OpenBrowser();
        FallbackLinuxText.IsVisible = OperatingSystem.IsLinux();
    }

    /// <summary>The app's Docs server, host and viewer factory. Without one (the designer) the page does nothing.</summary>
    public DocsSession? Session { get; set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.NavigationRequested -= OnNavigationRequested;
        _vm = DataContext as DocsViewModel;
        if (_vm is not null) _vm.NavigationRequested += OnNavigationRequested;
    }

    /// <summary>A VIN was read or a fault's Repair info was clicked. Before the server is running there's
    /// nothing to do: <see cref="DocsViewModel.LastNavigation"/> is sent when it starts.</summary>
    private void OnNavigationRequested(object? sender, DocsNavigation n) => _server?.Navigate(n.Vin, n.Search);

    /// <summary>Called by the main window each time the Docs page is shown: starts everything the first time
    /// (and tries again if starting failed last time).</summary>
    public async void Activate()
    {
        if (Session is not { } session || _starting || _server is not null) return;
        _starting = true;
        ShowStatus("Starting ServiceBook…");
        IDocsServer server;
        try
        {
            server = await session.StartAsync();
        }
        catch (ObjectDisposedException)
        {
            return; // PSA Scan is closing
        }
        catch (Exception ex)
        {
            ShowStatus($"ServiceBook couldn't start: {ex.Message}\n\nOpen this page again to try again.");
            return;
        }
        finally
        {
            _starting = false;
        }

        _server = server;
        OpenInBrowser.IsEnabled = true;
        if (_vm?.LastNavigation is { } n) server.Navigate(n.Vin, n.Search); // kept by the server until the page connects

        if (session.TryCreateWebView() is { } web) await ShowBuiltInAsync(web, server.EntryUrl, session.FirstLoadTimeout);
        else FallBackToBrowser();
    }

    private async Task ShowBuiltInAsync(IDocsWebView web, Uri entry, TimeSpan timeout)
    {
        _web = web;
        web.LoadFinished += OnLoadFinished;
        web.ExternalLinkRequested += OnExternalLinkRequested;
        // Visible while loading: some system web views only start once they're on screen.
        WebHost.Children.Add(web.Control);
        WebHost.IsVisible = true;
        try
        {
            web.Load(entry);
        }
        catch (Exception)
        {
            FallBackToBrowser();
            return;
        }

        await Task.Delay(timeout);
        if (!_firstLoadDone && ReferenceEquals(_web, web)) FallBackToBrowser(); // still blank: no working web engine
    }

    private void OnLoadFinished(object? sender, bool success)
    {
        if (!ReferenceEquals(sender, _web) || _firstLoadDone) return;
        _firstLoadDone = true;
        if (success) Status.IsVisible = false;
        else FallBackToBrowser();
    }

    private void OnExternalLinkRequested(object? sender, Uri url)
    {
        // Web links in the documents open in the browser; nothing else leaves PSA Scan.
        if (url.Scheme == Uri.UriSchemeHttps) Session?.Host.OpenExternal(url);
    }

    private void FallBackToBrowser()
    {
        if (_web is { } web)
        {
            _web = null;
            web.LoadFinished -= OnLoadFinished;
            web.ExternalLinkRequested -= OnExternalLinkRequested;
            WebHost.Children.Remove(web.Control);
        }
        WebHost.IsVisible = false;
        Status.IsVisible = false;
        Fallback.IsVisible = true;
        if (_browserOpened) return;
        _browserOpened = true;
        OpenBrowser();
    }

    private void OpenBrowser()
    {
        if (_server is { } server) Session?.Host.OpenExternal(server.EntryUrl);
    }

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
        Status.IsVisible = true;
    }
}
