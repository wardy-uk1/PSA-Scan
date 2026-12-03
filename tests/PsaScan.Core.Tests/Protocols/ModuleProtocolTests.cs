using PsaScan.Core.Logging;
using PsaScan.Core.Protocols;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Simulator;

namespace PsaScan.Core.Tests.Protocols;

public class ModuleProtocolTests
{
    private const ushort Req = 0x752;
    private const ushort Resp = 0x652;
    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(100);

    private static TrafficEntry Rq(params byte[] d) => new(DateTimeOffset.UnixEpoch, TrafficDirection.Request, Req, d, null);
    private static TrafficEntry Rs(params byte[] d) => new(DateTimeOffset.UnixEpoch, TrafficDirection.Response, Resp, d, null);

    private static async Task<SimulatorChannel> Sim(params TrafficEntry[] entries)
    {
        var log = new TrafficLog();
        foreach (var e in entries) log.Add(e);
        var ch = new SimulatorChannel(log);
        await ch.OpenAsync(CancellationToken.None);
        return ch;
    }

    /// <summary>Records every request and replies with a fixed response.</summary>
    private sealed class SpyChannel : IDiagnosticChannel
    {
        private readonly byte[] _reply;
        public SpyChannel(byte[] reply) => _reply = reply;
        public List<(ushort Req, ushort Resp, byte[] Data)> Sent { get; } = new();
        public string Description => "Spy";
        public bool IsOpen => true;
        public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct)
        {
            Sent.Add((requestId, responseId, request));
            return Task.FromResult(_reply);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ThrowingChannel : IDiagnosticChannel
    {
        private readonly Exception _ex;
        public ThrowingChannel(Exception ex) => _ex = ex;
        public int Calls { get; private set; }
        public string Description => "Throwing";
        public bool IsOpen => true;
        public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct)
        {
            Calls++;
            throw _ex;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Uds_ReadFaults_SendsExactRequest()
    {
        var spy = new SpyChannel(new byte[] { 0x59, 0x02, 0xFF, 0x01, 0x23, 0x04, 0x09 });
        var uds = new UdsProtocol(spy, Req, Resp, T);

        var faults = await uds.ReadFaultsAsync(CancellationToken.None);

        var sent = Assert.Single(spy.Sent);
        Assert.Equal(Req, sent.Req);
        Assert.Equal(Resp, sent.Resp);
        Assert.Equal(new byte[] { 0x19, 0x02, 0x09 }, sent.Data);
        Assert.Equal(ProtocolKind.Uds, uds.Kind);
        var dtc = Assert.Single(faults);
        Assert.Equal("P0123", dtc.Code);
    }

    [Fact]
    public async Task Uds_StartSessionAndClear_SendExactRequests()
    {
        var spy = new SpyChannel(new byte[] { 0x50, 0x03 });
        var uds = new UdsProtocol(spy, Req, Resp, T);
        await uds.StartSessionAsync(CancellationToken.None);
        Assert.Equal(new byte[] { 0x10, 0x03 }, spy.Sent[0].Data);

        var spy2 = new SpyChannel(new byte[] { 0x54 });
        await new UdsProtocol(spy2, Req, Resp, T).ClearFaultsAsync(CancellationToken.None);
        Assert.Equal(new byte[] { 0x14, 0xFF, 0xFF, 0xFF }, Assert.Single(spy2.Sent).Data);
    }

    [Fact]
    public async Task Kwp_ClearFaults_SendsExactRequest()
    {
        var spy = new SpyChannel(new byte[] { 0x54 });
        var kwp = new KwpProtocol(spy, Req, Resp, T);

        await kwp.ClearFaultsAsync(CancellationToken.None);

        Assert.Equal(new byte[] { 0x14, 0xFF, 0x00 }, Assert.Single(spy.Sent).Data);
        Assert.Equal(ProtocolKind.Kwp, kwp.Kind);
    }

    [Fact]
    public async Task Kwp_StartSessionAndRead_SendExactRequests()
    {
        var spy = new SpyChannel(new byte[] { 0x50, 0xC0 });
        await new KwpProtocol(spy, Req, Resp, T).StartSessionAsync(CancellationToken.None);
        Assert.Equal(new byte[] { 0x10, 0xC0 }, spy.Sent[0].Data);

        var spy2 = new SpyChannel(new byte[] { 0x57, 0x01, 0x01, 0x23, 0x40 });
        var faults = await new KwpProtocol(spy2, Req, Resp, T).ReadFaultsAsync(CancellationToken.None);
        Assert.Equal(new byte[] { 0x17, 0xFF, 0x00 }, Assert.Single(spy2.Sent).Data);
        Assert.Single(faults);
    }

    [Fact]
    public async Task Uds_NegativeResponse_PropagatesUnchanged()
    {
        var spy = new SpyChannel(new byte[] { 0x7F, 0x19, 0x22 });
        var ex = await Assert.ThrowsAsync<NegativeResponseException>(
            () => new UdsProtocol(spy, Req, Resp, T).ReadFaultsAsync(CancellationToken.None));
        Assert.Equal(0x22, ex.Code);
    }

    [Fact]
    public async Task Detect_PicksUdsWhenItAnswers()
    {
        await using var ch = await Sim(Rq(0x10, 0x03), Rs(0x50, 0x03));
        var p = await ProtocolFactory.DetectAsync(ch, Req, Resp, T, CancellationToken.None);
        Assert.Equal(ProtocolKind.Uds, p.Kind);
    }

    [Fact]
    public async Task Detect_FallsBackToKwp()
    {
        await using var ch = await Sim(
            Rq(0x10, 0x03), Rs(0x7F, 0x10, 0x11),
            Rq(0x10, 0xC0), Rs(0x50, 0xC0));
        var p = await ProtocolFactory.DetectAsync(ch, Req, Resp, T, CancellationToken.None);
        Assert.Equal(ProtocolKind.Kwp, p.Kind);
    }

    [Fact]
    public async Task Detect_NeitherAnswers_ThrowsNoResponse()
    {
        await using var ch = await Sim(Rq(0x01, 0x00), Rs(0x41, 0x00));
        var ex = await Assert.ThrowsAsync<NoResponseException>(
            () => ProtocolFactory.DetectAsync(ch, Req, Resp, T, CancellationToken.None));
        Assert.Equal("Module did not answer UDS or KWP", ex.Message);
    }

    [Fact]
    public async Task Detect_ModulePresentButRejectsBoth_ThrowsKwpNegativeResponse()
    {
        await using var ch = await Sim(
            Rq(0x10, 0x03), Rs(0x7F, 0x10, 0x11),
            Rq(0x10, 0xC0), Rs(0x7F, 0x10, 0x12));
        var ex = await Assert.ThrowsAsync<NegativeResponseException>(
            () => ProtocolFactory.DetectAsync(ch, Req, Resp, T, CancellationToken.None));
        Assert.Equal(0x12, ex.Code);
    }

    [Fact]
    public async Task Detect_UdsRejectsKwpSilent_ThrowsUdsNegativeResponse()
    {
        await using var ch = await Sim(Rq(0x10, 0x03), Rs(0x7F, 0x10, 0x11));
        var ex = await Assert.ThrowsAsync<NegativeResponseException>(
            () => ProtocolFactory.DetectAsync(ch, Req, Resp, T, CancellationToken.None));
        Assert.Equal(0x11, ex.Code);
    }

    [Fact]
    public async Task Detect_AdapterDisconnected_PropagatesWithoutTryingKwp()
    {
        var ch = new ThrowingChannel(new AdapterDisconnectedException("unplugged"));
        await Assert.ThrowsAsync<AdapterDisconnectedException>(
            () => ProtocolFactory.DetectAsync(ch, Req, Resp, T, CancellationToken.None));
        Assert.Equal(1, ch.Calls);
    }

    [Fact]
    public async Task Detect_AdapterError_PropagatesWithoutTryingKwp()
    {
        var ch = new ThrowingChannel(new AdapterException("bad"));
        await Assert.ThrowsAsync<AdapterException>(
            () => ProtocolFactory.DetectAsync(ch, Req, Resp, T, CancellationToken.None));
        Assert.Equal(1, ch.Calls);
    }

    [Fact]
    public async Task Detect_Cancelled_PropagatesWithoutTryingKwp()
    {
        var ch = new ThrowingChannel(new OperationCanceledException());
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => ProtocolFactory.DetectAsync(ch, Req, Resp, T, CancellationToken.None));
        Assert.Equal(1, ch.Calls);
    }
}
