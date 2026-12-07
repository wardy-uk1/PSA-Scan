using System.Diagnostics;
using Avalonia.Controls;
using PsaScan.App.Views;

namespace PsaScan.App.Services;

/// <summary>Shows the Yes/No confirmation and error boxes, over the main window when it is open.</summary>
public sealed class DialogService
{
    private readonly Func<Window?> _owner;
    private bool _errorOpen;

    public DialogService(Func<Window?> owner) => _owner = owner;

    /// <summary>Asks a Yes/No question. True only if the user picks Yes.</summary>
    public Task<bool> ConfirmAsync(string message) =>
        ShowAsync(new ConfirmDialog(message, ConfirmDialog.Kind.YesNo));

    /// <summary>
    /// Shows an error with an OK button. While one error box is open, further errors are only
    /// written to the trace log, so a fault that repeats cannot flood the screen with pop-ups.
    /// </summary>
    public async Task ShowErrorAsync(string message)
    {
        if (_errorOpen)
        {
            Trace.TraceError($"PSA Scan error (not shown, another error box is open): {message}");
            return;
        }
        _errorOpen = true;
        try
        {
            await ShowAsync(new ConfirmDialog(message, ConfirmDialog.Kind.Error));
        }
        finally
        {
            _errorOpen = false;
        }
    }

    private async Task<bool> ShowAsync(ConfirmDialog dialog)
    {
        var owner = _owner();
        if (owner is { IsVisible: true })
            return await dialog.ShowDialog<bool>(owner);

        // No main window yet (e.g. a startup failure): show it on its own and wait for it to close.
        var closed = new TaskCompletionSource();
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.Show();
        await closed.Task;
        return dialog.Result;
    }
}
