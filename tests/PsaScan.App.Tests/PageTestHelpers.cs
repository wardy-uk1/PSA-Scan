using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PsaScan.App.Views;
using PsaScan.Presentation;

namespace PsaScan.App.Tests;

internal static class PageTestHelpers
{
    public static MainWindow ShowWindow(ShellViewModel shell, string page)
    {
        var window = new MainWindow(shell);
        window.Show();
        Go(window, shell, page);
        return window;
    }

    public static void Go(Window window, ShellViewModel shell, string page)
    {
        shell.SelectedNav = shell.NavItems.Single(n => n.Title == page);
        Dispatcher.UIThread.RunJobs();
    }

    public static T Find<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    public static async Task ConnectSimulatorAsync(ShellViewModel shell)
    {
        shell.Connection.AdapterKind = AdapterKind.Simulator;
        await shell.Connection.ConnectCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
    }
}
