using System.Globalization;
using Avalonia.Data.Converters;

namespace PsaScan.App.Converters;

/// <summary>Shows a byte array as spaced hex ("49 02 01"), the same way the saved log does.</summary>
public sealed class HexBytesConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is byte[] bytes
            ? string.Join(' ', bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)))
            : string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
