using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PsaScan.Core.Adapters;
using PsaScan.Core.Database;
using PsaScan.Core.Logging;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Elm327;
using PsaScan.Core.Vehicle;

namespace PsaScan.Presentation;

public enum AdapterKind { Serial, WiFi, Simulator }

public record ConnectionSettings(AdapterKind Kind, string? PortName, string? Host, int Port = 35000);

public partial class ConnectionViewModel : ObservableObject
{
    private readonly VehicleDatabase _database;
    private readonly TrafficLog _log;
    private readonly Func<ConnectionSettings, IDiagnosticChannel> _factory;

    public ConnectionViewModel(
        VehicleDatabase database,
        TrafficLog log,
        Func<ConnectionSettings, IDiagnosticChannel> channelFactory,
        Func<IEnumerable<string>> listPorts)
    {
        _database = database;
        _log = log;
        _factory = channelFactory;
        Vehicles = database.Profiles;
        AvailablePorts = new ObservableCollection<string>(listPorts());
        PortName = AvailablePorts.FirstOrDefault();
    }

    public IReadOnlyList<VehicleProfile> Vehicles { get; }
    public ObservableCollection<string> AvailablePorts { get; }

    /// <summary>The channel the rest of the app uses (the raw channel wrapped in the shared traffic log).</summary>
    public IDiagnosticChannel? Channel { get; private set; }

    /// <summary>The unwrapped channel (Elm327Channel or SimulatorChannel); exposed for tests.</summary>
    public IDiagnosticChannel? RawChannel { get; private set; }

    [ObservableProperty] private AdapterKind adapterKind = AdapterKind.Serial;
    [ObservableProperty] private string? portName;
    [ObservableProperty] private string? host;
    [ObservableProperty] private int port = 35000;
    [ObservableProperty] private bool isConnected;
    [ObservableProperty] private string status = "Not connected";
    [ObservableProperty] private string? vin;
    [ObservableProperty] private VehicleProfile? selectedVehicle;
    [ObservableProperty] private ReliabilityReport? reliabilityReport;
    [ObservableProperty] private bool isTesting;

    partial void OnIsConnectedChanged(bool value)
    {
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        RunReliabilityTestCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsTestingChanged(bool value) => RunReliabilityTestCommand.NotifyCanExecuteChanged();

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        await CloseAsync();
        Status = "Connecting…";
        var settings = new ConnectionSettings(AdapterKind, PortName, Host, Port);
        IDiagnosticChannel? raw = null;
        LoggingChannel? logged = null;
        string? foundVin = null;
        try
        {
            raw = _factory(settings);
            logged = new LoggingChannel(raw, _log);
            await logged.OpenAsync(CancellationToken.None);
            foundVin = await VinReader.ReadAsync(logged, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Status = $"Could not connect: {ex.Message}";
            if (logged is not null) await SafeDisposeAsync(logged);
            else if (raw is not null) await SafeDisposeAsync(raw);
            return;
        }

        RawChannel = raw;
        Channel = logged;
        ReliabilityReport = null;
        Vin = foundVin;
        if (foundVin is not null)
            SelectedVehicle = _database.MatchVin(foundVin).FirstOrDefault();
        IsConnected = true;
        Status = foundVin is null
            ? $"Connected – {raw.Description} (VIN not read – pick the car from the list)"
            : SelectedVehicle is null
                ? $"Connected – {raw.Description} (car not recognised – pick it from the list)"
                : $"Connected – {raw.Description}";
        OnPropertyChanged(nameof(Channel));
    }

    private bool CanConnect() => !IsConnected;

    [RelayCommand(CanExecute = nameof(IsConnected))]
    private async Task DisconnectAsync()
    {
        await CloseAsync();
        Status = "Disconnected";
    }

    [RelayCommand(CanExecute = nameof(CanRunReliabilityTest))]
    private async Task RunReliabilityTestAsync()
    {
        if (RawChannel is not Elm327Channel elm) return;
        IsTesting = true;
        Status = "Testing adapter…";
        try
        {
            ReliabilityReport = await AdapterReliabilityTest.RunAsync(elm, CancellationToken.None);
            Status = ReliabilityReport.Passed ? "Adapter test passed" : "Adapter test found problems";
        }
        catch (Exception ex)
        {
            Status = $"Adapter test could not finish: {ex.Message}";
        }
        finally
        {
            IsTesting = false;
        }
    }

    private bool CanRunReliabilityTest() => IsConnected && RawChannel is Elm327Channel && !IsTesting;

    private async Task CloseAsync()
    {
        var old = Channel;
        Channel = null;
        RawChannel = null;
        Vin = null;
        ReliabilityReport = null;
        IsConnected = false;
        OnPropertyChanged(nameof(Channel));
        if (old is not null) await SafeDisposeAsync(old);
    }

    private static async Task SafeDisposeAsync(IAsyncDisposable ch)
    {
        try { await ch.DisposeAsync(); }
        catch (Exception) { /* closing a dead connection must not throw at the user */ }
    }
}
