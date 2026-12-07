using Avalonia.Controls;
using PsaScan.Presentation;

namespace PsaScan.App.Views;

public partial class MainWindow : Window
{
    /// <summary>The longest we wait for the adapter to close before closing the window anyway.</summary>
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(3);

    private ShellViewModel? _shell;
    private bool _closeStarted;

    /// <summary>For the XAML designer only; the app uses <see cref="MainWindow(ShellViewModel)"/>.</summary>
    public MainWindow() => InitializeComponent();

    public MainWindow(ShellViewModel shell)
    {
        InitializeComponent();
        DataContext = _shell = shell;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // First close request: hold the window open while the connection shuts down cleanly (at most
        // 3 seconds), then close for real. A second request while that runs goes straight through.
        if (!_closeStarted && _shell is not null)
        {
            _closeStarted = true;
            e.Cancel = true;
            _ = CloseAfterDisconnectAsync(_shell);
            return;
        }
        base.OnClosing(e);
    }

    private async Task CloseAfterDisconnectAsync(ShellViewModel shell)
    {
        try
        {
            var close = shell.Connection.CloseConnectionAsync();
            // Always observe a fault, even one that happens after the timeout (or before we get here).
            _ = close.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            await Task.WhenAny(close, Task.Delay(CloseTimeout));
        }
        catch (Exception)
        {
            // Shutting down: nothing useful to tell the user.
        }
        // The user may have forced the window shut meanwhile.
        if (IsVisible) Close();
    }
}
