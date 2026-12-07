using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
    private CancellationTokenSource? _loadWait;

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
    /// (and tries again if starting failed last time). If the viewer is still loading, the wait starts again.</summary>
    public async void Activate()
    {
        if (_web is not null && !_firstLoadDone && Session is { } loading)
        {
            StartLoadWait(_web, loading.FirstLoadTimeout);
            return;
        }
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

        if (session.TryCreateWebView() is { } web) ShowBuiltIn(web, server.EntryUrl, session.FirstLoadTimeout);
        else FallBackToBrowser();
    }

    /// <summary>Called by the main window when another page is shown: a viewer still loading gets no
    /// deadline while the user is elsewhere (so a browser tab doesn't pop up out of nowhere).</summary>
    public void Deactivate() => CancelLoadWait();

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        CancelLoadWait();
        base.OnDetachedFromVisualTree(e);
    }

    private void ShowBuiltIn(IDocsWebView web, Uri entry, TimeSpan timeout)
    {
        _web = web;
        web.LoadFinished += OnLoadFinished;
        web.ExternalLinkRequested += OnExternalLinkRequested;
        // On screen (some system web views only start then) but 1 x 1, so "Loading Docs…" isn't hidden under it.
        WebHost.Width = 1;
        WebHost.Height = 1;
        WebHost.HorizontalAlignment = HorizontalAlignment.Left;
        WebHost.VerticalAlignment = VerticalAlignment.Top;
        WebHost.Children.Add(web.Control);
        WebHost.IsVisible = true;
        ShowStatus("Loading Docs…");
        try
        {
            web.Load(entry);
        }
        catch (Exception)
        {
            FallBackToBrowser();
            return;
        }
        StartLoadWait(web, timeout);
    }

    private void StartLoadWait(IDocsWebView web, TimeSpan timeout)
    {
        CancelLoadWait();
        var wait = _loadWait = new CancellationTokenSource();
        _ = WaitForFirstLoadAsync(web, timeout, wait.Token);
    }

    private async Task WaitForFirstLoadAsync(IDocsWebView web, TimeSpan timeout, CancellationToken token)
    {
        try
        {
            await Task.Delay(timeout, token);
        }
        catch (OperationCanceledException)
        {
            return; // loaded, the user left the page, or PSA Scan is closing
        }
        if (!_firstLoadDone && ReferenceEquals(_web, web)) FallBackToBrowser(); // still blank: no working web engine
    }

    private void CancelLoadWait()
    {
        _loadWait?.Cancel();
        _loadWait?.Dispose();
        _loadWait = null;
    }

    private void ShowViewer()
    {
        WebHost.Width = double.NaN;
        WebHost.Height = double.NaN;
        WebHost.HorizontalAlignment = HorizontalAlignment.Stretch;
        WebHost.VerticalAlignment = VerticalAlignment.Stretch;
        Status.IsVisible = false;
    }

    private void OnLoadFinished(object? sender, bool success)
    {
        if (!ReferenceEquals(sender, _web) || _firstLoadDone) return;
        _firstLoadDone = true;
        CancelLoadWait();
        if (success) ShowViewer();
        else FallBackToBrowser();
    }

    private void OnExternalLinkRequested(object? sender, Uri url)
    {
        // Web links in the documents open in the browser; nothing else leaves PSA Scan.
        if (url.Scheme == Uri.UriSchemeHttps) Session?.Host.OpenExternal(url);
    }

    private void FallBackToBrowser()
    {
        CancelLoadWait();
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
