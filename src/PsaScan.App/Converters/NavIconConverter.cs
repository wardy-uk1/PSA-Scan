using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace PsaScan.App.Converters;

/// <summary>Picks the sidebar icon for a navigation title (simple 24×24 shapes; no icon font needed).</summary>
public sealed class NavIconConverter : IValueConverter
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["Vehicle"] = "M5,11 L7,6 H17 L19,11 H21 V17 H19 V19 H17 V17 H7 V19 H5 V17 H3 V11 Z M8.3,8 L7.4,11 H16.6 L15.7,8 Z",
        ["Faults"] = "M12,2 L23,21 H1 Z M11,9 V15 H13 V9 Z M11,17 V19 H13 V17 Z",
        ["Live data"] = "M3,3 H5 V19 H21 V21 H3 Z M7,15 L11,10 L14,13 L19,7 L20.4,8.4 L14,15.8 L11,12.8 L8.5,16.2 Z",
        ["Coding"] = "M8.6,16.6 L4,12 L8.6,7.4 L10,8.8 L6.8,12 L10,15.2 Z M15.4,16.6 L20,12 L15.4,7.4 L14,8.8 L17.2,12 L14,15.2 Z",
        ["Service"] = "M15,2 A6,6 0 0 0 9.4,10.2 L2.6,17 L7,21.4 L13.8,14.6 A6,6 0 0 0 22,9 L18.5,12.5 L15,12.5 L11.5,9 L11.5,5.5 Z",
        ["Docs"] = "M2,4 H9 A3,3 0 0 1 12,7 V21 A2,2 0 0 0 10,19 H2 Z M22,4 H15 A3,3 0 0 0 12,7 V21 A2,2 0 0 1 14,19 H22 Z M4,6 V17 H10 A4,4 0 0 1 11,17.2 V7 A1,1 0 0 0 10,6 Z M20,6 H14 A1,1 0 0 0 13,7 V17.2 A4,4 0 0 1 14,17 H20 Z",
        ["Log"] = "M3,5 H5 V7 H3 Z M7,5 H21 V7 H7 Z M3,11 H5 V13 H3 Z M7,11 H21 V13 H7 Z M3,17 H5 V19 H3 Z M7,17 H21 V19 H7 Z",
        ["Settings"] = "M11,2 H13 V6 H11 Z M11,18 H13 V22 H11 Z M2,11 H6 V13 H2 Z M18,11 H22 V13 H18 Z M12,6 A6,6 0 1 0 12,18 A6,6 0 1 0 12,6 Z M12,9 A3,3 0 1 1 12,15 A3,3 0 1 1 12,9 Z",
    };

    private static readonly Dictionary<string, Geometry> Cache = new();
    private static readonly Geometry Fallback = Geometry.Parse("M12,4 A8,8 0 1 0 12,20 A8,8 0 1 0 12,4 Z");

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string title || !Paths.TryGetValue(title, out var data)) return Fallback;
        if (!Cache.TryGetValue(title, out var geometry))
            Cache[title] = geometry = Geometry.Parse(data);
        return geometry;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
