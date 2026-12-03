using PsaScan.Core.Tests.Fakes;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Elm327;

namespace PsaScan.Core.Tests.Transport;

public class Elm327ChannelTests
{
    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(1000);
    private static readonly byte[] Req = { 0x19, 0x02, 0x09 };

    private static Elm327Channel Make(ScriptedByteStream s) => new(s, TimeSpan.Zero);

    private static async Task<(Elm327Channel ch, ScriptedByteStream s)> Opened()
    {
        var s = new ScriptedByteStream().InitOk();
        var ch = Make(s);
        await ch.OpenAsync(CancellationToken.None);
        s.Writes.Clear();
        return (ch, s);
    }

    [Fact]
    public async Task Open_SendsInitSequenceInOrder()
    {
        var s = new ScriptedByteStream().InitOk("ELM327 v2.1");
        var ch = Make(s);
        Assert.Equal("ELM327", ch.Description);
        await ch.OpenAsync(CancellationToken.None);

        Assert.Equal(new[] { "ATZ\r", "ATE0\r", "ATL0\r", "ATS1\r", "ATH0\r", "ATCAF1\r", "ATSP6\r", "ATAT1\r", "ATI\r" }, s.Writes);
        Assert.True(ch.IsOpen);
        Assert.Equal("ELM327 v2.1", ch.AdapterVersion);
        Assert.Equal("ELM327 (ELM327 v2.1)", ch.Description);
    }

    [Fact]
    public async Task Open_Ate0EchoedReply_IsAccepted()
    {
        var s = new ScriptedByteStream().Reply("ELM327 v1.5\r").Reply("ATE0\rOK\r");
        for (var i = 0; i < 6; i++) s.Reply("ok\r");
        s.Reply("v1.5\r");
        await Make(s).OpenAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Open_InitCommandRejected_ThrowsAdapterException()
    {
        var s = new ScriptedByteStream().Reply("ELM327 v1.5").Reply("OK").Reply("OK").Reply("OK").Reply("OK").Reply("OK").Reply("?");
        var ex = await Assert.ThrowsAsync<AdapterException>(() => Make(s).OpenAsync(CancellationToken.None));
        Assert.Contains("ATSP6", ex.Message);
        Assert.Contains("?", ex.Message);
    }

    [Fact]
    public async Task Send_BeforeOpen_ThrowsInvalidOperation()
    {
        var ch = Make(new ScriptedByteStream());
        await Assert.ThrowsAsync<InvalidOperationException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
    }

    [Fact]
    public async Task Send_SetsHeadersAndTimeoutThenRequest()
    {
        var (ch, s) = await Opened();
        s.Reply("OK").Reply("OK").Reply("OK").Reply("OK").Reply("OK").Reply("OK").Reply("59 02 FF\r");
        var resp = await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);

        Assert.Equal(new byte[] { 0x59, 0x02, 0xFF }, resp);
        Assert.Equal(new[] { "ATSH 752\r", "ATCRA 652\r", "ATFCSH 752\r", "ATFCSD 30 00 00\r", "ATFCSM1\r", "ATST FA\r", "190209\r" }, s.Writes);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), s.ReadTimeouts[^1]);
    }

    [Fact]
    public async Task Send_SetsHeadersOnlyWhenModuleChanges()
    {
        var (ch, s) = await Opened();
        // first call: 5 header + ATST + request
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("59 02 FF");
        await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);
        // second call same module and timeout: request only
        s.Reply("59 02 FF");
        await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);
        Assert.Single(s.Writes, w => w.StartsWith("ATSH"));
        Assert.Equal("190209\r", s.Writes[^1]);
        Assert.Equal(8, s.Writes.Count);

        // new module and new timeout: ATSH again, ATST again
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("59 02 FF");
        await ch.SendAsync(0x6A8, 0x688, Req, TimeSpan.FromMilliseconds(2000), CancellationToken.None);
        Assert.Equal(2, s.Writes.Count(w => w.StartsWith("ATSH")));
        Assert.Contains("ATSH 6A8\r", s.Writes);
        Assert.Contains("ATCRA 688\r", s.Writes);
        Assert.Contains("ATFCSH 6A8\r", s.Writes);
        Assert.Equal(2, s.Writes.Count(w => w.StartsWith("ATST")));
        Assert.Contains("ATST FF\r", s.Writes);  // 2000/4 = 500 -> capped at FF
    }

    [Fact]
    public async Task SendCommand_InvalidatesHeaderAndTimeoutCache()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("59 02 FF");
        await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);

        s.Reply("OK");
        await ch.SendCommandAsync("ATFCSH 7E0", CancellationToken.None);

        s.Writes.Clear();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("59 02 FF");
        await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);

        Assert.Equal(new[] { "ATSH 752\r", "ATCRA 652\r", "ATFCSH 752\r", "ATFCSD 30 00 00\r", "ATFCSM1\r", "ATST FA\r", "190209\r" }, s.Writes);
    }

    [Fact]
    public async Task Send_HeaderSetupNotOk_ThrowsAdapterException()
    {
        var (ch, s) = await Opened();
        s.Reply("?");
        var ex = await Assert.ThrowsAsync<AdapterException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
        Assert.Contains("ATSH", ex.Message);
    }

    [Fact]
    public async Task Send_FlowControlRejected_ContinuesWithoutIt_AndSkipsItLater()
    {
        var (ch, s) = await Opened();
        Assert.True(ch.CustomFlowControlSupported);
        s.Reply("OK").Reply("OK").Reply("?");           // ATSH, ATCRA ok; ATFCSH rejected
        s.Reply("OK");                                    // ATST
        s.Reply("49 02 01\r");
        var resp = await ch.SendAsync(0x7E0, 0x7E8, new byte[] { 0x09, 0x02 }, T, CancellationToken.None);

        Assert.Equal(new byte[] { 0x49, 0x02, 0x01 }, resp);
        Assert.False(ch.CustomFlowControlSupported);
        Assert.Equal(new[] { "ATSH 7E0\r", "ATCRA 7E8\r", "ATFCSH 7E0\r", "ATST FA\r", "0902\r" }, s.Writes);

        s.Writes.Clear();
        s.Reply("OK").Reply("OK").Reply("59 02 FF\r"); // next module: ATSH, ATCRA only; ATST unchanged
        await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);
        Assert.Equal(new[] { "ATSH 752\r", "ATCRA 652\r", "190209\r" }, s.Writes);
    }

    [Theory]
    [InlineData(1)]   // ATFCSD rejected
    [InlineData(2)]   // ATFCSM1 rejected
    public async Task Send_LaterFlowControlCommandRejected_AlsoDisablesFlowControl(int rejectedIndex)
    {
        var (ch, s) = await Opened();
        s.Reply("OK").Reply("OK");
        for (var i = 0; i < rejectedIndex; i++) s.Reply("OK");
        s.Reply("?");
        s.Reply("OK");                                    // ATST
        s.Reply("59 02 FF\r");
        var resp = await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);
        Assert.Equal(new byte[] { 0x59, 0x02, 0xFF }, resp);
        Assert.False(ch.CustomFlowControlSupported);
    }

    [Fact]
    public async Task Send_AtcraRejected_StillThrows()
    {
        var (ch, s) = await Opened();
        s.Reply("OK").Reply("?");
        var ex = await Assert.ThrowsAsync<AdapterException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
        Assert.Contains("ATCRA", ex.Message);
    }

    [Fact]
    public async Task Send_AfterNoData_DoesNotResync()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("NO DATA\r");
        await Assert.ThrowsAsync<NoResponseException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));

        s.Reply("59 02 CC\r");                           // the next reply belongs to the next request
        var resp = await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);
        Assert.Equal(new byte[] { 0x59, 0x02, 0xCC }, resp);
    }

    [Fact]
    public async Task Send_AfterAdapterLost_ThrowsAdapterDisconnected()
    {
        var (ch, s) = await Opened();
        s.Throw(new AdapterDisconnectedException("gone"));
        await Assert.ThrowsAsync<AdapterDisconnectedException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));

        await Assert.ThrowsAsync<AdapterDisconnectedException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
        await Assert.ThrowsAsync<AdapterDisconnectedException>(() => ch.SendCommandAsync("ATRV", CancellationToken.None));
    }

    [Fact]
    public async Task Send_WaitsThroughResponsePending()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("7F 14 78\r").Reply("7F 14 78\r").Reply("54\r");
        var resp = await ch.SendAsync(0x752, 0x652, new byte[] { 0x14, 0xFF, 0xFF, 0xFF }, T, CancellationToken.None);
        Assert.Equal(new byte[] { 0x54 }, resp);
    }

    [Fact]
    public async Task Send_NegativeResponseOther_IsReturned()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("7F 19 31\r");
        var resp = await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);
        Assert.Equal(new byte[] { 0x7F, 0x19, 0x31 }, resp);
    }

    [Fact]
    public async Task Send_PendingTimeout_ThrowsNoResponse()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("7F 19 78\r").Throw(new TimeoutException());
        await Assert.ThrowsAsync<NoResponseException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
    }

    [Fact]
    public async Task Send_NoData_ThrowsNoResponse()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("NO DATA\r");
        await Assert.ThrowsAsync<NoResponseException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
    }

    [Fact]
    public async Task Send_StreamTimeout_ThrowsNoResponse()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Throw(new TimeoutException());
        await Assert.ThrowsAsync<NoResponseException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
    }

    [Fact]
    public async Task Send_ElmError_ThrowsAdapterException()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("CAN ERROR\r");
        var ex = await Assert.ThrowsAsync<AdapterException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
        Assert.Contains("CAN ERROR", ex.Message);
    }

    [Fact]
    public async Task Send_StreamClosed_ThrowsAdapterDisconnected()
    {
        var (ch, s) = await Opened();
        s.Throw(new AdapterDisconnectedException("gone"));
        await Assert.ThrowsAsync<AdapterDisconnectedException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
        Assert.False(ch.IsOpen);
    }

    [Fact]
    public async Task Send_Cancelled_Throws()
    {
        var (ch, _) = await Opened();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ch.SendAsync(0x752, 0x652, Req, T, cts.Token));
    }

    [Fact]
    public async Task Send_AfterTimeout_LateReplyIsDiscarded_NextRequestGetsItsOwnReply()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Throw(new TimeoutException());                 // request A times out
        await Assert.ThrowsAsync<NoResponseException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));

        s.Reply("59 02 AA\r");                           // A's late reply arrives (resync swallows it)
        s.Reply("OK").Reply("OK").Reply("OK").Reply("OK").Reply("OK");   // new module headers; ATST unchanged
        s.Reply("59 02 BB\r");                           // B's reply
        var resp = await ch.SendAsync(0x6A8, 0x688, Req, T, CancellationToken.None);

        Assert.Equal(new byte[] { 0x59, 0x02, 0xBB }, resp);
    }

    [Fact]
    public async Task Send_AfterCancel_NextSendResyncs()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Throw(new OperationCanceledException());       // cancelled while waiting for A's reply
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None));
        var before = s.DiscardCount;
        s.Reply("59 02 AA\r");                           // late reply, swallowed by resync
        s.Reply("59 02 CC\r");
        var resp = await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);
        Assert.Equal(new byte[] { 0x59, 0x02, 0xCC }, resp);
        Assert.True(s.DiscardCount > before);
    }

    [Fact]
    public async Task Send_DiscardsPendingInputBeforeEveryWrite()
    {
        var (ch, s) = await Opened();
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply("59 02 FF\r");
        var before = s.DiscardCount;
        await ch.SendAsync(0x752, 0x652, Req, T, CancellationToken.None);
        Assert.Equal(7, s.DiscardCount - before);   // 5 header cmds + ATST + request
    }

    [Fact]
    public async Task SendCommand_ReturnsTrimmedReply()
    {
        var (ch, s) = await Opened();
        s.Reply("\r12.4V\r\r");
        Assert.Equal("12.4V", await ch.SendCommandAsync("ATRV", CancellationToken.None));
        Assert.Equal("ATRV\r", s.Writes[^1]);
    }

    [Fact]
    public async Task DisposeAsync_DisposesStream()
    {
        var (ch, s) = await Opened();
        await ch.DisposeAsync();
        Assert.True(s.Disposed);
        Assert.False(ch.IsOpen);
    }
}
