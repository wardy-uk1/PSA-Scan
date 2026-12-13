using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PsaScan.Core.Adapters;
using PsaScan.Presentation.Adapters;
using PsaScan.Core.Database;
using PsaScan.Core.Logging;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Elm327;
using PsaScan.Core.Vehicle;

namespace PsaScan.Presentation;

public enum AdapterKind { Serial, WiFi, Simulator }

public record ConnectionSettings(AdapterKind Kind, string? PortName, string? Host, int Port = 35000, int BaudRate = 38400);

public partial class ConnectionViewModel : ObservableObject
{
    private readonly VehicleDatabase _database;
    private readonly TrafficLog _log;
    private readonly Func<ConnectionSettings, IDiagnosticChannel> _factory;
    private readonly Func<IEnumerable<string>> _listPorts;

    public ConnectionViewModel(
        VehicleDatabase database,
        TrafficLog log,
        Func<ConnectionSettings, IDiagnosticChannel> channelFactory,
        Func<IEnumerable<string>> listPorts,
        AdapterHelpViewModel? adapterHelp = null)
    {
        _listPorts = listPorts;
        AdapterHelp = adapterHelp;
        if (adapterHelp is not null) adapterHelp.RefreshPorts = () => { UpdatePorts(); return Task.CompletedTask; };
        _database = database;
        _log = log;
        _factory = channelFactory;
        Vehicles = database.Profiles;
        AvailablePorts = new ObservableCollection<string>(listPorts());
        PortName = AvailablePorts.FirstOrDefault();
    }

    public IReadOnlyList<VehicleProfile> Vehicles { get; }
    public ObservableCollection<string> AvailablePorts { get; }

    /// <summary>The adapter helper (shared with Settings); null when the app was built without one.</summary>
    public AdapterHelpViewModel? AdapterHelp { get; }

    /// <summary>
    /// Re-reads the serial port list (keeping the chosen port if it is still there) and re-checks the USB adapters,
    /// so the Vehicle page can say why a plugged-in adapter has no port. The check is skipped if a result under 5 s old exists.
    /// </summary>
    public void RefreshPorts()
    {
        UpdatePorts();
        if (AdapterHelp is { } help) _ = help.CheckIfStaleAsync();
    }

    private void UpdatePorts()
    {
        var ports = _listPorts().ToList();
        for (var i = AvailablePorts.Count - 1; i >= 0; i--)
            if (!ports.Contains(AvailablePorts[i])) AvailablePorts.RemoveAt(i);
        foreach (var p in ports)
            if (!AvailablePorts.Contains(p)) AvailablePorts.Add(p);
        if (PortName is null || !AvailablePorts.Contains(PortName)) PortName = AvailablePorts.FirstOrDefault();
    }

    /// <summary>Serial speeds offered for USB/Bluetooth adapters: 38400 (most clones) or 115200.</summary>
    public IReadOnlyList<int> BaudRates { get; } = new[] { 38400, 115200 };

    /// <summary>The channel the rest of the app uses (the raw channel wrapped in the shared traffic log).</summary>
    public IDiagnosticChannel? Channel { get; private set; }

    /// <summary>The unwrapped channel (Elm327Channel or SimulatorChannel); exposed for tests.</summary>
    public IDiagnosticChannel? RawChannel { get; private set; }

    [ObservableProperty] private AdapterKind adapterKind = AdapterKind.Serial;
    [ObservableProperty] private string? portName;
    [ObservableProperty] private string? host;
    [ObservableProperty] private int port = 35000;
    [ObservableProperty] private int baudRate = 38400;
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

    /// <summary>Call when the adapter was lost mid-operation: drops the connection so the user can reconnect.</summary>
    public async Task MarkAdapterLostAsync()
    {
        await CloseConnectionAsync();
        Status = "Adapter disconnected – reconnect";
    }

    /// <summary>True while a scan, clear or adapter test is using the connection.</summary>
    public bool IsOperationRunning => _operations.Count > 0;

    /// <summary>Bind the vehicle picker to this: the car cannot be changed mid-operation.</summary>
    public bool CanSelectVehicle => !IsOperationRunning;

    private readonly List<OperationScope> _operations = new();

    /// <summary>Marks an operation as running. Dispose the scope when it has finished; closing the connection cancels it and waits for that.</summary>
    public OperationScope BeginOperation()
    {
        var scope = new OperationScope(this);
        _operations.Add(scope);
        OperationsChanged();
        return scope;
    }

    private void OperationsChanged()
    {
        OnPropertyChanged(nameof(IsOperationRunning));
        OnPropertyChanged(nameof(CanSelectVehicle));
        DisconnectCommand.NotifyCanExecuteChanged();
        RunReliabilityTestCommand.NotifyCanExecuteChanged();
    }

    public sealed class OperationScope : IDisposable
    {
        private readonly ConnectionViewModel _owner;
        private readonly CancellationTokenSource _cts = new();
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal OperationScope(ConnectionViewModel owner) => _owner = owner;

        public CancellationToken Token => _cts.Token;
        public void Cancel() => _cts.Cancel();
        internal Task Completion => _done.Task;

        public void Dispose()
        {
            if (_done.Task.IsCompleted) return;
            _owner._operations.Remove(this);
            _owner.OperationsChanged();
            _done.TrySetResult();
            _cts.Dispose();
        }
    }

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        await CloseConnectionAsync();
        Status = "Connecting…";
        var settings = new ConnectionSettings(AdapterKind, PortName, Host, Port, BaudRate);
        IDiagnosticChannel? raw = null;
        LoggingChannel? logged = null;
        var adopted = false;
        try
        {
            raw = _factory(settings);
            logged = new LoggingChannel(raw, _log);
            await logged.OpenAsync(CancellationToken.None);
            string? foundVin = null;
            string? vinProblem = null;
            try
            {
                foundVin = await VinReader.ReadAsync(logged, CancellationToken.None);
            }
            catch (AdapterException ex)
            {
                // Some clones reject a setup command; reading must still be possible, so stay connected.
                vinProblem = ex.Message;
            }
            var match = foundVin is null ? null : _database.MatchVin(foundVin).FirstOrDefault();

            RawChannel = raw;
            Channel = logged;
            adopted = true;
            ReliabilityReport = null;
            Vin = foundVin;
            SelectedVehicle = match;
            IsConnected = true;
            Status = vinProblem is not null
                ? $"Connected – {raw.Description} (VIN not read: {vinProblem} – pick the car from the list)"
                : foundVin is null
                ? $"Connected – {raw.Description} (VIN not read – pick the car from the list)"
                : SelectedVehicle is null
                    ? $"Connected – {raw.Description} (car not recognised – pick it from the list)"
                    : $"Connected – {raw.Description}";
            OnPropertyChanged(nameof(Channel));
        }
        catch (Exception ex)
        {
            if (adopted) await CloseConnectionAsync();
            else if (logged is not null) await SafeDisposeAsync(logged);
            else if (raw is not null) await SafeDisposeAsync(raw);
            Status = $"Could not connect: {ex.Message}";
        }
    }

    private bool CanConnect() => !IsConnected;

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private async Task DisconnectAsync()
    {
        await CloseConnectionAsync();
        Status = "Disconnected";
    }

    private bool CanDisconnect() => IsConnected && !IsOperationRunning;

    [RelayCommand(CanExecute = nameof(CanRunReliabilityTest))]
    private async Task RunReliabilityTestAsync()
    {
        if (RawChannel is not Elm327Channel elm) return;
        OperationScope? scope = null;
        try
        {
            scope = BeginOperation();
            IsTesting = true;
            Status = "Testing adapter…";
            var report = await AdapterReliabilityTest.RunAsync(elm, scope.Token);
            if (!ReferenceEquals(RawChannel, elm)) return;   // connection was closed meanwhile
            ReliabilityReport = report;
            Status = report.Passed ? "Adapter test passed" : "Adapter test found problems";
        }
        catch (OperationCanceledException)
        {
            Status = "Adapter test cancelled";
        }
        catch (Exception ex)
        {
            Status = $"Adapter test could not finish: {ex.Message}";
        }
        finally
        {
            IsTesting = false;
            scope?.Dispose();
        }
        if (!elm.IsOpen && ReferenceEquals(RawChannel, elm)) await MarkAdapterLostAsync();
    }

    private bool CanRunReliabilityTest() => IsConnected && RawChannel is Elm327Channel && !IsTesting && !IsOperationRunning;

    /// <summary>Cancels any running operation, waits for it to finish, then drops and disposes the connection.</summary>
    public async Task CloseConnectionAsync()
    {
        var running = _operations.ToList();
        foreach (var op in running) op.Cancel();
        foreach (var op in running) await op.Completion;

        var old = Channel;
        Channel = null;
        RawChannel = null;
        Vin = null;
        SelectedVehicle = null;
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
