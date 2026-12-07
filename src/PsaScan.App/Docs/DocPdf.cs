using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PsaScan.App.Docs;

/// <summary>
/// One document on its own, in light colours, as an A4 PDF: loaded into a WebView2 in a window
/// kept off-screen, like ServiceBook for Windows' renderPdf.
/// </summary>
public static class DocPdf
{
    private const string ReadyScript =
        "(function(){ if (document.querySelector('.sb-status')) return false;" +
        " return Array.prototype.every.call(document.images, function(i){ return i.complete; }); })()";

    public static async Task RenderAsync(CoreWebView2Environment env, SbScheme scheme, DocRequest o, string outputFile)
    {
        var query = string.Join("&", new[]
        {
            ("base", o.Base), ("ldp", o.Ldp), ("variant", o.Variant ?? ""), ("ref", o.Ref), ("theme", "light"), ("lang", "en_GB"),
        }.Select(p => $"{p.Item1}={Uri.EscapeDataString(p.Item2 ?? "")}"));

        var view = new WebView2();
        var window = new Window
        {
            Width = 900, Height = 1200, Left = -20000, Top = -20000,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Content = view,
        };
        window.Show();
        try
        {
            await view.EnsureCoreWebView2Async(env);
            scheme.Attach(view.CoreWebView2);
            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            view.CoreWebView2.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
            view.CoreWebView2.Navigate($"{SbScheme.Origin}shared/renderer/doc.html?{query}");
            if (!await loaded.Task) throw new IOException("The document page didn't load.");

            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (await view.CoreWebView2.ExecuteScriptAsync(ReadyScript) != "true")
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("The document took too long to load.");
                await Task.Delay(200);
            }

            var settings = env.CreatePrintSettings();
            settings.PageWidth = 8.27;   // A4, inches
            settings.PageHeight = 11.69;
            settings.ShouldPrintBackgrounds = true;
            if (!await view.CoreWebView2.PrintToPdfAsync(outputFile, settings))
                throw new IOException("The PDF couldn't be made.");
        }
        finally
        {
            window.Close();
            view.Dispose();
        }
    }
}

/// <summary>What ServiceBook passes to savePdf / printDoc.</summary>
public sealed record DocRequest(string Base, string Ldp, string? Variant, string Ref, string? Title);
