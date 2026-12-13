using System.ComponentModel;
using System.Diagnostics;

namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>Result of running an external program. NotFound: the program isn't installed.</summary>
public sealed record CommandResult(int ExitCode, string StdOut, string StdErr, bool TimedOut, bool NotFound);

/// <summary>Runs an external program and captures its output.</summary>
public interface ICommandRunner
{
    Task<CommandResult> RunAsync(string file, string args, TimeSpan timeout, CancellationToken ct);
}

/// <summary>Runs real programs; kills them (and their children) when the timeout passes.</summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    public async Task<CommandResult> RunAsync(string file, string args, TimeSpan timeout, CancellationToken ct)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(file, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }
        };

        try
        {
            if (!process.Start()) return new CommandResult(-1, "", "", false, true);
        }
        catch (Win32Exception)
        {
            return new CommandResult(-1, "", "", false, true);
        }

        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            ct.ThrowIfCancellationRequested();
            return new CommandResult(-1, "", "", true, false);
        }

        return new CommandResult(process.ExitCode, await stdout.ConfigureAwait(false),
            await stderr.ConfigureAwait(false), false, false);
    }
}
