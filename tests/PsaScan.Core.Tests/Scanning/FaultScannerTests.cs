using FluentAssertions;
using PsaScan.Core.Database;
using PsaScan.Core.Logging;
using PsaScan.Core.Protocols;
using PsaScan.Core.Scanning;
using PsaScan.Core.Tests.Fakes;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Simulator;

namespace PsaScan.Core.Tests.Scanning;

public class FaultScannerTests : IDisposable
{
    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(100);
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly string _genericPath = Path.Combine(Path.GetTempPath(), $"generic-{Guid.NewGuid():N}.json");

    public FaultScannerTests() =>
        File.WriteAllText(_genericPath, "{ \"P0123\": \"Throttle sensor high\" }");

    public void Dispose() => File.Delete(_genericPath);

    private static ModuleDefinition Mod(string id, ushort req, ushort resp, int bus = 500, ProtocolKind kind = ProtocolKind.Uds) =>
        new(id, id, kind, req, resp, bus, false, "test", new Dictionary<string, string>());

    private static readonly ModuleDefinition A = Mod("a", 0x752, 0x652);
    private static readonly ModuleDefinition B = Mod("b", 0x764, 0x664);
    private static readonly ModuleDefinition C = Mod("c", 0x6A8, 0x688);

    private static VehicleProfile Profile(params ModuleDefinition[] m) => new("p", "Test", new List<string>(), m);

    private static void AddExchange(TrafficLog log, ModuleDefinition m, byte[] req, byte[] resp)
    {
        log.Add(new TrafficEntry(DateTimeOffset.UnixEpoch, TrafficDirection.Request, m.RequestId, req, null));
        log.Add(new TrafficEntry(DateTimeOffset.UnixEpoch, TrafficDirection.Response, m.ResponseId, resp, null));
    }

    private static readonly byte[] Session = { 0x10, 0x03 };
    private static readonly byte[] Read = { 0x19, 0x02, 0x09 };
    private static readonly byte[] Clear = { 0x14, 0xFF, 0xFF, 0xFF };

    private static void AddModule(TrafficLog log, ModuleDefinition m, params byte[] faultBytes)
    {
        AddExchange(log, m, Session, new byte[] { 0x50, 0x03 });
        AddExchange(log, m, Read, new byte[] { 0x59, 0x02, 0xFF }.Concat(faultBytes).ToArray());
    }

    private static async Task<SimulatorChannel> Sim(TrafficLog log)
    {
        var ch = new SimulatorChannel(log);
        await ch.OpenAsync(Ct);
        return ch;
    }

    private FaultScanner Scanner(IDiagnosticChannel ch) => new(ch, DtcCatalog.Load(_genericPath), T);

    private sealed class ListProgress<TItem> : IProgress<TItem>
    {
        public List<TItem> Items { get; } = new();
        public void Report(TItem value) => Items.Add(value);
    }

    [Fact]
    public async Task Scan_ReportsFaultsWithDescriptions()
    {
        var log = new TrafficLog();
        AddModule(log, A, 0x01, 0x23, 0x04, 0x09);
        AddModule(log, B);
        var results = await Scanner(await Sim(log)).ScanAsync(Profile(A, B), null, Ct);

        results.Should().HaveCount(2);
        results[0].Status.Should().Be(ModuleScanStatus.FaultsFound);
        results[0].DetectedProtocol.Should().Be(ProtocolKind.Uds);
        var fault = results[0].Faults.Should().ContainSingle().Subject;
        fault.Dtc.Code.Should().Be("P0123");
        fault.Description.Should().Be("Throttle sensor high");
        results[1].Status.Should().Be(ModuleScanStatus.Ok);
        results[1].Faults.Should().BeEmpty();
    }

    [Fact]
    public async Task Scan_ContinuesWhenModuleSilent()
    {
        var log = new TrafficLog();
        AddModule(log, A);
        AddModule(log, C, 0x01, 0x23, 0x04, 0x09);
        var results = await Scanner(await Sim(log)).ScanAsync(Profile(A, B, C), null, Ct);

        results.Select(r => r.Status).Should().Equal(
            ModuleScanStatus.Ok, ModuleScanStatus.NoResponse, ModuleScanStatus.FaultsFound);
        results[1].Message.Should().Be("No response");
    }

    [Fact]
    public async Task Scan_StopsCleanlyOnDisconnect()
    {
        var log = new TrafficLog();
        AddModule(log, A);
        AddModule(log, B);
        AddModule(log, C);
        var ch = new ThrowingChannel(await Sim(log))
            .ThrowForRequestId(B.RequestId, new AdapterDisconnectedException("unplugged"));
        var progress = new ListProgress<ModuleScanResult>();

        var results = await Scanner(ch).ScanAsync(Profile(A, B, C), progress, Ct);

        results.Select(r => r.Status).Should().Equal(
            ModuleScanStatus.Ok, ModuleScanStatus.NotScanned, ModuleScanStatus.NotScanned);
        results[1].Message.Should().Be("Adapter disconnected");
        results[2].Message.Should().Be("Adapter disconnected");
        progress.Items.Should().HaveCount(3);
        ch.Sent.Should().NotContain(s => s.RequestId == C.RequestId);
    }

    [Fact]
    public async Task Scan_SkipsUnsupportedBusSpeed()
    {
        var slow = Mod("slow", 0x7A0, 0x7A8, bus: 125);
        var log = new TrafficLog();
        AddModule(log, A);
        var ch = new ThrowingChannel(await Sim(log));

        var results = await Scanner(ch).ScanAsync(Profile(slow, A), null, Ct);

        results[0].Status.Should().Be(ModuleScanStatus.Unsupported);
        results[0].Message.Should().Be("Bus speed 125 kbit/s not supported yet");
        results[1].Status.Should().Be(ModuleScanStatus.Ok);
        ch.Sent.Should().NotContain(s => s.RequestId == slow.RequestId);
    }

    [Fact]
    public async Task Scan_ReportsProgressPerModule()
    {
        var log = new TrafficLog();
        AddModule(log, A);
        AddModule(log, C);
        var progress = new ListProgress<ModuleScanResult>();

        var results = await Scanner(await Sim(log)).ScanAsync(Profile(A, B, C), progress, Ct);

        progress.Items.Select(r => r.Module.Id).Should().Equal("a", "b", "c");
        progress.Items.Should().Equal(results);
    }

    [Fact]
    public async Task Scan_MapsNegativeResponseAndAdapterErrorsToError()
    {
        var log = new TrafficLog();
        AddExchange(log, A, Session, new byte[] { 0x7F, 0x10, 0x22 });
        AddExchange(log, A, new byte[] { 0x10, 0xC0 }, new byte[] { 0x7F, 0x10, 0x22 });
        var ch = new ThrowingChannel(await Sim(log)).ThrowForRequestId(B.RequestId, new AdapterException("ELM said BUFFER FULL"));

        var results = await Scanner(ch).ScanAsync(Profile(A, B), null, Ct);

        results[0].Status.Should().Be(ModuleScanStatus.Error);
        results[0].Message.Should().Contain("Conditions not correct");
        results[1].Status.Should().Be(ModuleScanStatus.Error);
        results[1].Message.Should().Be("ELM said BUFFER FULL");
    }

    [Fact]
    public async Task Scan_CancellationPropagates()
    {
        var log = new TrafficLog();
        AddModule(log, A);
        var ch = new ThrowingChannel(await Sim(log)).ThrowOnCall(1, new OperationCanceledException());

        var act = () => Scanner(ch).ScanAsync(Profile(A), null, Ct);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Scan_AutoModuleDetectsProtocolAndCachesIt()
    {
        var auto = Mod("auto", 0x752, 0x652, kind: ProtocolKind.Auto);
        var log = new TrafficLog();
        // UDS session rejected, KWP session works.
        AddExchange(log, auto, Session, new byte[] { 0x7F, 0x10, 0x11 });
        AddExchange(log, auto, new byte[] { 0x10, 0xC0 }, new byte[] { 0x50, 0xC0 });
        AddExchange(log, auto, new byte[] { 0x17, 0xFF, 0x00 }, new byte[] { 0x57, 0x00 });
        var ch = new ThrowingChannel(await Sim(log));
        var scanner = Scanner(ch);

        var first = await scanner.ScanAsync(Profile(auto), null, Ct);
        ch.Sent.Clear();
        var second = await scanner.ScanAsync(Profile(auto), null, Ct);

        first[0].DetectedProtocol.Should().Be(ProtocolKind.Kwp);
        first[0].Status.Should().Be(ModuleScanStatus.Ok);
        second[0].DetectedProtocol.Should().Be(ProtocolKind.Kwp);
        ch.Sent.Select(s => Convert.ToHexString(s.Data)).Should().Equal("10C0", "17FF00");
    }

    [Fact]
    public async Task ClearAndRescan_SendsClearThenReads()
    {
        var log = new TrafficLog();
        AddModule(log, A, 0x01, 0x23, 0x04, 0x09);
        AddExchange(log, A, Clear, new byte[] { 0x54 });
        var ch = new ThrowingChannel(await Sim(log));

        var result = await Scanner(ch).ClearAndRescanAsync(A, Ct);

        ch.Sent.Select(s => Convert.ToHexString(s.Data)).Should().Equal(
            "1003", "14FFFFFF", "1003", "190209");
        result.Status.Should().Be(ModuleScanStatus.FaultsFound);
    }

    [Fact]
    public async Task ClearAndRescan_DisconnectGivesNotScanned()
    {
        var log = new TrafficLog();
        AddModule(log, A);
        var ch = new ThrowingChannel(await Sim(log)).ThrowOnCall(2, new AdapterDisconnectedException("gone"));

        var result = await Scanner(ch).ClearAndRescanAsync(A, Ct);

        result.Status.Should().Be(ModuleScanStatus.NotScanned);
        result.Message.Should().Be("Adapter disconnected");
    }

    [Fact]
    public async Task ClearAllAndRescan_SkipsUnsupportedAndStopsOnDisconnect()
    {
        var slow = Mod("slow", 0x7A0, 0x7A8, bus: 125);
        var log = new TrafficLog();
        AddModule(log, A);
        AddExchange(log, A, Clear, new byte[] { 0x54 });
        AddModule(log, B);
        AddExchange(log, B, Clear, new byte[] { 0x54 });
        AddModule(log, C);
        var ch = new ThrowingChannel(await Sim(log)).ThrowForRequestId(B.RequestId, new AdapterDisconnectedException("gone"));
        var progress = new ListProgress<ModuleScanResult>();

        var results = await Scanner(ch).ClearAllAndRescanAsync(Profile(slow, A, B, C), progress, Ct);

        results.Select(r => r.Status).Should().Equal(
            ModuleScanStatus.Unsupported, ModuleScanStatus.Ok, ModuleScanStatus.NotScanned, ModuleScanStatus.NotScanned);
        progress.Items.Should().HaveCount(4);
        ch.Sent.Should().NotContain(s => s.RequestId == slow.RequestId || s.RequestId == C.RequestId);
    }
}
