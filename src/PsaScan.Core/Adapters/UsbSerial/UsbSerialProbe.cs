namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>Picks the USB-serial probe for the operating system we're running on.</summary>
public static class UsbSerialProbe
{
    /// <summary>Every external command a probe runs gets this long before it is killed.</summary>
    public static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(5);

    public static IUsbProbe ForCurrentOs(ICommandRunner r, IFileSystemView fs)
    {
        if (OperatingSystem.IsWindows()) return new WindowsUsbProbe(r);
        if (OperatingSystem.IsMacOS()) return new MacUsbProbe(r, fs);
        if (OperatingSystem.IsLinux()) return new LinuxUsbProbe(r, fs);
        return new UnsupportedProbe();
    }

    /// <summary>Why a command's output can't be used, or null when it ran.</summary>
    internal static string? FailureReason(string file, CommandResult r) =>
        r.NotFound ? $"{file} wasn't found"
        : r.TimedOut ? $"{file} timed out after {CommandTimeout.TotalSeconds:0} s"
        : null;

    /// <summary>Runs <paramref name="probe"/>, turning any exception into an error result.</summary>
    internal static async Task<ProbeResult> Guarded(Func<Task<ProbeResult>> probe)
    {
        try
        {
            return await probe().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ProbeResult.Failed("the check was cancelled");
        }
        catch (Exception ex)
        {
            return ProbeResult.Failed(ex.Message);
        }
    }

    private sealed class UnsupportedProbe : IUsbProbe
    {
        public Task<ProbeResult> ProbeAsync(CancellationToken ct) =>
            Task.FromResult(ProbeResult.Failed("adapter checks aren't supported on this system"));
    }
}
