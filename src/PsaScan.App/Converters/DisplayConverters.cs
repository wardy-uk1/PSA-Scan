using Avalonia.Data.Converters;
using PsaScan.Core.Database;
using PsaScan.Core.Logging;
using PsaScan.Presentation;

namespace PsaScan.App.Converters;

/// <summary>
/// Small display converters. Binding to an object (rather than a path through a property that
/// may be null) keeps the binding log clean when nothing is selected.
/// </summary>
public static class DisplayConverters
{
    public static readonly FuncValueConverter<VehicleProfile?, string> VehicleName =
        new(v => v?.Name ?? "No car selected");

    /// <summary>True when a collection is empty (for the "no serial ports" hint; kept out of the view-model).</summary>
    public static readonly FuncValueConverter<int, bool> IsZero = new(n => n == 0);

    /// <summary>Grey chip: the module has not answered (yet).</summary>
    public static readonly FuncValueConverter<string?, bool> IsQuietStatus =
        new(t => t is "No response" or "Waiting…");

    public static readonly AdapterKind[] AdapterKinds = { AdapterKind.Serial, AdapterKind.WiFi, AdapterKind.Simulator };

    public static readonly FuncValueConverter<AdapterKind, string> AdapterKindLabel = new(k => k switch
    {
        AdapterKind.Serial => "USB or Bluetooth (serial port)",
        AdapterKind.WiFi => "Wi-Fi",
        AdapterKind.Simulator => "Simulator (demo recording, no car needed)",
        _ => k.ToString(),
    });

    public static readonly FuncValueConverter<bool, string> CheckLabel = new(ok => ok ? "OK" : "FAIL");
    public static readonly FuncValueConverter<bool, string> ReportLabel =
        new(ok => ok ? "Result: passed" : "Result: problems found");

    /// <summary>Arrow shown in the log: → sent, ← answer, ! error, i note.</summary>
    public static readonly FuncValueConverter<TrafficDirection, string> DirectionGlyph = new(d => d switch
    {
        TrafficDirection.Request => "→",
        TrafficDirection.Response => "←",
        TrafficDirection.Error => "!",
        _ => "i",
    });

    public static readonly FuncValueConverter<TrafficDirection, bool> IsResponse = new(d => d == TrafficDirection.Response);
    public static readonly FuncValueConverter<TrafficDirection, bool> IsError = new(d => d == TrafficDirection.Error);
}
