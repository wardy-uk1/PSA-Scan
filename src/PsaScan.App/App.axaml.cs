using System.IO.Ports;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using PsaScan.App.Services;
using PsaScan.App.Views;
using PsaScan.Presentation;

namespace PsaScan.App;

/// <summary>Starts the app: builds the view-models via <see cref="CompositionRoot"/> and shows the main window.</summary>
public partial class App : Application
{
    private ShellViewModel? _shell;
    private DialogService? _dialogs;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Headless tests have no desktop lifetime: they build their own windows.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            Start(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        MainWindow? window = null;
        var dialogs = _dialogs = new DialogService(() => window);
        Dispatcher.UIThread.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            _shell = CompositionRoot.Build(
                Path.Combine(AppContext.BaseDirectory, "data"),
                new AvaloniaFileSaver(() => window),
                dialogs.ConfirmAsync,
                action => Dispatcher.UIThread.Invoke(action),
                () => SerialPort.GetPortNames());
        }
        catch (Exception ex)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.UIThread.Post(async () =>
            {
                await dialogs.ShowErrorAsync($"PSA Scan could not load its data files, so it will close.\n\n{ex.Message}");
                desktop.Shutdown(1);
            });
            return;
        }

        window = new MainWindow(_shell);
        desktop.MainWindow = window;
        desktop.Exit += (_, _) =>
        {
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
            _shell?.Log.Dispose();
        };
    }

    private static string Unexpected(Exception ex) =>
        $"Something went wrong that PSA Scan did not expect:\n\n{ex.Message}\n\n" +
        "You can carry on, but if it keeps happening, save the log and report it.";

    private void OnUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        _ = _dialogs?.ShowErrorAsync(Unexpected(e.Exception));
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        var ex = e.Exception.InnerExceptions.Count == 1 ? e.Exception.InnerExceptions[0] : e.Exception;
        // Raised on the finalizer thread: show the message on the UI thread.
        Dispatcher.UIThread.Post(() => _ = _dialogs?.ShowErrorAsync(Unexpected(ex)));
    }
}
