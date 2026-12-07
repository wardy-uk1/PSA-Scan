using PsaScan.Core.Protocols;

namespace PsaScan.Core.Tests.Protocols;

public class DtcDecoderTests
{
    [Theory]
    [InlineData(0x01, 0x23, "P0123")]
    [InlineData(0xC1, 0x55, "U0155")]
    [InlineData(0x5A, 0x02, "C1A02")]
    [InlineData(0x80, 0x00, "B0000")]
    public void FormatCode(byte hi, byte lo, string expected) =>
        Assert.Equal(expected, DtcDecoder.FormatCode(hi, lo));

    [Fact]
    public void DecodeUds_TwoRecords()
    {
        var r = DtcDecoder.DecodeUds(new byte[] { 0x59, 0x02, 0xFF, 0x24, 0x63, 0x00, 0x09, 0x01, 0x23, 0x14, 0x08 });
        Assert.Equal(2, r.Count);
        Assert.Equal("P2463", r[0].Code);
        Assert.Equal((byte?)0x00, r[0].FailureType);
        Assert.True(r[0].IsCurrent);
        Assert.True(r[0].IsStored);
        Assert.False(r[0].IsPending);
        Assert.Equal("24 63 00 09", r[0].RawHex);
        Assert.Equal("P0123", r[1].Code);
        Assert.Equal((byte?)0x14, r[1].FailureType);
        Assert.True(r[1].IsStored);
        Assert.False(r[1].IsCurrent);
        Assert.False(r[1].IsPending);
    }

    [Fact]
    public void DecodeUds_PendingBit()
    {
        var r = DtcDecoder.DecodeUds(new byte[] { 0x59, 0x02, 0xFF, 0x01, 0x23, 0x00, 0x04 });
        Assert.True(r[0].IsPending);
        Assert.False(r[0].IsStored);
    }

    [Fact]
    public void DecodeUds_SkipsStatusZero()
    {
        var r = DtcDecoder.DecodeUds(new byte[] { 0x59, 0x02, 0xFF, 0x01, 0x23, 0x00, 0x00, 0x01, 0x24, 0x00, 0x08 });
        Assert.Single(r);
        Assert.Equal("P0124", r[0].Code);
    }

    [Fact]
    public void DecodeUds_NoRecords_Empty() =>
        Assert.Empty(DtcDecoder.DecodeUds(new byte[] { 0x59, 0x02, 0xFF }));

    [Theory]
    [InlineData(new byte[] { 0x59, 0x02 })]
    [InlineData(new byte[] { 0x59, 0x02, 0xFF, 0x01, 0x23, 0x00 })]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x7F, 0x19, 0x11 })]
    [InlineData(new byte[] { 0x59, 0x01, 0xFF })]
    public void DecodeUds_Malformed_Throws(byte[] data)
    {
        var ex = Assert.Throws<UnexpectedResponseException>(() => DtcDecoder.DecodeUds(data));
        Assert.Contains(Convert.ToHexString(data).Length == 0 ? "empty" : string.Join(" ", data.Select(b => b.ToString("X2"))), ex.Message);
    }

    [Fact]
    public void DecodeKwp_Records()
    {
        var r = DtcDecoder.DecodeKwp(new byte[] { 0x57, 0x02, 0x01, 0x23, 0x60, 0x11, 0x22, 0x20 });
        Assert.Equal(2, r.Count);
        Assert.Equal("P0123", r[0].Code);
        Assert.Null(r[0].FailureType);
        Assert.True(r[0].IsCurrent);
        Assert.True(r[0].IsStored);
        Assert.False(r[0].IsPending);
        Assert.Equal("01 23 60", r[0].RawHex);
        Assert.Equal("P1122", r[1].Code);
        Assert.False(r[1].IsCurrent);
        Assert.True(r[1].IsStored);
    }

    [Theory]
    [InlineData(new byte[] { 0x57 })]
    [InlineData(new byte[] { 0x57, 0x01, 0x01, 0x23 })]
    [InlineData(new byte[] { 0x57, 0x02, 0x01, 0x23, 0x60 })]
    [InlineData(new byte[] { 0x7F, 0x17, 0x11 })]
    [InlineData(new byte[] { 0x50, 0x00 })]
    public void DecodeKwp_Malformed_Throws(byte[] data)
    {
        var ex = Assert.Throws<UnexpectedResponseException>(() => DtcDecoder.DecodeKwp(data));
        Assert.Contains(string.Join(" ", data.Select(b => b.ToString("X2"))), ex.Message);
    }

    [Fact]
    public void DecodeKwp_NoRecords_Empty() =>
        Assert.Empty(DtcDecoder.DecodeKwp(new byte[] { 0x57, 0x00 }));
}
