namespace PsaScan.App.Docs;

/// <summary>
/// Everything the Docs page uses, made once for the app: the Docs server (started the first time it's
/// needed, stopped when PSA Scan closes), the desktop host and the built-in viewer's factory.
/// Used from the UI thread only.
/// </summary>
public sealed class DocsSession : IAsyncDisposable
{
    private readonly Func<IDocsServer> _createServer;
    private readonly Func<IDocsWebView?> _createWebView;
    private Task<IDocsServer>? _start;
    private bool _disposed;

    /// <param name="createServer">Makes the (not yet started) server. Called again after a failed start.</param>
    /// <param name="host">File dialogs and the browser.</param>
    /// <param name="createWebView">Makes the built-in viewer, or returns null (or throws) where there isn't one:
    /// the page then opens Docs in the browser.</param>
    public DocsSession(Func<IDocsServer> createServer, IDocsHost host, Func<IDocsWebView?> createWebView)
    {
        _createServer = createServer;
        Host = host;
        _createWebView = createWebView;
    }

    public IDocsHost Host { get; }

    /// <summary>How long the built-in viewer has to show the first page before Docs opens in the browser instead.</summary>
    public TimeSpan FirstLoadTimeout { get; init; } = TimeSpan.FromSeconds(10); // a page from this computer: seconds at most

    /// <summary>The running server, or null until <see cref="StartAsync"/> has finished.</summary>
    public IDocsServer? Server { get; private set; }

    /// <summary>Starts the server the first time; afterwards returns the same one. A failed start is tried again next time.</summary>
    public Task<IDocsServer> StartAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_start is null || _start.IsFaulted || _start.IsCanceled) _start = StartCoreAsync();
        return _start;
    }

    private async Task<IDocsServer> StartCoreAsync()
    {
        await Task.Yield(); // a factory that throws fails the task rather than the caller
        var server = _createServer();
        try
        {
            await server.StartAsync();
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }
        if (_disposed)
        {
            await server.DisposeAsync();
            throw new ObjectDisposedException(nameof(DocsSession));
        }
        return Server = server;
    }

    /// <summary>Makes the built-in viewer; null if there isn't one or making it failed.</summary>
    public IDocsWebView? TryCreateWebView()
    {
        try
        {
            return _createWebView();
        }
        catch (Exception)
        {
            return null; // e.g. the web engine's library is missing: Docs opens in the browser instead
        }
    }

    /// <summary>Stops the server (if it was started) and frees its port.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (_start is not null)
        {
            try
            {
                await _start;
            }
            catch (Exception)
            {
                // it never started, or StartCoreAsync has already stopped it
            }
        }
        if (Server is { } server)
        {
            Server = null;
            await server.DisposeAsync();
        }
    }
}
