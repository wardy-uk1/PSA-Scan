using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static PsaScan.App.Tests.PageTestHelpers;

namespace PsaScan.App.Tests;

public class LogPageTests
{
    [AvaloniaFact]
    public async Task Log_ShowsTrafficAfterConnect()
    {
        var shell = TestShell.Build();
        var window = ShowWindow(shell, "Log");
        await ConnectSimulatorAsync(shell);

        var list = Find<ListBox>(window, "LogList");
        list.ItemCount.Should().BeGreaterThanOrEqualTo(2);
        var first = (Control)list.ContainerFromIndex(0)!;
        var text = string.Join(" ", first.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        text.Should().Contain("7E0").And.Contain("09 02");
        text.Should().Contain("→");
        window.Close();
    }

    [AvaloniaFact]
    public async Task VehicleAndLog_NoBindingErrors()
    {
        var sink = new BindingErrorSink();
        var previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            var shell = TestShell.Build();
            var window = ShowWindow(shell, "Vehicle");
            await ConnectSimulatorAsync(shell);
            Go(window, shell, "Log");
            Go(window, shell, "Vehicle");
            Go(window, shell, "Log");
            window.Close();
        }
        finally
        {
            Logger.Sink = previous;
        }
        sink.Errors.Should().BeEmpty();
    }
}
