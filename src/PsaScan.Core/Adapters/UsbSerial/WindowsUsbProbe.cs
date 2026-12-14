using System.Text.RegularExpressions;

namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>
/// Windows: reads <c>pnputil /enum-devices</c> output for serial ports and for devices with a problem.
/// A known chip in Ports with "(COMn)" → Ok; a known chip with a problem or outside Ports → NoDriver.
/// <para>
/// pnputil's labels are localised (e.g. German "Klassenname: Anschlüsse (COM &amp; LPT)"), so nothing here depends on
/// label text: a device from the <c>/class Ports</c> query is a port by definition, the COM name is any value carrying
/// "(COMn)", and a problem code is recognised by its value ("28 (0x1C) [CM_PROB_...]").
/// </para>
/// </summary>
public sealed partial class WindowsUsbProbe(ICommandRunner runner) : IUsbProbe
{
    private const string Pnputil = "pnputil";
    internal const string PortsArgs = "/enum-devices /connected /class Ports";
    internal const string ProblemArgs = "/enum-devices /connected /problem";

    // USB\VID_1A86&PID_7523\... or FTDIBUS\VID_0403+PID_6001+A50285BIA\0000
    [GeneratedRegex(@"VID_([0-9A-F]{4})[&+]PID_([0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex VidPidRegex();

    [GeneratedRegex(@"\((COM\d+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex ComRegex();

    // "Label:   value" with any amount of spacing.
    [GeneratedRegex(@"^\s*([^:]+?)\s*:\s*(.*?)\s*$")]
    private static partial Regex FieldRegex();

    // Problem code value, whatever the label's language: "28 (0x1C) [CM_PROB_FAILED_INSTALL]" or "28 (0x1C)".
    [GeneratedRegex(@"^\d+\s*\(0x[0-9A-F]+\)", RegexOptions.IgnoreCase)]
    private static partial Regex ProblemCodeRegex();

    public Task<ProbeResult> ProbeAsync(CancellationToken ct) => UsbSerialProbe.Guarded(async () =>
    {
        var ports = await runner.RunAsync(Pnputil, PortsArgs, UsbSerialProbe.CommandTimeout, ct).ConfigureAwait(false);
        if (UsbSerialProbe.FailureReason(Pnputil, ports) is { } reason) return ProbeResult.Failed(reason);

        var problems = await runner.RunAsync(Pnputil, ProblemArgs, UsbSerialProbe.CommandTimeout, ct).ConfigureAwait(false);
        if (UsbSerialProbe.FailureReason(Pnputil, problems) is { } reason2) return ProbeResult.Failed(reason2);

        // pnputil exits non-zero (e.g. 259) with "No devices were found" when a query matches nothing, so the
        // exit code alone never fails the check. Only when both queries failed and printed nothing at all
        // is there nothing to go on.
        if (ports.ExitCode != 0 && problems.ExitCode != 0
            && string.IsNullOrWhiteSpace(ports.StdOut) && string.IsNullOrWhiteSpace(problems.StdOut))
            return ProbeResult.Failed($"{Pnputil} failed (exit code {ports.ExitCode})");

        // Same device can appear in both lists (a port with a problem): the problem listing wins.
        var byInstance = new Dictionary<string, DetectedAdapter>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in ParseDevices(ports.StdOut)) Add(byInstance, d, fromPortsList: true, fromProblemList: false);
        foreach (var d in ParseDevices(problems.StdOut)) Add(byInstance, d, fromPortsList: false, fromProblemList: true);
        return new ProbeResult(byInstance.Values.ToList(), null);
    });

    private static void Add(Dictionary<string, DetectedAdapter> found, Device d, bool fromPortsList, bool fromProblemList)
    {
        var m = VidPidRegex().Match(d.InstanceId);
        if (!m.Success || !KnownChips.TryFind(m.Groups[1].Value, m.Groups[2].Value, out var chip)) return;

        var vidPid = KnownChips.VidPid(m.Groups[1].Value, m.Groups[2].Value);
        var com = ComRegex().Match(d.Description);
        // Came from the /class Ports query → a port, whatever language the "Class Name" label is in.
        var isPort = fromPortsList || string.Equals(d.ClassName, "Ports", StringComparison.OrdinalIgnoreCase);
        var hasProblem = fromProblemList || d.ProblemCode is not null;

        DetectedAdapter adapter = !hasProblem && isPort && com.Success
            ? new(chip!.Family, chip.Name, vidPid, com.Groups[1].Value.ToUpperInvariant(), AdapterProblem.Ok, d.Status)
            : !hasProblem && isPort
                ? new(chip!.Family, chip.Name, vidPid, null, AdapterProblem.Unknown, d.Status)
                : new(chip!.Family, chip.Name, vidPid, null, AdapterProblem.NoDriver, StatusText(d));

        found[d.InstanceId] = adapter;
    }

    private static string? StatusText(Device d) =>
        d.ProblemCode is { } code ? $"{d.Status ?? "Problem"} – code {code}" : d.Status;

    private sealed record Device(string InstanceId, string Description, string? ClassName, string? Status, string? ProblemCode);

    /// <summary>
    /// Splits pnputil output into device blocks. A block starts at the line holding a device instance ID
    /// (recognised by its VID_/PID_ value, so localised labels still work) and ends at the next one.
    /// </summary>
    private static List<Device> ParseDevices(string text)
    {
        var devices = new List<Device>();
        Dictionary<string, string>? fields = null;
        string? instance = null;

        void Flush()
        {
            if (instance is null || fields is null) return;
            fields.TryGetValue("device description", out var desc);
            fields.TryGetValue("class name", out var cls);
            fields.TryGetValue("status", out var status);
            fields.TryGetValue("problem code", out var problem);
            // Localised problem-code label: fall back to a value shaped like "28 (0x1C) [...]".
            problem ??= fields.Values.FirstOrDefault(v => ProblemCodeRegex().IsMatch(v));
            // Localised description label: fall back to any value carrying "(COMn)".
            desc ??= fields.Values.FirstOrDefault(v => ComRegex().IsMatch(v)) ?? "";
            devices.Add(new Device(instance, desc, cls, status, string.IsNullOrWhiteSpace(problem) ? null : problem));
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var f = FieldRegex().Match(line);
            if (!f.Success) continue;
            var label = f.Groups[1].Value.Trim().ToLowerInvariant();
            var value = f.Groups[2].Value.Trim();

            if (label == "instance id" || (VidPidRegex().IsMatch(value) && value.Contains('\\')))
            {
                Flush();
                instance = value;
                fields = new Dictionary<string, string>();
                continue;
            }
            if (fields is not null) fields.TryAdd(label, value);
        }
        Flush();
        return devices;
    }
}
