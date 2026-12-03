using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Elm327;
using PsaScan.Core.Vehicle;

namespace PsaScan.Core.Adapters;

/// <summary>One line of the adapter reliability report.</summary>
public sealed record ReliabilityCheck(string Name, bool Passed, string Detail);

/// <summary>The outcome of testing one connected adapter. <paramref name="TestedChannel"/> is the connection it was taken on.</summary>
public sealed record ReliabilityReport(bool Passed, IReadOnlyList<ReliabilityCheck> Checks, DateTimeOffset Time, Elm327Channel TestedChannel);

/// <summary>
/// Checks that a (possibly cheap clone) ELM327 adapter handles multi-frame replies and flow control reliably.
/// Only a passing report lets later features write to modules.
/// </summary>
public static class AdapterReliabilityTest
{
    private const int StabilityReads = 20;

    public static async Task<ReliabilityReport> RunAsync(Elm327Channel ch, CancellationToken ct)
    {
        var checks = new List<ReliabilityCheck>
        {
            await IdentifyAsync(ch, ct),
            await ExpectOkAsync(ch, "Flow-control commands", new[] { "ATFCSH 7E0", "ATFCSD 30 00 00", "ATFCSM1" }, ct),
            await ExpectOkAsync(ch, "Custom receive filter", new[] { "ATCRA 7E8" }, ct)
        };

        var (multi, vin) = await MultiFrameAsync(ch, ct);
        checks.Add(multi);
        checks.Add(await StabilityAsync(ch, vin, ct));

        return new ReliabilityReport(checks.All(c => c.Passed), checks, DateTimeOffset.UtcNow, ch);
    }

    private static async Task<ReliabilityCheck> IdentifyAsync(Elm327Channel ch, CancellationToken ct)
    {
        const string name = "Adapter identifies";
        try
        {
            var reply = await ch.SendCommandAsync("ATI", ct).ConfigureAwait(false);
            var line = reply.Split('\r', '\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
            var ok = reply.Contains("ELM327", StringComparison.OrdinalIgnoreCase) || reply.Contains("STN", StringComparison.OrdinalIgnoreCase);
            return new ReliabilityCheck(name, ok, ok ? line : $"ATI answered '{line}'");
        }
        catch (Exception ex) when (ex is NoResponseException or AdapterException)
        {
            return new ReliabilityCheck(name, false, ex.Message);
        }
    }

    private static async Task<ReliabilityCheck> ExpectOkAsync(Elm327Channel ch, string name, string[] commands, CancellationToken ct)
    {
        var failures = new List<string>();
        try
        {
            foreach (var cmd in commands)
            {
                var reply = await ch.SendCommandAsync(cmd, ct).ConfigureAwait(false);
                if (!reply.Contains("OK", StringComparison.OrdinalIgnoreCase))
                    failures.Add($"{cmd} answered '{reply}'");
            }
        }
        catch (Exception ex) when (ex is NoResponseException or AdapterException)
        {
            return new ReliabilityCheck(name, false, ex.Message);
        }
        return failures.Count == 0
            ? new ReliabilityCheck(name, true, "All accepted")
            : new ReliabilityCheck(name, false, string.Join("; ", failures));
    }

    private static async Task<(ReliabilityCheck, string?)> MultiFrameAsync(Elm327Channel ch, CancellationToken ct)
    {
        const string name = "Multi-frame reply";
        try
        {
            var vin = await VinReader.ReadAsync(ch, ct).ConfigureAwait(false);
            return vin is null
                ? (new ReliabilityCheck(name, false, "The VIN read returned no valid VIN"), null)
                : (new ReliabilityCheck(name, true, $"Read VIN {vin}"), vin);
        }
        catch (Exception ex) when (ex is NoResponseException or AdapterException)
        {
            return (new ReliabilityCheck(name, false, ex.Message), null);
        }
    }

    private static async Task<ReliabilityCheck> StabilityAsync(Elm327Channel ch, string? reference, CancellationToken ct)
    {
        const string name = "Repeat stability";
        if (reference is null)
            return new ReliabilityCheck(name, false, "Skipped: the multi-frame check gave no VIN to compare against");

        var bad = 0;
        for (var i = 0; i < StabilityReads; i++)
        {
            try
            {
                var vin = await VinReader.ReadAsync(ch, ct).ConfigureAwait(false);
                if (vin != reference) bad++;
            }
            catch (Exception ex) when (ex is NoResponseException or AdapterException)
            {
                bad++;
            }
        }
        return bad == 0
            ? new ReliabilityCheck(name, true, $"{StabilityReads} of {StabilityReads} reads matched")
            : new ReliabilityCheck(name, false, $"{bad} of {StabilityReads} reads failed or differed");
    }
}
