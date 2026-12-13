using System.ComponentModel;
using System.Diagnostics;

namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>Starts a program with admin rights (the OS's own prompt) and waits for it to finish.</summary>
public interface IElevatedLauncher
{
    /// <summary>Returns the program's exit code. Throws <see cref="OperationCanceledException"/> when the
    /// user declines the admin prompt (or <paramref name="ct"/> is cancelled while waiting).</summary>
    Task<int> RunElevatedAndWaitAsync(string exePath, CancellationToken ct);
}

/// <summary>
/// Windows: ShellExecute with the "runas" verb, which shows the normal UAC prompt. No command-line switches
/// are passed: WCH's installer has no documented silent mode, so it shows its own window and the user
/// clicks INSTALL there. Only called after the user clicked "Install driver".
/// </summary>
public sealed class ShellRunasLauncher : IElevatedLauncher
{
    private const int ErrorCancelled = 1223; // ERROR_CANCELLED: the user said No at the UAC prompt.

    public async Task<int> RunElevatedAndWaitAsync(string exePath, CancellationToken ct)
    {
        var info = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
        };

        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            throw new OperationCanceledException("The admin prompt was declined.", e);
        }

        if (process is null) throw new InvalidOperationException("The installer didn't start.");

        using (process)
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return process.ExitCode;
        }
    }
}
