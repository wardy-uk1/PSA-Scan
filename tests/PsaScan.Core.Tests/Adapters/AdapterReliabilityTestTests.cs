using System.Text;
using PsaScan.Core.Adapters;
using PsaScan.Core.Logging;
using PsaScan.Core.Tests.Fakes;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Elm327;
using PsaScan.Core.Transport.Simulator;

namespace PsaScan.Core.Tests.Adapters;

public class AdapterReliabilityTestTests
{
    private const string Vin = "VF7NC9HD8EY123456";
    private static readonly string VinReply =
        "49 02 01 " + string.Join(" ", Encoding.ASCII.GetBytes(Vin).Select(b => b.ToString("X2"))) + "\r";

    private static async Task<(Elm327Channel ch, ScriptedByteStream s)> Opened()
    {
        var s = new ScriptedByteStream().InitOk();
        var ch = new Elm327Channel(s, TimeSpan.Zero);
        await ch.OpenAsync(CancellationToken.None);
        s.Writes.Clear();
        return (ch, s);
    }

    /// <summary>Scripts ATI + the four OK checks, then the first VIN read (5 header OKs + ATST OK + VIN).</summary>
    private static void ScriptThroughMultiFrame(ScriptedByteStream s, string fcsh = "OK")
    {
        s.Reply("ELM327 v1.5\r");
        s.Reply(fcsh).Reply("OK").Reply("OK");
        s.Reply("OK");
        for (var i = 0; i < 6; i++) s.Reply("OK");
        s.Reply(VinReply);
    }

    [Fact]
    public async Task Run_GenuineAdapter_Passes()
    {
        var (ch, s) = await Opened();
        ScriptThroughMultiFrame(s);
        for (var i = 0; i < 20; i++) s.Reply(VinReply);

        var report = await AdapterReliabilityTest.RunAsync(ch, CancellationToken.None);

        Assert.True(report.Passed);
        Assert.Equal(
            new[] { "Adapter identifies", "Flow-control commands", "Custom receive filter", "Multi-frame reply", "Repeat stability" },
            report.Checks.Select(c => c.Name));
        Assert.All(report.Checks, c => Assert.True(c.Passed, c.Detail));
        Assert.Equal("ELM327 v1.5", report.Checks[0].Detail);
        Assert.Same(ch, report.TestedChannel);
        Assert.Contains("ATFCSH 7E0\r", s.Writes);
        Assert.Contains("ATCRA 7E8\r", s.Writes);
    }

    [Fact]
    public async Task Run_CloneRejectsFlowControl_Fails()
    {
        var (ch, s) = await Opened();
        ScriptThroughMultiFrame(s, fcsh: "?");
        for (var i = 0; i < 20; i++) s.Reply(VinReply);

        var report = await AdapterReliabilityTest.RunAsync(ch, CancellationToken.None);

        Assert.False(report.Passed);
        Assert.Equal(5, report.Checks.Count);
        var fc = report.Checks[1];
        Assert.False(fc.Passed);
        Assert.Contains("ATFCSH 7E0 answered '?'", fc.Detail);
        Assert.True(report.Checks[2].Passed);
    }

    [Fact]
    public async Task Run_DroppedFrameOnce_FailsRepeatStability()
    {
        var (ch, s) = await Opened();
        ScriptThroughMultiFrame(s);
        for (var i = 0; i < 5; i++) s.Reply(VinReply);
        s.Reply("NO DATA\r");
        s.Reply("");                       // swallowed by the channel's resync after the failed read
        for (var i = 0; i < 14; i++) s.Reply(VinReply);

        var report = await AdapterReliabilityTest.RunAsync(ch, CancellationToken.None);

        Assert.False(report.Passed);
        Assert.True(report.Checks[3].Passed);
        Assert.False(report.Checks[4].Passed);
        Assert.Equal("1 of 20 reads failed or differed", report.Checks[4].Detail);
    }

    [Fact]
    public async Task Run_AdapterDisconnected_Propagates()
    {
        var (ch, s) = await Opened();
        s.Throw(new AdapterDisconnectedException("unplugged"));
        await Assert.ThrowsAsync<AdapterDisconnectedException>(() => AdapterReliabilityTest.RunAsync(ch, CancellationToken.None));
    }

    [Fact]
    public async Task Run_NoReplyToAti_FailsThatCheckWithMessage()
    {
        var (ch, s) = await Opened();   // nothing scripted: every command times out
        var report = await AdapterReliabilityTest.RunAsync(ch, CancellationToken.None);
        Assert.False(report.Passed);
        Assert.False(report.Checks[0].Passed);
        Assert.Contains("ATI", report.Checks[0].Detail);
    }

    [Fact]
    public async Task WriteGate_ElmWithoutReport_False()
    {
        var (ch, _) = await Opened();
        Assert.False(WriteGate.IsWriteAllowed(ch, null));
    }

    [Fact]
    public async Task WriteGate_ElmWithPassedReportForThisChannel_True_AlsoThroughLogging()
    {
        var (ch, _) = await Opened();
        var report = new ReliabilityReport(true, Array.Empty<ReliabilityCheck>(), DateTimeOffset.UtcNow, ch);
        Assert.True(WriteGate.IsWriteAllowed(ch, report));
        var logged = new LoggingChannel(new LoggingChannel(ch, new TrafficLog()), new TrafficLog());
        Assert.True(WriteGate.IsWriteAllowed(logged, report));
    }

    [Fact]
    public async Task WriteGate_FailedReport_False()
    {
        var (ch, _) = await Opened();
        Assert.False(WriteGate.IsWriteAllowed(ch, new ReliabilityReport(false, Array.Empty<ReliabilityCheck>(), DateTimeOffset.UtcNow, ch)));
    }

    [Fact]
    public async Task WriteGate_ReportFromOtherConnection_False()
    {
        var (ch, _) = await Opened();
        var (other, _) = await Opened();
        Assert.False(WriteGate.IsWriteAllowed(ch, new ReliabilityReport(true, Array.Empty<ReliabilityCheck>(), DateTimeOffset.UtcNow, other)));
    }

    [Fact]
    public void WriteGate_Simulator_True()
    {
        var sim = new SimulatorChannel(new TrafficLog());
        Assert.True(WriteGate.IsWriteAllowed(sim, null));
        Assert.True(WriteGate.IsWriteAllowed(new LoggingChannel(sim, new TrafficLog()), null));
    }

    [Fact]
    public void WriteGate_OtherChannel_False()
    {
        Assert.False(WriteGate.IsWriteAllowed(new ThrowingChannel(new SimulatorChannel(new TrafficLog())), null));
    }
}
