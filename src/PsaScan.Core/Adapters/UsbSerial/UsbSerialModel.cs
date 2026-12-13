namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>What stops a plugged-in USB-serial adapter from being used, if anything.</summary>
public enum AdapterProblem { Ok, NoDriver, NoPermission, GrabbedByBrltty, ClashingDriver, Unknown }

/// <summary>Maker of the USB-serial chip inside the adapter.</summary>
public enum ChipFamily { Wch, Ftdi, Prolific, SiliconLabs }

/// <summary>
/// A known USB-serial chip found plugged in. <paramref name="VidPid"/> is upper-case hex "VVVV:PPPP".
/// <paramref name="Detail"/>: Linux group to join, clashing macOS driver path, or Windows status text.
/// </summary>
public sealed record DetectedAdapter(
    ChipFamily Family, string ChipName, string VidPid, string? PortName, AdapterProblem Problem, string? Detail);

/// <summary>Adapters found, or an empty list and the reason the check couldn't run.</summary>
public sealed record ProbeResult(IReadOnlyList<DetectedAdapter> Adapters, string? Error)
{
    internal static ProbeResult Failed(string reason) => new(Array.Empty<DetectedAdapter>(), reason);
}

/// <summary>Looks for known USB-serial adapters and their problems. Never throws.</summary>
public interface IUsbProbe
{
    Task<ProbeResult> ProbeAsync(CancellationToken ct);
}
