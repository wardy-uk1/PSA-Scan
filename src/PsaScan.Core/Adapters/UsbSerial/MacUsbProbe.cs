using System.Globalization;
using System.Text.RegularExpressions;

namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>
/// macOS: reads <c>ioreg -p IOUSB -l -w0</c> for known chips and looks for their <c>/dev/cu.*</c> port.
/// A WCH chip with no port while WCH's old driver is installed → ClashingDriver (Detail = its path).
/// </summary>
public sealed partial class MacUsbProbe(ICommandRunner runner, IFileSystemView fs) : IUsbProbe
{
    private const string Ioreg = "ioreg";
    internal const string IoregArgs = "-p IOUSB -l -w0";

    private static readonly string[] PortPrefixes = ["cu.usbserial", "cu.wchusbserial", "cu.SLAB_USBtoUART"];
    private static readonly string[] ClashingPaths =
        ["/Library/Extensions/usbserial.kext", "/Library/Extensions/CH34xVCPDriver.kext"];
    private const string DriverExtensions = "/Library/DriverExtensions";

    [GeneratedRegex(@"^[\s|]*\+-o ")]
    private static partial Regex BlockStartRegex();

    [GeneratedRegex(@"""(idVendor|idProduct)""\s*=\s*(0x[0-9A-Fa-f]+|\d+)")]
    private static partial Regex IdRegex();

    public Task<ProbeResult> ProbeAsync(CancellationToken ct) => UsbSerialProbe.Guarded(async () =>
    {
        var r = await runner.RunAsync(Ioreg, IoregArgs, UsbSerialProbe.CommandTimeout, ct).ConfigureAwait(false);
        if (UsbSerialProbe.FailureReason(Ioreg, r) is { } reason) return ProbeResult.Failed(reason);
        if (r.ExitCode != 0) return ProbeResult.Failed($"{Ioreg} failed (exit code {r.ExitCode})");

        var chips = ParseDevices(r.StdOut);
        if (chips.Count == 0) return new ProbeResult(Array.Empty<DetectedAdapter>(), null);

        // ioreg doesn't name the port, so ports are handed out in order; a chip left without one has a problem.
        var ports = new Queue<string>(ListPorts());
        var adapters = new List<DetectedAdapter>();
        foreach (var (chip, vidPid) in chips)
        {
            if (ports.TryDequeue(out var port))
            {
                adapters.Add(new DetectedAdapter(chip.Family, chip.Name, vidPid, port, AdapterProblem.Ok, null));
                continue;
            }
            var clash = chip.Family == ChipFamily.Wch ? FindClashingDriver() : null;
            adapters.Add(new DetectedAdapter(chip.Family, chip.Name, vidPid, null,
                clash is null ? AdapterProblem.Unknown : AdapterProblem.ClashingDriver, clash));
        }
        return new ProbeResult(adapters, null);
    });

    private static List<(KnownChip Chip, string VidPid)> ParseDevices(string text)
    {
        var found = new List<(KnownChip, string)>();
        int? vid = null, pid = null;

        void Flush()
        {
            if (vid is { } v && pid is { } p)
            {
                var vHex = v.ToString("X4", CultureInfo.InvariantCulture);
                var pHex = p.ToString("X4", CultureInfo.InvariantCulture);
                if (KnownChips.TryFind(vHex, pHex, out var chip)) found.Add((chip!, KnownChips.VidPid(vHex, pHex)));
            }
            vid = pid = null;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (BlockStartRegex().IsMatch(line)) { Flush(); continue; }
            var m = IdRegex().Match(line);
            if (!m.Success) continue;
            var number = ParseNumber(m.Groups[2].Value);
            if (m.Groups[1].Value == "idVendor") vid = number; else pid = number;
        }
        Flush();
        return found;
    }

    private static int ParseNumber(string s) =>
        s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.Parse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : int.Parse(s, CultureInfo.InvariantCulture);

    private IEnumerable<string> ListPorts()
    {
        if (!fs.DirectoryExists("/dev")) return [];
        return fs.ListDirectory("/dev")
            .Where(p => PortPrefixes.Any(prefix => Path.GetFileName(p).StartsWith(prefix, StringComparison.Ordinal)))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();
    }

    private string? FindClashingDriver()
    {
        foreach (var path in ClashingPaths)
            if (fs.DirectoryExists(path) || fs.FileExists(path)) return path;

        if (!fs.DirectoryExists(DriverExtensions)) return null;
        return fs.ListDirectory(DriverExtensions)
            .FirstOrDefault(p => Path.GetFileName(p).StartsWith("cn.wch.", StringComparison.Ordinal));
    }
}
