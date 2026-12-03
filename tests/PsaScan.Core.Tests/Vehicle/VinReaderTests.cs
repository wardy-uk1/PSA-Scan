using System.Text;
using PsaScan.Core.Logging;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Simulator;
using PsaScan.Core.Vehicle;

namespace PsaScan.Core.Tests.Vehicle;

public class VinReaderTests
{
    private const string Vin = "VF7NC9HD8EY123456";

    private static TrafficEntry E(TrafficDirection d, ushort id, params byte[] data) =>
        new(DateTimeOffset.UnixEpoch, d, id, data, null);

    private static async Task<SimulatorChannel> ChannelReplying(byte[]? reply)
    {
        var log = new TrafficLog();
        if (reply != null)
        {
            log.Add(E(TrafficDirection.Request, 0x7E0, 0x09, 0x02));
            log.Add(E(TrafficDirection.Response, 0x7E8, reply));
        }
        var ch = new SimulatorChannel(log);
        await ch.OpenAsync(CancellationToken.None);
        return ch;
    }

    private static byte[] Positive(string vin, params byte[] extra) =>
        new byte[] { 0x49, 0x02, 0x01 }.Concat(Encoding.ASCII.GetBytes(vin)).Concat(extra).ToArray();

    [Fact]
    public async Task Read_ReturnsVin()
    {
        await using var ch = await ChannelReplying(Positive(Vin));
        Assert.Equal(Vin, await VinReader.ReadAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Read_IgnoresTrailingBytes()
    {
        await using var ch = await ChannelReplying(Positive(Vin, 0x00, 0x00));
        Assert.Equal(Vin, await VinReader.ReadAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Read_NoResponse_ReturnsNull()
    {
        await using var ch = await ChannelReplying(null);
        Assert.Null(await VinReader.ReadAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Read_NegativeResponse_ReturnsNull()
    {
        await using var ch = await ChannelReplying(new byte[] { 0x7F, 0x09, 0x11 });
        Assert.Null(await VinReader.ReadAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Read_ReplyTooShort_ReturnsNull()
    {
        await using var ch = await ChannelReplying(Positive(Vin[..16]));
        Assert.Null(await VinReader.ReadAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Read_WrongHeader_ReturnsNull()
    {
        var reply = Positive(Vin);
        reply[2] = 0x02;
        await using var ch = await ChannelReplying(reply);
        Assert.Null(await VinReader.ReadAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Read_InvalidVinContent_ReturnsNull()
    {
        await using var ch = await ChannelReplying(Positive("VF7NC9HD8EY12345O"));
        Assert.Null(await VinReader.ReadAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Read_AdapterDisconnected_Propagates()
    {
        await using var ch = new ThrowingChannel(new AdapterDisconnectedException("unplugged"));
        await Assert.ThrowsAsync<AdapterDisconnectedException>(() => VinReader.ReadAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Read_Cancelled_Propagates()
    {
        await using var ch = await ChannelReplying(Positive(Vin));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VinReader.ReadAsync(ch, cts.Token));
    }

    [Fact]
    public void IsValid_AcceptsGoodVin() => Assert.True(VinReader.IsValid(Vin));

    [Fact]
    public void IsValid_RejectsLetterO() => Assert.False(VinReader.IsValid("VF7NC9HD8EY12345O"));

    [Theory]
    [InlineData("VF7NC9HD8EY12345I")]
    [InlineData("VF7NC9HD8EY12345Q")]
    [InlineData("vf7nc9hd8ey123456")]
    [InlineData("VF7NC9HD8EY12345-")]
    [InlineData(" VF7NC9HD8EY12345")]
    [InlineData("")]
    public void IsValid_RejectsBadChars(string vin) => Assert.False(VinReader.IsValid(vin));

    [Fact]
    public void IsValid_RejectsShort() => Assert.False(VinReader.IsValid("VF7NC9HD8EY12345"));

    [Fact]
    public void IsValid_RejectsLong() => Assert.False(VinReader.IsValid("VF7NC9HD8EY1234567"));

    [Fact]
    public void IsValid_RejectsNull() => Assert.False(VinReader.IsValid(null!));

    private sealed class ThrowingChannel : IDiagnosticChannel
    {
        private readonly Exception _ex;
        public ThrowingChannel(Exception ex) => _ex = ex;
        public string Description => "Throwing";
        public bool IsOpen => true;
        public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct) =>
            throw _ex;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
