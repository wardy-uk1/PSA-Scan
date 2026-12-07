using PsaScan.Core.Logging;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Simulator;

namespace PsaScan.Core.Tests.Transport;

public class SimulatorChannelTests
{
    private static TrafficEntry E(TrafficDirection d, ushort id, params byte[] data) =>
        new(DateTimeOffset.UnixEpoch, d, id, data, null);

    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task Simulator_ReplaysRecordedResponse()
    {
        var log = new TrafficLog();
        log.Add(E(TrafficDirection.Request, 0x752, 0x19, 0x02, 0x09));
        log.Add(E(TrafficDirection.Info, 0, 0x01));
        log.Add(E(TrafficDirection.Response, 0x652, 0x59, 0x02, 0xFF));
        await using var ch = new SimulatorChannel(log);
        await ch.OpenAsync(CancellationToken.None);

        var r1 = await ch.SendAsync(0x752, 0x652, new byte[] { 0x19, 0x02, 0x09 }, T, CancellationToken.None);
        var r2 = await ch.SendAsync(0x752, 0x652, new byte[] { 0x19, 0x02, 0x09 }, T, CancellationToken.None);

        Assert.Equal(new byte[] { 0x59, 0x02, 0xFF }, r1);
        Assert.Equal(r1, r2);
        Assert.Equal("Simulator", ch.Description);
    }

    [Fact]
    public async Task Simulator_UnknownRequest_ThrowsNoResponse()
    {
        var log = new TrafficLog();
        log.Add(E(TrafficDirection.Request, 0x752, 0x19, 0x02, 0x09));
        log.Add(E(TrafficDirection.Response, 0x652, 0x59, 0x02, 0xFF));
        await using var ch = new SimulatorChannel(log);
        await ch.OpenAsync(CancellationToken.None);

        await Assert.ThrowsAsync<NoResponseException>(() =>
            ch.SendAsync(0x752, 0x652, new byte[] { 0x22, 0xF1, 0x90 }, T, CancellationToken.None));
        await Assert.ThrowsAsync<NoResponseException>(() =>
            ch.SendAsync(0x753, 0x653, new byte[] { 0x19, 0x02, 0x09 }, T, CancellationToken.None));
    }

    [Fact]
    public async Task Simulator_RequestWithoutResponse_ThrowsNoResponse()
    {
        var log = new TrafficLog();
        log.Add(E(TrafficDirection.Request, 0x752, 0x10, 0x03));
        log.Add(E(TrafficDirection.Request, 0x752, 0x19, 0x02));
        log.Add(E(TrafficDirection.Response, 0x652, 0x59));
        await using var ch = new SimulatorChannel(log);
        await ch.OpenAsync(CancellationToken.None);

        await Assert.ThrowsAsync<NoResponseException>(() =>
            ch.SendAsync(0x752, 0x652, new byte[] { 0x10, 0x03 }, T, CancellationToken.None));
    }

    [Fact]
    public async Task Simulator_SendBeforeOpen_Throws()
    {
        await using var ch = new SimulatorChannel(new TrafficLog());
        Assert.False(ch.IsOpen);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ch.SendAsync(0x752, 0x652, new byte[] { 0x19 }, T, CancellationToken.None));
    }
}
