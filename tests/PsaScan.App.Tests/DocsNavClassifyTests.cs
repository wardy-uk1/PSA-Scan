using PsaScan.App.Docs;

namespace PsaScan.App.Tests;

/// <summary>The built-in Docs viewer's origin lock: which addresses stay in the view, go to the browser, or are blocked.</summary>
public class DocsNavClassifyTests
{
    private static readonly Uri Server = new("http://127.0.0.1:5555/");

    [Theory]
    // ServiceBook's own pages
    [InlineData("http://127.0.0.1:5555/index.html?t=abc", DocsNavDecision.StayInView)]
    [InlineData("http://127.0.0.1:5555/shared/renderer/doc.html?ldp=1&theme=light", DocsNavDecision.StayInView)]
    [InlineData("HTTP://127.0.0.1:5555/data/x/data/y.json", DocsNavDecision.StayInView)]
    // Other ports and hosts on this computer
    [InlineData("http://127.0.0.1:5556/index.html", DocsNavDecision.Block)]
    [InlineData("http://127.0.0.1/index.html", DocsNavDecision.Block)]
    [InlineData("http://localhost:5555/index.html", DocsNavDecision.Block)]
    [InlineData("http://127.0.0.2:5555/index.html", DocsNavDecision.Block)]
    [InlineData("https://127.0.0.1:5555/index.html", DocsNavDecision.OpenInBrowser)] // https: just a web page to the browser
    // The web
    [InlineData("https://citroen-documentation-modern-backup.github.io/", DocsNavDecision.OpenInBrowser)]
    [InlineData("https://EXAMPLE.org/Page", DocsNavDecision.OpenInBrowser)]
    [InlineData("http://example.org/", DocsNavDecision.Block)]
    // Other schemes
    [InlineData("data:text/html,<script>alert(1)</script>", DocsNavDecision.Block)]
    [InlineData("blob:http://127.0.0.1:5555/0d6c0c4e-1111-2222-3333-444455556666", DocsNavDecision.Block)]
    [InlineData("javascript:alert(1)", DocsNavDecision.Block)]
    [InlineData("file:///etc/passwd", DocsNavDecision.Block)]
    [InlineData("about:blank", DocsNavDecision.Block)]
    [InlineData("ftp://example.org/x", DocsNavDecision.Block)]
    // User-name tricks: the real host is after the @
    [InlineData("http://127.0.0.1:5555@evil.example/", DocsNavDecision.Block)]
    [InlineData("https://127.0.0.1:5555@evil.example/", DocsNavDecision.Block)]
    [InlineData("http://user:pass@127.0.0.1:5555/index.html", DocsNavDecision.Block)]
    public void Classify(string target, DocsNavDecision expected) =>
        NativeDocsWebView.Classify(Server, new Uri(target)).Should().Be(expected);

    [Fact]
    public void Classify_UppercaseHostInServerOrigin_StillSameServer() =>
        NativeDocsWebView.Classify(new Uri("http://LOCALHOST:7000/"), new Uri("http://localhost:7000/index.html"))
            .Should().Be(DocsNavDecision.StayInView);

    [Fact]
    public void Classify_RelativeTarget_Blocked() =>
        NativeDocsWebView.Classify(Server, new Uri("/index.html", UriKind.Relative)).Should().Be(DocsNavDecision.Block);
}
