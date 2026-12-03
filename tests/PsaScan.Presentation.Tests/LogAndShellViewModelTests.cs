using FluentAssertions;
using PsaScan.Core.Logging;
using PsaScan.Presentation;

namespace PsaScan.Presentation.Tests;

public class LogAndShellViewModelTests
{
    [Fact]
    public async Task Log_ShowsEntriesAsTheyArrive()
    {
        using var rig = new Rig();
        rig.LogVm.Entries.Should().BeEmpty();

        rig.Log.Add(new TrafficEntry(DateTimeOffset.UnixEpoch, TrafficDirection.Info, 0, Array.Empty<byte>(), "hello"));

        rig.LogVm.Entries.Should().ContainSingle().Which.Note.Should().Be("hello");

        await rig.LogVm.SaveCommand.ExecuteAsync(null);
        rig.Saver.Saved.Should().ContainSingle().Which.Name.Should().MatchRegex(@"^psa-scan-log-\d{8}-\d{4}\.json$");
        rig.Saver.Saved[0].Content.Should().Be(rig.Log.ToJson());

        rig.LogVm.Dispose();
        rig.Log.Add(new TrafficEntry(DateTimeOffset.UnixEpoch, TrafficDirection.Info, 0, Array.Empty<byte>(), "later"));
        rig.LogVm.Entries.Should().HaveCount(1);
    }

    [Fact]
    public void Shell_LaterFeaturesDisabled()
    {
        using var rig = new Rig();
        var shell = new ShellViewModel(rig.Connection, rig.Faults, rig.LogVm);

        shell.NavItems.Select(n => n.Title).Should().Equal("Vehicle", "Faults", "Live data", "Coding", "Service", "Log", "Settings");
        foreach (var t in new[] { "Live data", "Coding", "Service" })
        {
            var item = shell.NavItems.Single(n => n.Title == t);
            item.IsEnabled.Should().BeFalse();
            item.ToolTip.Should().Be("Coming in a later version");
        }
        shell.NavItems.Where(n => n.IsEnabled).Should().HaveCount(4);
    }
}
