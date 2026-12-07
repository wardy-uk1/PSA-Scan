using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.Threading;
using PsaScan.Core.Database;
using PsaScan.Presentation;
using static PsaScan.App.Tests.PageTestHelpers;

namespace PsaScan.App.Tests;

public class VehiclePageTests
{
    [AvaloniaFact]
    public async Task Vehicle_SimulatorConnect_ShowsVinAndSelectsB78()
    {
        var shell = TestShell.Build();
        var window = ShowWindow(shell, "Vehicle");

        // Pick Simulator in the adapter list, then press Connect.
        var kinds = Find<ComboBox>(window, "AdapterTypeCombo");
        kinds.SelectedItem = AdapterKind.Simulator;
        Dispatcher.UIThread.RunJobs();
        shell.Connection.AdapterKind.Should().Be(AdapterKind.Simulator);

        await shell.Connection.ConnectCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Find<TextBlock>(window, "VinText").Text.Should().NotBeNullOrWhiteSpace().And.NotBe("Not read yet");
        ((VehicleProfile)Find<ComboBox>(window, "VehicleCombo").SelectedItem!).Name.Should().Contain("B78");
        Find<TextBlock>(window, "ChipText").Text.Should().Be("Connected – Simulator");
        // Adapter settings are locked while connected.
        kinds.IsEffectivelyEnabled.Should().BeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public void Vehicle_NoPorts_ShowsHelpText()
    {
        var shell = TestShell.Build();
        var window = ShowWindow(shell, "Vehicle");

        var help = Find<TextBlock>(window, "NoPortsHelp");
        help.IsEffectivelyVisible.Should().BeTrue();
        help.Text.Should().Be("No serial ports found – plug in the adapter (Linux: add yourself to the dialout group)");
        window.Close();
    }

    [AvaloniaFact]
    public void Vehicle_SerialFieldsOnlyForSerial()
    {
        var shell = TestShell.Build();
        var window = ShowWindow(shell, "Vehicle");
        var serial = Find<StackPanel>(window, "SerialFields");
        var wifi = Find<StackPanel>(window, "WifiFields");

        shell.Connection.AdapterKind = AdapterKind.Serial;
        Dispatcher.UIThread.RunJobs();
        serial.IsEffectivelyVisible.Should().BeTrue();
        wifi.IsEffectivelyVisible.Should().BeFalse();

        shell.Connection.AdapterKind = AdapterKind.Simulator;
        Dispatcher.UIThread.RunJobs();
        serial.IsEffectivelyVisible.Should().BeFalse();
        wifi.IsEffectivelyVisible.Should().BeFalse();

        shell.Connection.AdapterKind = AdapterKind.WiFi;
        Dispatcher.UIThread.RunJobs();
        serial.IsEffectivelyVisible.Should().BeFalse();
        wifi.IsEffectivelyVisible.Should().BeTrue();
        Find<TextBox>(window, "HostBox").Text.Should().Be(CompositionRoot.DefaultWiFiHost);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Vehicle_NoBindingErrors_AfterConnectAndDisconnect()
    {
        var sink = new BindingErrorSink();
        var previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            var shell = TestShell.Build();
            var window = ShowWindow(shell, "Vehicle");
            await ConnectSimulatorAsync(shell);
            await shell.Connection.DisconnectCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            window.Close();
        }
        finally
        {
            Logger.Sink = previous;
        }
        sink.Errors.Should().BeEmpty();
    }
}
