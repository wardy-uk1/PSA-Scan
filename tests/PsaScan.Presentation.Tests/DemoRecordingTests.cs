using FluentAssertions;
using PsaScan.Core.Database;
using PsaScan.Core.Logging;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Simulator;

namespace PsaScan.Presentation.Tests;

/// <summary>Checks that the shipped simulator demo (data/recordings/b78-demo.json) drives every fault status.</summary>
public class DemoRecordingTests
{
    private static readonly string DataRoot = Path.Combine(AppContext.BaseDirectory, "data");
    private static readonly string RecordingPath = Path.Combine(DataRoot, "recordings", "b78-demo.json");

    private static (ConnectionViewModel Connection, FaultsViewModel Faults) Build()
    {
        var database = VehicleDatabase.LoadFrom(DataRoot);
        // Same as the app: every fault code list in data/dtc.
        var catalog = DtcCatalog.LoadFolder(Path.Combine(DataRoot, "dtc"));
        var log = new TrafficLog();
        Func<ConnectionSettings, IDiagnosticChannel> factory = s => s.Kind == AdapterKind.Simulator
            ? new SimulatorChannel(TrafficLog.FromJson(File.ReadAllText(RecordingPath)))
            : throw new InvalidOperationException("Only the simulator is available in tests.");
        var connection = new ConnectionViewModel(database, log, factory, () => Array.Empty<string>())
        {
            AdapterKind = AdapterKind.Simulator,
        };
        var faults = new FaultsViewModel(connection, catalog, new FakeFileSaver(), _ => Task.FromResult(true), a => a());
        return (connection, faults);
    }

    [Fact]
    public void Recording_IsValidTrafficLogJson()
    {
        var log = TrafficLog.FromJson(File.ReadAllText(RecordingPath));

        log.Entries.Should().NotBeEmpty();
        log.Entries.Should().OnlyContain(e => e.Direction == TrafficDirection.Request || e.Direction == TrafficDirection.Response);
    }

    [Fact]
    public async Task Simulator_ReadsVinAndSelectsB78()
    {
        var (connection, _) = Build();

        await connection.ConnectCommand.ExecuteAsync(null);

        connection.IsConnected.Should().BeTrue();
        connection.Vin.Should().NotBeNull().And.StartWith("VF7").And.HaveLength(17);
        connection.SelectedVehicle.Should().NotBeNull();
        connection.SelectedVehicle!.Id.Should().Be("citroen-c4-picasso-b78");
        connection.Status.Should().Be("Connected – Simulator");
    }

    [Fact]
    public async Task ScanAll_ExercisesEveryStatus()
    {
        var (connection, faults) = Build();
        await connection.ConnectCommand.ExecuteAsync(null);

        await faults.ScanAllCommand.ExecuteAsync(null);

        var engine = faults.Modules.Single(m => m.Module.Id == "engine");
        engine.StatusText.Should().Be("1 fault(s)");
        var p2463 = engine.Faults.Should().ContainSingle().Which;
        p2463.Dtc.Code.Should().Be("P2463");
        p2463.Dtc.IsCurrent.Should().BeTrue();
        p2463.Dtc.IsStored.Should().BeTrue();
        p2463.Description.Should().Be("Diesel particulate filter clogged with soot");

        faults.Modules.Single(m => m.Module.Id == "bsi").StatusText.Should().Be("No faults");

        var abs = faults.Modules.Single(m => m.Module.Id == "abs-esp");
        abs.StatusText.Should().Be("1 fault(s)");
        abs.Faults.Should().ContainSingle().Which.Dtc.Code.Should().Be("C1A02");

        var others = faults.Modules.Where(m => m.Module.Id is not ("engine" or "bsi" or "abs-esp")).ToList();
        others.Should().NotBeEmpty();
        others.Should().OnlyContain(m => m.StatusText == "No response");
        faults.Status.Should().Be("Scan finished – 2 module(s) with faults");
    }

    [Fact]
    public async Task ClearAll_IsAcceptedAndRescanShowsTheSameFaults()
    {
        var (connection, faults) = Build();
        await connection.ConnectCommand.ExecuteAsync(null);

        await faults.ClearAllCommand.ExecuteAsync(null);

        faults.Modules.Single(m => m.Module.Id == "engine").StatusText.Should().Be("1 fault(s)");
        faults.Modules.Single(m => m.Module.Id == "bsi").StatusText.Should().Be("No faults");
        faults.Modules.Single(m => m.Module.Id == "abs-esp").StatusText.Should().Be("1 fault(s)");
        faults.Status.Should().Be("Cleared and rescanned – 2 module(s) with faults");
    }
}
