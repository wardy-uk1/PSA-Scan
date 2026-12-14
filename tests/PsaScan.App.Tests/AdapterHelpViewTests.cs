using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PsaScan.Core.Adapters.UsbSerial;
using PsaScan.Presentation;
using PsaScan.Presentation.Adapters;
using static PsaScan.App.Tests.PageTestHelpers;

namespace PsaScan.App.Tests;

public class AdapterHelpViewTests
{
    internal sealed class FakeProbe : IUsbProbe
    {
        public FakeProbe(params DetectedAdapter[] adapters) => Adapters = adapters;
        public DetectedAdapter[] Adapters { get; set; }
        public Task<ProbeResult> ProbeAsync(CancellationToken ct) => Task.FromResult(new ProbeResult(Adapters, null));
    }

    internal sealed class FakeInstaller : IDriverInstaller
    {
        public Task<InstallResult> InstallAsync(IProgress<double>? progress, CancellationToken ct) =>
            Task.FromResult(new InstallResult(InstallOutcome.Installed, "ok"));
    }

    /// <summary>Reports 40 % then waits for its token to be cancelled (→ Cancelled).</summary>
    internal sealed class DownloadingInstaller : IDriverInstaller
    {
        public async Task<InstallResult> InstallAsync(IProgress<double>? progress, CancellationToken ct)
        {
            progress?.Report(0.4);
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { }
            return new InstallResult(InstallOutcome.Cancelled, "Install cancelled.");
        }
    }

    internal static readonly DetectedAdapter NoDriver =
        new(ChipFamily.Wch, "CH340/CH341", "1A86:7523", null, AdapterProblem.NoDriver, null);
    internal static readonly DetectedAdapter NoPermission =
        new(ChipFamily.Wch, "CH340/CH341", "1A86:7523", "ttyUSB0", AdapterProblem.NoPermission, "dialout");
    private static readonly DetectedAdapter Working =
        new(ChipFamily.Wch, "CH340/CH341", "1A86:7523", "COM3", AdapterProblem.Ok, null);

    internal static ShellViewModel Shell(IUsbProbe probe, List<string>? copied = null, IDriverInstaller? installer = null) => TestShell.Build(
        usbProbe: probe, installer: installer ?? new FakeInstaller(),
        copy: s => { copied?.Add(s); return Task.CompletedTask; },
        dispatch: a => Dispatcher.UIThread.Post(a));

    private static async Task CheckAsync(ShellViewModel shell)
    {
        await shell.AdapterHelp!.CheckCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Vehicle_note_hidden_when_no_issues()
    {
        var sink = new BindingErrorSink();
        var previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            var shell = Shell(new FakeProbe(Working));
            var window = ShowWindow(shell, "Vehicle");
            await CheckAsync(shell);
            Dispatcher.UIThread.RunJobs();

            shell.AdapterHelp!.CheckStatus.Should().Contain("looks fine");
            Find<ItemsControl>(window, "AdapterNotes").GetVisualDescendants().OfType<Views.AdapterIssueCard>().Should().BeEmpty();
            sink.Errors.Should().BeEmpty();
            window.Close();
        }
        finally { Logger.Sink = previous; }
    }

    [AvaloniaFact]
    public async Task Vehicle_note_shows_issue_title_and_install_button()
    {
        var sink = new BindingErrorSink();
        var previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            var shell = Shell(new FakeProbe(NoDriver));
            var window = ShowWindow(shell, "Vehicle");
            await CheckAsync(shell);

            Find<TextBlock>(window, "IssueTitle").Text.Should().Contain("CH340/CH341").And.Contain("no driver");
            Find<Button>(window, "InstallButton").IsEffectivelyVisible.Should().BeTrue();
            Find<TextBox>(window, "IssueCommand").IsEffectivelyVisible.Should().BeFalse("no command for the Windows driver");
            Find<ProgressBar>(window, "InstallProgress").IsEffectivelyVisible.Should().BeFalse();
            sink.Errors.Should().BeEmpty();
            window.Close();
        }
        finally { Logger.Sink = previous; }
    }

    [AvaloniaFact]
    public async Task Settings_check_button_shows_status()
    {
        var sink = new BindingErrorSink();
        var previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            var shell = Shell(new FakeProbe(Working));
            var window = ShowWindow(shell, "Settings");
            var status = Find<TextBlock>(window, "AdapterCheckStatus");
            status.IsEffectivelyVisible.Should().BeFalse("nothing checked yet");

            var button = Find<Button>(window, "CheckAdapterButton");
            button.Command!.Execute(null);
            await PumpUntil(() => status.IsEffectivelyVisible);

            status.IsEffectivelyVisible.Should().BeTrue();
            status.Text.Should().Contain("looks fine");
            sink.Errors.Should().BeEmpty();
            window.Close();
        }
        finally { Logger.Sink = previous; }
    }

    [AvaloniaFact]
    public async Task Copy_button_puts_command_on_clipboard()
    {
        var copied = new List<string>();
        var shell = Shell(new FakeProbe(NoPermission), copied);
        var window = ShowWindow(shell, "Settings");
        await CheckAsync(shell);

        var command = Find<TextBox>(window, "IssueCommand");
        command.Text.Should().Be("sudo usermod -aG dialout $USER");
        command.IsReadOnly.Should().BeTrue();
        Find<Button>(window, "CopyButton").Command!.Execute(null);
        await PumpUntil(() => copied.Count > 0);

        copied.Should().Equal("sudo usermod -aG dialout $USER");
        Find<Button>(window, "InstallButton").IsEffectivelyVisible.Should().BeFalse();
        window.Close();
    }

    private static async Task PumpUntil(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaTheory]
    [InlineData("Vehicle")]
    [InlineData("Settings")]
    public async Task Install_notice_shown_after_card_goes(string page)
    {
        var sink = new BindingErrorSink();
        var previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            var probe = new FakeProbe(NoDriver);
            var shell = Shell(probe);
            var window = ShowWindow(shell, page);
            Control pageView = page == "Vehicle"
                ? window.GetVisualDescendants().OfType<Views.VehiclePage>().Single()
                : window.GetVisualDescendants().OfType<Views.SettingsPage>().Single();
            var notice = Find<TextBlock>(pageView, "InstallNoticeText");
            notice.IsEffectivelyVisible.Should().BeFalse("no install yet");
            await CheckAsync(shell);

            probe.Adapters = new[] { Working };   // the driver worked: the card goes away
            Find<Button>(pageView, "InstallButton").Command!.Execute(null);
            await PumpUntil(() => shell.AdapterHelp!.InstallNotice == AdapterHelpViewModel.InstalledNotice);

            window.GetVisualDescendants().OfType<Views.AdapterIssueCard>().Should().BeEmpty();
            notice.IsEffectivelyVisible.Should().BeTrue();
            notice.Text.Should().Be("Driver installed. Unplug the adapter and plug it back in if it doesn't appear.");
            sink.Errors.Should().BeEmpty();
            window.Close();
        }
        finally { Logger.Sink = previous; }
    }

    [AvaloniaFact]
    public async Task Cancel_button_shown_while_downloading_and_cancels()
    {
        var sink = new BindingErrorSink();
        var previous = Logger.Sink;
        Logger.Sink = sink;
        try
        {
            var shell = Shell(new FakeProbe(NoDriver), installer: new DownloadingInstaller());
            var window = ShowWindow(shell, "Vehicle");
            await CheckAsync(shell);
            Control pageView = window.GetVisualDescendants().OfType<Views.VehiclePage>().Single();
            var cancel = Find<Button>(pageView, "CancelInstallButton");
            cancel.IsEffectivelyVisible.Should().BeFalse("nothing is downloading");

            Find<Button>(pageView, "InstallButton").Command!.Execute(null);
            await PumpUntil(() => cancel.IsEffectivelyVisible);
            cancel.IsEffectivelyVisible.Should().BeTrue();
            Find<ProgressBar>(pageView, "InstallProgress").IsEffectivelyVisible.Should().BeTrue();

            cancel.Command!.Execute(null);
            await PumpUntil(() => shell.AdapterHelp!.InstallNotice is not null);

            cancel.IsEffectivelyVisible.Should().BeFalse();
            Find<TextBlock>(pageView, "InstallNoticeText").Text.Should().Be("Install cancelled.");
            Find<Button>(pageView, "InstallButton").Command!.CanExecute(null).Should().BeTrue();
            sink.Errors.Should().BeEmpty();
            window.Close();
        }
        finally { Logger.Sink = previous; }
    }

    [AvaloniaFact]
    public void About_text_lists_what_PSA_Scan_does()
    {
        var shell = Shell(new FakeProbe());
        var window = ShowWindow(shell, "Settings");
        window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Should().Contain(
            "PSA Scan is free, open-source software (GPL-3.0) for reading and clearing fault codes, "
            + "viewing and recording live data, and fault snapshots.");
        window.Close();
    }
}
