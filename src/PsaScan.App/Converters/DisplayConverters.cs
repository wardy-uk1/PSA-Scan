using Avalonia.Data.Converters;
using PsaScan.Core.Database;

namespace PsaScan.App.Converters;

/// <summary>
/// Small display converters. Binding to an object (rather than a path through a property that
/// may be null) keeps the binding log clean when nothing is selected.
/// </summary>
public static class DisplayConverters
{
    public static readonly FuncValueConverter<VehicleProfile?, string> VehicleName =
        new(v => v?.Name ?? "No car selected");
}
