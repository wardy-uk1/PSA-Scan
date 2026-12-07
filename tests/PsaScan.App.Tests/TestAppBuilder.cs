using Avalonia;
using Avalonia.Headless;
using PsaScan.App;
using PsaScan.App.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace PsaScan.App.Tests;

/// <summary>Starts the real <see cref="App"/> (styles, theme, resources) on the headless platform.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
