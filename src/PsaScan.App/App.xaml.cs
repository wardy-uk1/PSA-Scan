using System.IO;
using System.IO.Ports;
using System.Windows;
using System.Windows.Threading;
using PsaScan.App.Services;
using PsaScan.Core.Database;
using PsaScan.Core.Logging;
using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Elm327;
using PsaScan.Core.Transport.Simulator;
using PsaScan.Presentation;

namespace PsaScan.App;

/// <summary>Composition root: loads the data files, builds the view-models and shows the main window.</summary>
public partial class App : Application
{
    private const string AppTitle = "PSA Scan";
    private const string DefaultWiFiHost = "192.168.0.10";

    private ShellViewModel? _shell;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var dataRoot = Path.Combine(AppContext.BaseDirectory, "data");
        VehicleDatabase database;
        DtcCatalog catalog;
        DocsSearchRules docsRules;
        try
        {
            database = VehicleDatabase.LoadFrom(dataRoot);
            catalog = DtcCatalog.LoadFolder(Path.Combine(dataRoot, "dtc"));
            docsRules = DocsSearchRules.Load(Path.Combine(dataRoot, "docs", "search-rules.json"));
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"PSA Scan could not load its data files, so it will close.\n\n{ex.Message}",
                AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var log = new TrafficLog();
        var saver = new WpfFileSaver();
        Action<Action> dispatch = action => Current.Dispatcher.Invoke(action);

        IDiagnosticChannel CreateChannel(ConnectionSettings s) => s.Kind switch
        {
            AdapterKind.Serial => new Elm327Channel(new SerialByteStream(
                string.IsNullOrWhiteSpace(s.PortName) ? throw new InvalidOperationException("Pick a COM port first.") : s.PortName,
                s.BaudRate)),
            AdapterKind.WiFi => new Elm327Channel(new TcpByteStream(
                string.IsNullOrWhiteSpace(s.Host) ? throw new InvalidOperationException("Enter the adapter's address first.") : s.Host,
                s.Port)),
            AdapterKind.Simulator => new SimulatorChannel(TrafficLog.FromJson(
                File.ReadAllText(Path.Combine(dataRoot, "recordings", "b78-demo.json")))),
            _ => throw new InvalidOperationException($"Unknown adapter type {s.Kind}."),
        };

        var connection = new ConnectionViewModel(database, log, CreateChannel, () => SerialPort.GetPortNames())
        {
            Host = DefaultWiFiHost,
        };
        var faults = new FaultsViewModel(connection, catalog, saver, Confirm, dispatch, docsRules);
        var logVm = new LogViewModel(log, saver, dispatch);
        var docs = new DocsViewModel(connection);
        _shell = new ShellViewModel(connection, faults, logVm, docs);

        var window = new MainWindow(_shell);
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shell?.Log.Dispose();
        base.OnExit(e);
    }

    private static bool Confirm(string message) =>
        System.Windows.MessageBox.Show(message, AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Question)
        == MessageBoxResult.Yes;

    private static void ShowUnexpected(Exception ex) =>
        System.Windows.MessageBox.Show(
            $"Something went wrong that PSA Scan did not expect:\n\n{ex.Message}\n\n" +
            "You can carry on, but if it keeps happening, save the log and report it.",
            AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ShowUnexpected(e.Exception);
        e.Handled = true;
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        var ex = e.Exception.InnerExceptions.Count == 1 ? e.Exception.InnerExceptions[0] : e.Exception;
        // Raised on the finalizer thread: show the message on the UI thread.
        Dispatcher.InvokeAsync(() => ShowUnexpected(ex));
    }
}
