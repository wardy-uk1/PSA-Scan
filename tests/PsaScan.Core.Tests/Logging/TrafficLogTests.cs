using FluentAssertions;
using PsaScan.Core.Logging;

namespace PsaScan.Core.Tests.Logging;

public class TrafficLogTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Add_RaisesEventAndStores()
    {
        var log = new TrafficLog();
        var raised = new List<TrafficEntry>();
        log.EntryAdded += raised.Add;
        var entry = new TrafficEntry(T0, TrafficDirection.Info, 0x752, new byte[] { 0x3E }, "ping");

        log.Add(entry);

        log.Entries.Should().ContainSingle().Which.Should().BeSameAs(entry);
        raised.Should().ContainSingle().Which.Should().BeSameAs(entry);
    }

    [Fact]
    public void Json_RoundTrips_WithHexData()
    {
        var log = new TrafficLog();
        log.Add(new(T0, TrafficDirection.Request, 0x752, new byte[] { 0x19, 0x02, 0x09 }, null));
        log.Add(new(T0.AddSeconds(1), TrafficDirection.Error, 0x7E8, Array.Empty<byte>(), "timeout"));

        var json = log.ToJson();
        json.Should().Contain("\"19 02 09\"").And.Contain("\"752\"");

        var back = TrafficLog.FromJson(json).Entries;
        back.Should().HaveCount(2);
        back[0].Data.Should().Equal(0x19, 0x02, 0x09);
        back[0].CanId.Should().Be(0x752);
        back[0].Direction.Should().Be(TrafficDirection.Request);
        back[0].Time.Should().Be(T0);
        back[0].Note.Should().BeNull();
        back[1].Data.Should().BeEmpty();
        back[1].Note.Should().Be("timeout");
    }

    [Fact]
    public void CanId_IsWrittenAsThreeDigitUpperHex()
    {
        var log = new TrafficLog();
        log.Add(new(T0, TrafficDirection.Response, 0x0A, new byte[] { 0xAB }, null));
        log.ToJson().Should().Contain("\"00A\"").And.Contain("\"AB\"");
    }

    [Fact]
    public void SaveTo_WritesJsonThatCanBeReloaded()
    {
        var path = Path.Combine(Path.GetTempPath(), $"psascan-{Guid.NewGuid():N}.json");
        try
        {
            var log = new TrafficLog();
            log.Add(new(T0, TrafficDirection.Request, 0x7E0, new byte[] { 0x22, 0xF1, 0x90 }, null));
            log.SaveTo(path);
            TrafficLog.FromJson(File.ReadAllText(path)).Entries.Single().Data.Should().Equal(0x22, 0xF1, 0x90);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Entries_IsASnapshot_AndAddIsThreadSafe()
    {
        var log = new TrafficLog();
        log.Add(new(T0, TrafficDirection.Info, 1, Array.Empty<byte>(), null));
        var snapshot = log.Entries;
        log.Add(new(T0, TrafficDirection.Info, 2, Array.Empty<byte>(), null));
        snapshot.Should().HaveCount(1);

        const int perThread = 500;
        var writers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < perThread; i++)
                log.Add(new(T0, TrafficDirection.Info, 3, Array.Empty<byte>(), null));
        })).ToArray();
        var reader = Task.Run(() => { while (!writers.All(w => w.IsCompleted)) _ = log.Entries.Count; });
        await Task.WhenAll(writers.Append(reader));

        log.Entries.Should().HaveCount(2 + 4 * perThread);
    }
}
