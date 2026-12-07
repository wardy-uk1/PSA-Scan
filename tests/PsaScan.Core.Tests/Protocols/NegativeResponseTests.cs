using PsaScan.Core.Protocols;

namespace PsaScan.Core.Tests.Protocols;

public class NegativeResponseTests
{
    [Fact]
    public void ThrowIfNegative_MapsMeaning()
    {
        var ex = Assert.Throws<NegativeResponseException>(() =>
            NegativeResponse.ThrowIfNegative(new byte[] { 0x7F, 0x19, 0x11 }, 0x19));
        Assert.Equal(0x19, ex.Service);
        Assert.Equal(0x11, ex.Code);
        Assert.Equal("Service not supported", ex.Meaning);
        Assert.Equal("Module rejected request 0x19: Service not supported (0x11)", ex.Message);
    }

    [Fact]
    public void UnknownCode_ShowsRawHex() =>
        Assert.Equal("Unknown (0xAB)", new NegativeResponseException(0x19, 0xAB).Meaning);

    [Theory]
    [InlineData(0x10, "General reject")]
    [InlineData(0x12, "Sub-function not supported")]
    [InlineData(0x13, "Wrong length")]
    [InlineData(0x22, "Conditions not correct")]
    [InlineData(0x31, "Out of range")]
    [InlineData(0x33, "Security access denied")]
    [InlineData(0x7E, "Not supported in this session")]
    [InlineData(0x7F, "Not supported in this session")]
    public void Meanings(byte code, string expected) =>
        Assert.Equal(expected, new NegativeResponseException(0x19, code).Meaning);

    [Fact]
    public void ThrowIfNegative_WrongService_Throws() =>
        Assert.Throws<UnexpectedResponseException>(() =>
            NegativeResponse.ThrowIfNegative(new byte[] { 0x62, 0xF1, 0x90 }, 0x19));

    [Fact]
    public void ThrowIfNegative_Empty_Throws() =>
        Assert.Throws<UnexpectedResponseException>(() =>
            NegativeResponse.ThrowIfNegative(Array.Empty<byte>(), 0x19));

    [Fact]
    public void ThrowIfNegative_Truncated7F_Throws() =>
        Assert.Throws<UnexpectedResponseException>(() =>
            NegativeResponse.ThrowIfNegative(new byte[] { 0x7F, 0x19 }, 0x19));

    [Fact]
    public void ThrowIfNegative_Positive_DoesNotThrow() =>
        NegativeResponse.ThrowIfNegative(new byte[] { 0x59, 0x02, 0xFF }, 0x19);
}
