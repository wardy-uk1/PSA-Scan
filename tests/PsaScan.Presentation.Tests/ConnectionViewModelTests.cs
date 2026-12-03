using FluentAssertions;
using PsaScan.Core.Transport;
using PsaScan.Presentation;

namespace PsaScan.Presentation.Tests;

public class ConnectionViewModelTests
{
    [Fact]
    public async Task Connect_Simulator_ReadsVinAndSelectsB78()
    {
        using var rig = new Rig(realDatabase: true);
        var vm = rig.Connection;
        vm.AdapterKind = AdapterKind.Simulator;

        await vm.ConnectCommand.ExecuteAsync(null);

        vm.IsConnected.Should().BeTrue();
        vm.Vin.Should().Be(Rig.Vin);
        vm.SelectedVehicle!.Id.Should().Be("citroen-c4-picasso-b78");
        vm.Status.Should().Be("Connected – Simulator");
        vm.RunReliabilityTestCommand.CanExecute(null).Should().BeFalse();
        rig.Log.Entries.Should().NotBeEmpty("the channel is wrapped in the shared log");
        vm.Channel.Should().BeOfType<LoggingChannel>();
        vm.RawChannel.Should().BeSameAs(((LoggingChannel)vm.Channel!).Inner);
    }

    [Fact]
    public async Task Connect_Failure_ShowsStatusAndStaysDisconnected()
    {
        using var rig = new Rig(factory: _ => throw new AdapterException("COM3 is busy"));

        await rig.Connection.ConnectCommand.ExecuteAsync(null);

        rig.Connection.IsConnected.Should().BeFalse();
        rig.Connection.Status.Should().Contain("COM3 is busy");
        rig.Connection.Channel.Should().BeNull();
    }

    [Fact]
    public async Task Connect_VinReadAdapterError_StaysConnectedWithoutVin()
    {
        Rig? rig = null;
        rig = new Rig(factory: _ => new FlakyChannel(new PsaScan.Core.Transport.Simulator.SimulatorChannel(rig!.Recording))
        {
            SendError = new AdapterException("CAN ERROR")
        });
        using var _ = rig;

        await rig.Connection.ConnectCommand.ExecuteAsync(null);

        rig.Connection.IsConnected.Should().BeTrue();
        rig.Connection.Channel.Should().NotBeNull();
        rig.Connection.Vin.Should().BeNull();
        rig.Connection.Status.Should().Be("Connected – Simulator (VIN not read: CAN ERROR – pick the car from the list)");
    }

    [Theory]
    [InlineData(null, 38400)]
    [InlineData(115200, 115200)]
    public async Task Connect_PassesChosenBaudRate(int? chosen, int expected)
    {
        ConnectionSettings? seen = null;
        Rig? rig = null;
        rig = new Rig(factory: s => { seen = s; return new PsaScan.Core.Transport.Simulator.SimulatorChannel(rig!.Recording); });
        using var _ = rig;
        rig.Connection.BaudRates.Should().Equal(38400, 115200);
        if (chosen is int b) rig.Connection.BaudRate = b;

        await rig.Connection.ConnectCommand.ExecuteAsync(null);

        seen!.BaudRate.Should().Be(expected);
    }

    [Fact]
    public async Task Disconnect_ClearsVin()
    {
        using var rig = new Rig();
        await rig.Connection.ConnectCommand.ExecuteAsync(null);
        await rig.Connection.DisconnectCommand.ExecuteAsync(null);

        rig.Connection.IsConnected.Should().BeFalse();
        rig.Connection.Vin.Should().BeNull();
        rig.Connection.ReliabilityReport.Should().BeNull();
    }

    [Fact]
    public void AvailablePorts_ComeFromInjectedLister()
    {
        using var rig = new Rig();
        rig.Connection.AvailablePorts.Should().Equal("COM3", "COM4");
    }

    [Fact]
    public async Task Reconnect_UnrecognisedCar_ClearsPreviousSelection()
    {
        Rig? rig = null;
        var calls = 0;
        rig = new Rig(realDatabase: true, factory: _ =>
        {
            if (++calls == 1) return new PsaScan.Core.Transport.Simulator.SimulatorChannel(rig!.Recording);
            var other = new PsaScan.Core.Logging.TrafficLog();
            var vin = System.Text.Encoding.ASCII.GetBytes("WVWZZZ1JZ3W386752");
            other.Add(new PsaScan.Core.Logging.TrafficEntry(DateTimeOffset.UnixEpoch, PsaScan.Core.Logging.TrafficDirection.Request, 0x7E0, new byte[] { 0x09, 0x02 }, null));
            other.Add(new PsaScan.Core.Logging.TrafficEntry(DateTimeOffset.UnixEpoch, PsaScan.Core.Logging.TrafficDirection.Response, 0x7E8, new byte[] { 0x49, 0x02, 0x01 }.Concat(vin).ToArray(), null));
            return new PsaScan.Core.Transport.Simulator.SimulatorChannel(other);
        });
        using var _ = rig;
        var vm = rig.Connection;

        await vm.ConnectCommand.ExecuteAsync(null);
        vm.SelectedVehicle.Should().NotBeNull();
        await vm.DisconnectCommand.ExecuteAsync(null);
        vm.SelectedVehicle.Should().BeNull();

        await vm.ConnectCommand.ExecuteAsync(null);

        vm.IsConnected.Should().BeTrue();
        vm.SelectedVehicle.Should().BeNull();
        vm.Status.Should().Contain("pick it from the list");
    }

    private static Rig ElmRig(FakeElmStream stream, out Func<PsaScan.Core.Transport.Elm327.Elm327Channel?> made)
    {
        PsaScan.Core.Transport.Elm327.Elm327Channel? elm = null;
        made = () => elm;
        return new Rig(factory: _ => elm = new PsaScan.Core.Transport.Elm327.Elm327Channel(stream, TimeSpan.Zero));
    }

    [Fact]
    public async Task ReliabilityTest_AdapterLost_SurfacesDisconnect()
    {
        var stream = new FakeElmStream();
        using var rig = ElmRig(stream, out _);
        await rig.Connection.ConnectCommand.ExecuteAsync(null);
        rig.Connection.IsConnected.Should().BeTrue();
        rig.Connection.RunReliabilityTestCommand.CanExecute(null).Should().BeTrue();

        stream.Unplug = true;
        await rig.Connection.RunReliabilityTestCommand.ExecuteAsync(null);

        rig.Connection.IsConnected.Should().BeFalse();
        rig.Connection.Status.Should().Be("Adapter disconnected – reconnect");
        rig.Connection.ConnectCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task ReliabilityTest_DisabledWhileAnotherOperationRuns()
    {
        var stream = new FakeElmStream();
        using var rig = ElmRig(stream, out _);
        await rig.Connection.ConnectCommand.ExecuteAsync(null);
        rig.Connection.RunReliabilityTestCommand.CanExecute(null).Should().BeTrue();

        var changed = 0;
        rig.Connection.RunReliabilityTestCommand.CanExecuteChanged += (_, _) => changed++;
        using (rig.Connection.BeginOperation())
        {
            rig.Connection.RunReliabilityTestCommand.CanExecute(null).Should().BeFalse();
        }
        rig.Connection.RunReliabilityTestCommand.CanExecute(null).Should().BeTrue();
        changed.Should().BeGreaterThanOrEqualTo(2);
    }
}
