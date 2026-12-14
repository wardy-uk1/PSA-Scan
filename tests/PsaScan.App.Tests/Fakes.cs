using PsaScan.Presentation;

namespace PsaScan.App.Tests;

internal sealed class NullFileSaver : IFileSaver
{
    public Task<bool> SaveTextAsync(string suggestedFileName, string content) => Task.FromResult(false);
}

internal static class TestShell
{
    public static string DataRoot => Path.Combine(AppContext.BaseDirectory, "data");

    /// <summary>Settings and recordings of the test runs: never the real user profile.</summary>
    public static string UserFolder { get; } =
        Path.Combine(Path.GetTempPath(), "psascan-apptests-" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static ShellViewModel Build(
        PsaScan.Core.Adapters.UsbSerial.IUsbProbe? usbProbe = null,
        PsaScan.Core.Adapters.UsbSerial.IDriverInstaller? installer = null,
        Func<string, Task>? copy = null,
        Action<Action>? dispatch = null) => CompositionRoot.Build(
        DataRoot,
        new NullFileSaver(),
        _ => Task.FromResult(false),
        dispatch ?? (action => action()),
        () => Array.Empty<string>(),
        userFolder: UserFolder,
        copyToClipboard: copy,
        usbProbe: usbProbe,
        driverInstaller: installer);
}
