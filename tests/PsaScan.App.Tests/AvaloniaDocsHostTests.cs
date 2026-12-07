using PsaScan.App.Services;

namespace PsaScan.App.Tests;

public class AvaloniaDocsHostTests
{
    [Fact]
    public void Filter_DescriptionAndPattern_BecomeFileType()
    {
        var type = AvaloniaDocsHost.ParseFilter("ServiceBook backup|*.json");
        type.Name.Should().Be("ServiceBook backup");
        type.Patterns.Should().Equal("*.json");
    }

    [Fact]
    public void Filter_SeveralPatterns_AndNoDescription()
    {
        AvaloniaDocsHost.ParseFilter("Pictures|*.png;*.jpg").Patterns.Should().Equal("*.png", "*.jpg");
        var bare = AvaloniaDocsHost.ParseFilter("*.json");
        bare.Name.Should().Be("*.json");
        bare.Patterns.Should().Equal("*.json");
    }

    [Theory]
    [InlineData("https://citroen-documentation-modern-backup.github.io/", true)]
    [InlineData("http://127.0.0.1:41234/index.html?t=abc", true)]
    [InlineData("file:///home/me/.config/ServiceBook/packs", true)]
    [InlineData("http://example.com/", false)]
    [InlineData("http://localhost:41234/", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ftp://example.com/x", false)]
    public void OpenExternal_OnlyWebPagesThisServerAndFolders(string url, bool allowed) =>
        AvaloniaDocsHost.MayOpen(new Uri(url)).Should().Be(allowed);
}
