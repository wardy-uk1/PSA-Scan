using Avalonia.Controls;

namespace PsaScan.App.Docs;

/// <summary>
/// The built-in Docs viewer: the system web view (<see cref="NativeDocsWebView"/>), or a fake in tests.
/// </summary>
public interface IDocsWebView
{
    /// <summary>The control to put on the page.</summary>
    Control Control { get; }

    /// <summary>Raised when a page load finishes: true if it worked.</summary>
    event EventHandler<bool>? LoadFinished;

    /// <summary>Raised when the page tries to go anywhere other than the address given to <see cref="Load"/>'s
    /// server (a web link, or a new window). The view has already stopped it; PSA Scan decides whether to open it in the browser.</summary>
    event EventHandler<Uri>? ExternalLinkRequested;

    /// <summary>Loads this page. Only pages from the same server stay in the view.</summary>
    void Load(Uri url);
}
