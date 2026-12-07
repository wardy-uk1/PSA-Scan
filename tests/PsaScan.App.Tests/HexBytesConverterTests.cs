using System.Globalization;
using PsaScan.App.Converters;

namespace PsaScan.App.Tests;

public class HexBytesConverterTests
{
    [Fact]
    public void Convert_ShowsSpacedUpperCaseHex()
    {
        new HexBytesConverter().Convert(new byte[] { 0x49, 0x02, 0x0A }, typeof(string), null, CultureInfo.InvariantCulture)
            .Should().Be("49 02 0A");
    }

    [Fact]
    public void Convert_NonBytes_GivesEmptyText()
    {
        new HexBytesConverter().Convert(null, typeof(string), null, CultureInfo.InvariantCulture).Should().Be(string.Empty);
    }
}
