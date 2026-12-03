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
}
