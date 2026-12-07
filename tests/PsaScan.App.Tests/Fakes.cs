using PsaScan.Presentation;

namespace PsaScan.App.Tests;

internal sealed class NullFileSaver : IFileSaver
{
    public Task<bool> SaveTextAsync(string suggestedFileName, string content) => Task.FromResult(false);
}

internal static class TestShell
{
    public static string DataRoot => Path.Combine(AppContext.BaseDirectory, "data");

    public static ShellViewModel Build() => CompositionRoot.Build(
        DataRoot,
        new NullFileSaver(),
        _ => Task.FromResult(false),
        action => action(),
        () => Array.Empty<string>());
}
