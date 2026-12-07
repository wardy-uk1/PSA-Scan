using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform;

namespace PsaScan.App.Docs;

/// <summary>
/// The built-in Docs viewer: Avalonia's <see cref="NativeWebView"/> over the system's own web engine
/// (WebView2 on Windows, WKWebView on macOS, WebKitGTK or WPE WebKit on Linux).
/// </summary>
public sealed class NativeDocsWebView : IDocsWebView
{
    private readonly NativeWebView _view;
    private Uri? _origin;

    private NativeDocsWebView()
    {
        _view = new NativeWebView { Name = "Web" };
        _view.EnvironmentRequested += OnEnvironmentRequested;
        _view.NavigationStarted += OnNavigationStarted;
        _view.NavigationCompleted += (_, e) => LoadFinished?.Invoke(this, e.IsSuccess);
        _view.NewWindowRequested += OnNewWindowRequested;
    }

    public Control Control => _view;

    public event EventHandler<bool>? LoadFinished;

    public event EventHandler<Uri>? ExternalLinkRequested;

    public void Load(Uri url)
    {
        _origin = new Uri(url.GetLeftPart(UriPartial.Authority));
        _view.Source = url;
    }

    /// <summary>
    /// The viewer, or null where the system has no usable web engine (Linux without WebKitGTK or WPE
    /// WebKit, Windows without the WebView2 Runtime). Checked first because a missing engine otherwise
    /// just leaves a blank box.
    /// </summary>
    public static IDocsWebView? TryCreate() => IsAvailable() ? new NativeDocsWebView() : null;

    /// <summary>Whether this computer has a web engine the built-in viewer can use.</summary>
    public static bool IsAvailable()
    {
        if (OperatingSystem.IsWindows()) return Usable(WebViewAdapterType.WebView2);
        if (OperatingSystem.IsMacOS()) return Usable(WebViewAdapterType.WkWebView);
        if (OperatingSystem.IsLinux()) return Usable(WebViewAdapterType.WebKitGtk) || Usable(WebViewAdapterType.WpeWebKit);
        return false;
    }

    private static bool Usable(WebViewAdapterType type)
    {
        try
        {
            var info = WebViewAdapterInfo.GetAdapterInfo(type);
            return info.IsSupported && info.IsInstalled;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void OnEnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        e.EnableDevTools = Debugger.IsAttached;
        switch (e)
        {
            case WindowsWebView2EnvironmentRequestedEventArgs webView2:
                // WebView2 keeps its data beside the program by default, which is read-only when installed in Program Files.
                webView2.UserDataFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSA Scan", "WebView2");
                webView2.Language = "en-GB";
                break;
            case LinuxWpeWebViewEnvironmentRequestedEventArgs wpe:
                // WebKitGTK (libwebkit2gtk-4.1) is the one most Linux desktops already have.
                wpe.PreferWebKitGtkInstead = Usable(WebViewAdapterType.WebKitGtk);
                break;
        }
    }

    /// <summary>
    /// Where a page in the viewer may go. ServiceBook's own pages (same scheme, host and port as the Docs
    /// server) stay in the view; https pages elsewhere open in the browser; everything else is blocked
    /// (http elsewhere, other ports, data:, blob:, javascript:, file:, about:, and any address with a user name in it).
    /// </summary>
    public static DocsNavDecision Classify(Uri serverOrigin, Uri target)
    {
        if (!target.IsAbsoluteUri || !serverOrigin.IsAbsoluteUri) return DocsNavDecision.Block;
        // "http://127.0.0.1:5555@evil.example/" is evil.example; never pass such addresses on.
        if (target.UserInfo.Length > 0) return DocsNavDecision.Block;
        if (string.Equals(target.Scheme, serverOrigin.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(target.Host, serverOrigin.Host, StringComparison.OrdinalIgnoreCase)
            && target.Port == serverOrigin.Port
            && (target.Scheme == Uri.UriSchemeHttp || target.Scheme == Uri.UriSchemeHttps))
            return DocsNavDecision.StayInView;
        return target.Scheme == Uri.UriSchemeHttps ? DocsNavDecision.OpenInBrowser : DocsNavDecision.Block;
    }

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        if (e.Request is null || _origin is null) return; // nothing is loaded before Load sets the origin
        switch (Classify(_origin, e.Request))
        {
            case DocsNavDecision.StayInView:
                return;
            case DocsNavDecision.OpenInBrowser:
                e.Cancel = true;
                ExternalLinkRequested?.Invoke(this, e.Request);
                return;
            default:
                e.Cancel = true;
                return;
        }
    }

    private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true; // never a second window
        if (e.Request is null || _origin is null) return;
        switch (Classify(_origin, e.Request))
        {
            case DocsNavDecision.StayInView:
                _view.Source = e.Request; // ServiceBook's own page: show it here
                return;
            case DocsNavDecision.OpenInBrowser:
                ExternalLinkRequested?.Invoke(this, e.Request);
                return;
        }
    }
}

/// <summary>What the Docs viewer does with a navigation: see <see cref="NativeDocsWebView.Classify"/>.</summary>
public enum DocsNavDecision
{
    StayInView,
    OpenInBrowser,
    Block,
}
