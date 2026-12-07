using PsaScan.Core.Logging;
using PsaScan.Core.Transport;

namespace PsaScan.Core.Tests.Transport;

public class LoggingChannelTests
{
    private sealed class FakeChannel : IDiagnosticChannel
    {
        public Func<byte[]> Behaviour = () => new byte[] { 0x59, 0x02, 0xFF };
        public string Description => "Fake";
        public bool IsOpen { get; private set; }
        public bool Disposed;
        public Task OpenAsync(CancellationToken ct) { IsOpen = true; return Task.CompletedTask; }
        public Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(Behaviour());
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    [Fact]
    public async Task Logging_RecordsRequestAndResponse()
    {
        var log = new TrafficLog();
        var inner = new FakeChannel();
        await using var ch = new LoggingChannel(inner, log);
        await ch.OpenAsync(CancellationToken.None);

        var resp = await ch.SendAsync(0x752, 0x652, new byte[] { 0x19, 0x02, 0x09 }, TimeSpan.FromSeconds(1), CancellationToken.None);

        Assert.Equal(new byte[] { 0x59, 0x02, 0xFF }, resp);
        var e = log.Entries;
        Assert.Equal(2, e.Count);
        Assert.Equal(TrafficDirection.Request, e[0].Direction);
        Assert.Equal(0x752, e[0].CanId);
        Assert.Equal(new byte[] { 0x19, 0x02, 0x09 }, e[0].Data);
        Assert.Equal(TrafficDirection.Response, e[1].Direction);
        Assert.Equal(0x652, e[1].CanId);
        Assert.Equal(new byte[] { 0x59, 0x02, 0xFF }, e[1].Data);
        Assert.Same(inner, ch.Inner);
        Assert.Equal("Fake", ch.Description);
        Assert.True(ch.IsOpen);
    }

    [Fact]
    public async Task Logging_RecordsErrorAndRethrows()
    {
        var log = new TrafficLog();
        var inner = new FakeChannel { Behaviour = () => throw new NoResponseException("no data") };
        await using var ch = new LoggingChannel(inner, log);

        await Assert.ThrowsAsync<NoResponseException>(() =>
            ch.SendAsync(0x752, 0x652, new byte[] { 0x19 }, TimeSpan.FromSeconds(1), CancellationToken.None));

        var e = log.Entries;
        Assert.Equal(2, e.Count);
        Assert.Equal(TrafficDirection.Request, e[0].Direction);
        Assert.Equal(TrafficDirection.Error, e[1].Direction);
        Assert.Equal("no data", e[1].Note);
    }

    [Fact]
    public async Task Logging_DisposeDelegatesToInner()
    {
        var inner = new FakeChannel();
        await new LoggingChannel(inner, new TrafficLog()).DisposeAsync();
        Assert.True(inner.Disposed);
    }
}
