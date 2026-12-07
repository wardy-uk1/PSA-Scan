using PsaScan.Core.Transport.Elm327;

namespace PsaScan.Core.Tests.Transport;

public class ElmResponseParserTests
{
    [Theory]
    [InlineData("59 02 FF 01 23 45 09\r\r", "59 02 FF 01 23 45 09")]
    [InlineData("SEARCHING...\r59 02 ff\r", "59 02 FF")]
    [InlineData("BUS INIT: OK\r59 02 ff\r", "59 02 FF")]
    [InlineData("59 02 FF\r\n", "59 02 FF")]
    [InlineData("5902FF", "59 02 FF")]
    [InlineData("014\r0: 49 02 01 56 46 37\r1: 41 42 43 44 45 46 47\r2: 48 31 32 33 34 35 36\r",
        "49 02 01 56 46 37 41 42 43 44 45 46 47 48 31 32 33 34 35 36")]
    [InlineData("7F 19 78\r00A\r0: 59 02 FF 01 23 45\r1: 09 01 02 03\r",
        "59 02 FF 01 23 45 09 01 02 03")]
    [InlineData("7F 19 78\r7F 19 78\r00A\r0: 59 02 FF 01 23 45\r1: 09 01 02 03\r",
        "59 02 FF 01 23 45 09 01 02 03")]
    public void Parse_Data(string raw, string expectedHex)
    {
        var reply = Assert.IsType<ElmData>(ElmResponseParser.Parse(raw));
        Assert.Equal(Convert.FromHexString(expectedHex.Replace(" ", "")), reply.Payload);
    }

    [Theory]
    [InlineData("7F 14 78\r54\r", "54")]
    [InlineData("7F 14 78\r", "7F 14 78")]
    [InlineData("7F 14 78\r7F 14 78\r", "7F 14 78")]
    [InlineData("59 02 FF\r59 02 AA 01\r", "59 02 AA 01")]
    public void Parse_SeparateLines_AreSeparateMessages(string raw, string expectedHex)
    {
        var reply = Assert.IsType<ElmData>(ElmResponseParser.Parse(raw));
        Assert.Equal(Convert.FromHexString(expectedHex.Replace(" ", "")), reply.Payload);
    }

    [Fact]
    public void Parse_MultiFrame_TruncatesToLength()
    {
        var reply = Assert.IsType<ElmData>(ElmResponseParser.Parse("004\r0: 62 F1 90 41\r1: 00 00 00 00\r"));
        Assert.Equal(new byte[] { 0x62, 0xF1, 0x90, 0x41 }, reply.Payload);
    }

    [Theory]
    [InlineData("01F\r0: 59 02 FF 01 23 45\r1: 09 01 23 46 09 01 23\r2: 47 09 01 23 48 09 01\r3: 23 49 09 01 23 4A 09\r", 27, 31)]
    [InlineData("008\r0: 62 F1 90 41 42 43\r", 6, 8)]
    public void Parse_MultiFrame_ShortReply_IsAnError(string raw, int got, int declared)
    {
        var reply = Assert.IsType<ElmError>(ElmResponseParser.Parse(raw));
        Assert.Equal($"Incomplete multi-frame reply: got {got} of {declared} bytes", reply.Text);
    }

    [Theory]
    [InlineData("NO DATA\r")]
    [InlineData("\rno data\r\r")]
    public void Parse_NoData(string raw) => Assert.IsType<ElmNoData>(ElmResponseParser.Parse(raw));

    [Theory]
    [InlineData("?\r")]
    [InlineData("CAN ERROR\r")]
    [InlineData("BUS INIT: ...ERROR\r")]
    [InlineData("BUFFER FULL\r")]
    [InlineData("STOPPED\r")]
    [InlineData("UNABLE TO CONNECT\r")]
    public void Parse_Error(string raw) => Assert.IsType<ElmError>(ElmResponseParser.Parse(raw));

    [Theory]
    [InlineData("HELLO WORLD\r")]
    [InlineData("59 0\r")]
    [InlineData("")]
    [InlineData("\r\r")]
    [InlineData("0: \r1: zz\r")]
    public void Parse_Garbage_NeverThrows_ReturnsUnreadable(string raw)
    {
        var reply = Assert.IsType<ElmError>(ElmResponseParser.Parse(raw));
        Assert.StartsWith("Unreadable reply", reply.Text);
    }
}
