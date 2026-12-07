using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using PsaScan.App.Docs;
using PsaScan.Presentation;

namespace PsaScan.App.Views;

/// <summary>
/// Hosts ServiceBook's screens (copied into the servicebook folder) in WebView2, with
/// sbhost.js and <see cref="DocsBridge"/> standing in for ServiceBook for Windows' Electron parts.
/// Started the first time the page is shown.
/// </summary>
public partial class DocsPage : UserControl
{
    private const string RuntimeUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";
    private static readonly HttpClient Http = CreateHttp();

    private DocsViewModel? _vm;
    private bool _starting;
    private bool _ready;
    private DocsNavigation? _pending;

    public DocsPage()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) await StartAsync();
        };
    }

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PSA-Scan");
        return http;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null) _vm.NavigationRequested -= OnNavigationRequested;
        _vm = e.NewValue as DocsViewModel;
        if (_vm is null) return;
        _vm.NavigationRequested += OnNavigationRequested;
        _pending = _vm.LastNavigation;
    }

    private async void OnNavigationRequested(object? sender, DocsNavigation n)
    {
        _pending = n;
        if (_ready) await ApplyPendingAsync();
    }

    private async Task StartAsync()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            if (!File.Exists(Path.Combine(ServiceBookFiles.AppDir, "index.html")))
                throw new FileNotFoundException("ServiceBook's files are missing from the servicebook folder next to PsaScan.exe. Reinstall PSA Scan, or unzip the whole portable download.");

            var options = new CoreWebView2EnvironmentOptions(language: "en-GB",
                customSchemeRegistrations: new List<CoreWebView2CustomSchemeRegistration> { SbScheme.Registration() });
            Directory.CreateDirectory(ServiceBookFiles.WebViewDataDir);
            var env = await CoreWebView2Environment.CreateAsync(null, ServiceBookFiles.WebViewDataDir, options);
            await Web.EnsureCoreWebView2Async(env);
            var core = Web.CoreWebView2;

            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
            var scheme = new SbScheme(Http);
            scheme.Attach(core);
            _ = new DocsBridge(core, scheme, Http); // kept alive by the events it listens to
            await core.AddScriptToExecuteOnDocumentCreatedAsync(ReadShim());

            // Only ServiceBook's own pages open here; web links go to the browser.
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith(SbScheme.Origin, StringComparison.OrdinalIgnoreCase)) return;
                e.Cancel = true;
                OpenExternal(e.Uri);
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                OpenExternal(e.Uri);
            };

            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnLoaded(object? s, CoreWebView2NavigationCompletedEventArgs e)
            {
                core.NavigationCompleted -= OnLoaded;
                loaded.TrySetResult(e.IsSuccess);
            }
            core.NavigationCompleted += OnLoaded;
            core.Navigate(SbScheme.Origin + "index.html");
            if (!await loaded.Task) throw new IOException("ServiceBook's start page didn't load.");

            Web.Visibility = Visibility.Visible;
            Problem.Visibility = Visibility.Collapsed;
            _ready = true;
            await ApplyPendingAsync();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowProblem("The Docs page needs Microsoft's WebView2 Runtime, which isn't installed on this PC. It's free and comes with most copies of Windows 10 and 11.", runtimeLink: true);
        }
        catch (Exception ex)
        {
            ShowProblem($"ServiceBook couldn't start: {ex.Message}", runtimeLink: false);
            _starting = false; // let the user try again by coming back to the page
        }
    }

    private static string ReadShim()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PsaScan.App.Docs.sbhost.js")
                           ?? throw new FileNotFoundException("sbhost.js is missing from PSA Scan.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private async Task ApplyPendingAsync()
    {
        if (_pending is not { } n || Web.CoreWebView2 is null) return;
        _pending = null;
        var vin = JsonSerializer.Serialize(n.Vin);
        var search = JsonSerializer.Serialize(n.Search);
        await Web.CoreWebView2.ExecuteScriptAsync($"window.psascan && window.psascan.open({vin}, {search});");
    }

    private void ShowProblem(string text, bool runtimeLink)
    {
        ProblemText.Text = text;
        ProblemLink.Visibility = runtimeLink ? Visibility.Visible : Visibility.Collapsed;
        Problem.Visibility = Visibility.Visible;
        Web.Visibility = Visibility.Hidden;
    }

    private void OnGetRuntime(object sender, RoutedEventArgs e) => OpenExternal(RuntimeUrl);

    private static void OpenExternal(string url)
    {
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
