namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>
/// Linux: walks <c>/sys/bus/usb/devices</c> for known chips and the tty the kernel made for each.
/// tty without read/write access → NoPermission (Detail = group to join); no tty while brltty is active → GrabbedByBrltty.
/// </summary>
public sealed class LinuxUsbProbe(ICommandRunner runner, IFileSystemView fs) : IUsbProbe
{
    internal const string UsbDevices = "/sys/bus/usb/devices";
    private const string BrlttyUnit = "brltty-udev.service";

    public Task<ProbeResult> ProbeAsync(CancellationToken ct) => UsbSerialProbe.Guarded(async () =>
    {
        if (!fs.DirectoryExists(UsbDevices)) return ProbeResult.Failed($"{UsbDevices} isn't readable");

        var adapters = new List<DetectedAdapter>();
        bool? brlttyActive = null;

        foreach (var device in fs.ListDirectory(UsbDevices))
        {
            ct.ThrowIfCancellationRequested();
            // Interface entries ("1-1:1.0") and root hubs without IDs are skipped.
            var vid = fs.ReadAllText($"{device}/idVendor")?.Trim();
            var pid = fs.ReadAllText($"{device}/idProduct")?.Trim();
            if (string.IsNullOrEmpty(vid) || string.IsNullOrEmpty(pid)) continue;
            if (!KnownChips.TryFind(vid, pid, out var chip)) continue;
            var vidPid = KnownChips.VidPid(vid, pid);

            var tty = FindTty(device);
            if (tty is not null)
            {
                var port = "/dev/" + tty;
                adapters.Add(fs.HasReadWriteAccess(port)
                    ? new DetectedAdapter(chip!.Family, chip.Name, vidPid, port, AdapterProblem.Ok, null)
                    : new DetectedAdapter(chip!.Family, chip.Name, vidPid, port, AdapterProblem.NoPermission, SerialGroup()));
                continue;
            }

            brlttyActive ??= await IsBrlttyActiveAsync(ct).ConfigureAwait(false);
            adapters.Add(new DetectedAdapter(chip!.Family, chip.Name, vidPid, null,
                brlttyActive == true ? AdapterProblem.GrabbedByBrltty : AdapterProblem.Unknown,
                brlttyActive == true ? BrlttyUnit : null));
        }

        return new ProbeResult(adapters, null);
    });

    /// <summary>
    /// Finds "ttyUSB0" under an interface folder: either directly (<c>1-1:1.0/ttyUSB0</c>, usb-serial
    /// drivers) or inside a "tty" folder (<c>1-1:1.0/tty/ttyACM0</c>).
    /// </summary>
    private string? FindTty(string device)
    {
        foreach (var child in fs.ListDirectory(device))
        {
            var name = Path.GetFileName(child);
            if (!name.Contains(':') || !fs.DirectoryExists(child)) continue;
            foreach (var entry in fs.ListDirectory(child))
            {
                var entryName = Path.GetFileName(entry);
                if (entryName == "tty" && fs.DirectoryExists(entry))
                {
                    var inner = fs.ListDirectory(entry).Select(Path.GetFileName)
                        .FirstOrDefault(n => n!.StartsWith("tty", StringComparison.Ordinal));
                    if (inner is not null) return inner;
                }
                else if (entryName.StartsWith("tty", StringComparison.Ordinal))
                {
                    return entryName;
                }
            }
        }
        return null;
    }

    /// <summary>"dialout" (Debian, Ubuntu, Fedora) when that group exists, else "uucp" (Arch).</summary>
    private string SerialGroup()
    {
        var groups = fs.ReadAllText("/etc/group") ?? "";
        return groups.Split('\n').Any(l => l.StartsWith("dialout:", StringComparison.Ordinal)) ? "dialout" : "uucp";
    }

    private async Task<bool> IsBrlttyActiveAsync(CancellationToken ct)
    {
        if (fs.FileExists($"/run/systemd/units/invocation:{BrlttyUnit}")) return true;
        var r = await runner.RunAsync("systemctl", $"is-active {BrlttyUnit}", UsbSerialProbe.CommandTimeout, ct)
            .ConfigureAwait(false);
        // systemctl missing or slow just means we can't tell: not an error for the whole check.
        return !r.NotFound && !r.TimedOut && r.StdOut.Trim() == "active";
    }
}
