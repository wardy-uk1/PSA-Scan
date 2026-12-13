namespace PsaScan.Core.Adapters.UsbSerial;

public sealed record KnownChip(ChipFamily Family, string Name);

/// <summary>USB vendor/product IDs of common USB-serial chips used in OBD adapters.</summary>
public static class KnownChips
{
    private static readonly Dictionary<string, KnownChip> ById = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1A86:7523"] = new(ChipFamily.Wch, "CH340/CH341"),
        ["1A86:5523"] = new(ChipFamily.Wch, "CH340/CH341"),
        ["1A86:7522"] = new(ChipFamily.Wch, "CH340/CH341"),
        ["0403:6001"] = new(ChipFamily.Ftdi, "FTDI"),
        ["0403:6015"] = new(ChipFamily.Ftdi, "FTDI"),
        ["067B:2303"] = new(ChipFamily.Prolific, "Prolific PL2303"),
        ["10C4:EA60"] = new(ChipFamily.SiliconLabs, "Silicon Labs CP210x"),
    };

    /// <summary>Formats IDs as "VVVV:PPPP" upper-case hex.</summary>
    public static string VidPid(string vid, string pid) =>
        $"{vid.Trim().ToUpperInvariant()}:{pid.Trim().ToUpperInvariant()}";

    public static bool TryFind(string vid, string pid, out KnownChip? chip) =>
        ById.TryGetValue(VidPid(vid, pid), out chip);
}
