using FluentAssertions;
using PsaScan.Core.Adapters.UsbSerial;
using PsaScan.Presentation.Adapters;

namespace PsaScan.Presentation.Tests;

public class AdapterHelpViewModelTests
{
    private sealed class FakeProbe : IUsbProbe
    {
        public int Calls;
        public ProbeResult Result = new(Array.Empty<DetectedAdapter>(), null);
        public TaskCompletionSource? Gate;
        public async Task<ProbeResult> ProbeAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            if (Gate is { } g) await g.Task;
            return Result;
        }
    }

    private sealed class FakeInstaller : IDriverInstaller
    {
        public int Calls;
        public InstallResult Result = new(InstallOutcome.Installed, "Driver installed. Unplug the adapter and plug it back in.");
        public Task<InstallResult> InstallAsync(IProgress<double>? progress, CancellationToken ct)
        {
            Calls++;
            progress?.Report(0.5);
            return Task.FromResult(Result);
        }
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan t) => _now += t;
    }

    private static DetectedAdapter Ad(ChipFamily f, string chip, AdapterProblem p, string? port = null, string? detail = null) =>
        new(f, chip, "1A86:7523", port, p, detail);

    private static (AdapterHelpViewModel Vm, FakeProbe Probe, FakeInstaller Installer, List<string> Copied, List<string> Opened, Clock Clock)
        Make(params DetectedAdapter[] found)
    {
        var probe = new FakeProbe { Result = new ProbeResult(found, null) };
        var installer = new FakeInstaller();
        var copied = new List<string>();
        var opened = new List<string>();
        var clock = new Clock();
        var vm = new AdapterHelpViewModel(probe, installer, s => { copied.Add(s); return Task.CompletedTask; },
            s => { opened.Add(s); return Task.CompletedTask; }, a => a(), clock);
        return (vm, probe, installer, copied, opened, clock);
    }

    [Fact]
    public async Task No_issues_when_all_ok()
    {
        var (vm, _, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.Ok, "COM3"));
        await vm.CheckCommand.ExecuteAsync(null);
        vm.HasIssues.Should().BeFalse();
        vm.Issues.Should().BeEmpty();
        vm.CheckStatus.Should().Be("Your adapter looks fine (COM3).");
    }

    [Fact]
    public async Task No_adapters_says_so()
    {
        var (vm, _, _, _, _, _) = Make();
        await vm.CheckCommand.ExecuteAsync(null);
        vm.HasIssues.Should().BeFalse();
        vm.CheckStatus.Should().Be("No USB adapters found.");
    }

    [Fact]
    public async Task Only_broken_adapter_listed()
    {
        var (vm, _, _, _, _, _) = Make(
            Ad(ChipFamily.Ftdi, "FTDI", AdapterProblem.Ok, "COM3"),
            Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver));
        await vm.CheckCommand.ExecuteAsync(null);
        vm.Issues.Should().ContainSingle().Which.Title.Should().Be("Your adapter (CH340/CH341) is plugged in but has no driver.");
        vm.HasIssues.Should().BeTrue();
    }

    [Fact]
    public async Task Wch_no_driver_on_windows_can_install()
    {
        var (vm, _, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver));
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        issue.CanInstallDriver.Should().BeTrue();
        issue.LinkUrl.Should().BeNull();
    }

    [Fact]
    public async Task Ftdi_no_driver_shows_maker_link()
    {
        var (vm, _, _, _, opened, _) = Make(Ad(ChipFamily.Ftdi, "FTDI", AdapterProblem.NoDriver));
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        issue.CanInstallDriver.Should().BeFalse();
        issue.LinkText.Should().Be("Get the driver from FTDI");
        issue.LinkUrl.Should().Be("https://ftdichip.com/drivers/vcp-drivers/");
        issue.OpenLinkCommand.Execute(null);
        opened.Should().Equal("https://ftdichip.com/drivers/vcp-drivers/");
    }

    [Fact]
    public async Task No_permission_shows_dialout_command_and_copy_works()
    {
        var (vm, _, _, copied, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoPermission, "/dev/ttyUSB0", "dialout"));
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        issue.Title.Should().Be("Your adapter (CH340/CH341) is plugged in but PSA Scan isn't allowed to use it.");
        issue.Command.Should().Be("sudo usermod -aG dialout $USER");
        issue.Explanation.Should().Contain("log out and back in");
        await issue.CopyCommand.ExecuteAsync(null);
        copied.Should().Equal("sudo usermod -aG dialout $USER");
    }

    [Fact]
    public async Task No_permission_uses_detected_group()
    {
        var (vm, _, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoPermission, "/dev/ttyUSB0", "uucp"));
        await vm.CheckCommand.ExecuteAsync(null);
        vm.Issues.Single().Command.Should().Be("sudo usermod -aG uucp $USER");
    }

    [Fact]
    public async Task Brltty_shows_systemctl_command()
    {
        var (vm, _, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.GrabbedByBrltty));
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        issue.Title.Should().Be("Your adapter (CH340/CH341) was taken over by the Braille display service (brltty).");
        issue.Command.Should().Be("sudo systemctl stop brltty-udev.service && sudo systemctl mask brltty-udev.service");
        issue.Explanation.Should().Contain("unplug the adapter and plug it back in");
    }

    [Fact]
    public async Task Clashing_driver_mentions_path()
    {
        var path = "/Library/Extensions/usbserial.kext";
        var (vm, _, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.ClashingDriver, null, path));
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        issue.Title.Should().Be("An old CH340/CH341 driver is stopping your adapter from appearing.");
        issue.Explanation.Should().Contain(path).And.Contain("restart your Mac");
        issue.Command.Should().Be("sudo rm -rf \"/Library/Extensions/usbserial.kext\"");
    }

    [Fact]
    public async Task Clashing_dext_has_no_command_and_explains_uninstall()
    {
        var (vm, _, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.ClashingDriver, null,
            "/Library/DriverExtensions/cn.wch.CH34xVCPDriver.dext"));
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        issue.Command.Should().BeNull();
        issue.Explanation.Should().Contain("uninstall").And.Contain("cn.wch.CH34xVCPDriver.dext").And.Contain("restart your Mac");
    }

    [Theory]
    [InlineData("/Library/Extensions/usbserial.kext\" ; rm -rf ~ ; \"")]
    [InlineData("/Library/Extensions/$HOME.kext")]
    [InlineData("/Library/Extensions/`id`.kext")]
    [InlineData("/Library/Extensions/usbserial.kext/")]
    public async Task Clashing_unlisted_path_has_no_command(string path)
    {
        var (vm, _, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.ClashingDriver, null, path));
        await vm.CheckCommand.ExecuteAsync(null);
        vm.Issues.Single().Command.Should().BeNull();
    }

    [Fact]
    public async Task Post_install_port_refresh_and_all_mutations_run_inside_dispatch()
    {
        using var ui = new UiThread();
        var probe = new FakeProbe { Result = new ProbeResult(new[] { Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver) }, null) };
        var installer = new FakeInstaller();
        var vm = new AdapterHelpViewModel(probe, installer, _ => Task.CompletedTask, _ => Task.CompletedTask, ui.Dispatch, new Clock());
        var offUi = new List<string>();
        vm.PropertyChanged += (_, e) => { if (!ui.OnUi) offUi.Add(e.PropertyName!); };
        vm.Issues.CollectionChanged += (_, _) => { if (!ui.OnUi) offUi.Add("Issues"); };
        var refreshOnUi = new List<bool>();
        vm.RefreshPorts = () => refreshOnUi.Add(ui.OnUi);

        await Task.Run(() => vm.CheckCommand.ExecuteAsync(null));
        var issue = vm.Issues.Single();
        issue.PropertyChanged += (_, e) => { if (!ui.OnUi) offUi.Add(e.PropertyName!); };
        probe.Result = new ProbeResult(Array.Empty<DetectedAdapter>(), null);
        await Task.Run(() => issue.InstallDriverCommand.ExecuteAsync(null));

        refreshOnUi.Should().Equal(true);
        offUi.Should().BeEmpty();
    }

    private sealed class UiThread : IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> _q = new();
        private readonly Thread _t;
        public UiThread()
        {
            _t = new Thread(() => { foreach (var a in _q.GetConsumingEnumerable()) { _on = true; a(); _on = false; } }) { IsBackground = true };
            _t.Start();
        }
        [ThreadStatic] private static bool _on;
        public bool OnUi => _on;
        public void Dispatch(Action a)
        {
            if (_on) { a(); return; }
            using var done = new ManualResetEventSlim();
            _q.Add(() => { try { a(); } finally { done.Set(); } });
            done.Wait();
        }
        public void Dispose() { _q.CompleteAdding(); _t.Join(); }
    }

    [Fact]
    public async Task Unknown_has_generic_title()
    {
        var (vm, _, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.Unknown));
        await vm.CheckCommand.ExecuteAsync(null);
        vm.Issues.Single().Title.Should().Be("Your adapter (CH340/CH341) is plugged in but no port appeared.");
    }

    [Fact]
    public async Task Probe_error_sets_check_status_and_no_issues()
    {
        var (vm, probe, _, _, _, _) = Make();
        probe.Result = new ProbeResult(Array.Empty<DetectedAdapter>(), "pnputil wasn't found");
        await vm.CheckCommand.ExecuteAsync(null);
        vm.HasIssues.Should().BeFalse();
        vm.CheckStatus.Should().Be("Couldn't check adapters: pnputil wasn't found");
        vm.LastProbeError.Should().Be("pnputil wasn't found");
    }

    [Fact]
    public async Task Probe_that_throws_is_contained()
    {
        var vm = new AdapterHelpViewModel(new ThrowingProbe(), null, _ => Task.CompletedTask, _ => Task.CompletedTask, a => a(), TimeProvider.System);
        await vm.CheckCommand.ExecuteAsync(null);
        vm.CheckStatus.Should().Be("Couldn't check adapters: boom");
    }

    private sealed class ThrowingProbe : IUsbProbe
    {
        public Task<ProbeResult> ProbeAsync(CancellationToken ct) => throw new InvalidOperationException("boom");
    }

    [Fact]
    public async Task Concurrent_checks_share_one_probe_and_5s_cache()
    {
        var (vm, probe, _, _, _, clock) = Make();
        probe.Gate = new TaskCompletionSource();
        var a = vm.CheckIfStaleAsync();
        var b = vm.CheckIfStaleAsync();
        var c = vm.CheckCommand.ExecuteAsync(null);
        probe.Gate.SetResult();
        await Task.WhenAll(a, b, c);
        probe.Calls.Should().Be(1);

        await vm.CheckIfStaleAsync();
        probe.Calls.Should().Be(1, "a result under 5 s old is reused");

        clock.Advance(TimeSpan.FromSeconds(4.9));
        await vm.CheckIfStaleAsync();
        probe.Calls.Should().Be(1);

        clock.Advance(TimeSpan.FromSeconds(0.2));
        await vm.CheckIfStaleAsync();
        probe.Calls.Should().Be(2);

        await vm.CheckCommand.ExecuteAsync(null);
        probe.Calls.Should().Be(3, "the button always re-checks");
    }

    [Fact]
    public async Task Install_success_reprobes_and_refreshes_ports()
    {
        var (vm, probe, installer, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver));
        var refreshes = 0;
        vm.RefreshPorts = () => refreshes++;
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        probe.Result = new ProbeResult(new[] { Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.Ok, "COM5") }, null);

        await issue.InstallDriverCommand.ExecuteAsync(null);

        installer.Calls.Should().Be(1);
        probe.Calls.Should().Be(2);
        refreshes.Should().Be(1);
        vm.HasIssues.Should().BeFalse();
        vm.InstallNotice.Should().Be("Driver installed. Unplug the adapter and plug it back in if it doesn't appear.");
        vm.CheckStatus.Should().Be("Your adapter looks fine (COM5).");
        issue.IsInstalling.Should().BeFalse();
        issue.InstallProgress.Should().Be(0.5);
    }

    [Fact]
    public async Task Install_closed_but_adapter_still_has_no_driver_says_try_again()
    {
        var (vm, probe, _, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver));
        var refreshes = 0;
        vm.RefreshPorts = () => refreshes++;
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        // The re-probe still finds no driver: the user closed WCH's window without clicking INSTALL.

        await issue.InstallDriverCommand.ExecuteAsync(null);

        probe.Calls.Should().Be(2);
        vm.InstallNotice.Should().Be("The driver installer has closed, but the adapter still has no driver. "
                                     + "If you closed WCH's window without clicking INSTALL, try again.");
        vm.HasIssues.Should().BeTrue();
        vm.Issues.Single().InstallDriverCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Install_notice_cleared_when_a_new_install_starts()
    {
        var blocking = new BlockingInstaller();
        var vm2 = new AdapterHelpViewModel(new FakeProbe { Result = new ProbeResult(new[] { Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver) }, null) },
            blocking, _ => Task.CompletedTask, _ => Task.CompletedTask, a => a(), TimeProvider.System);
        await vm2.CheckCommand.ExecuteAsync(null);
        var first = vm2.Issues.Single().InstallDriverCommand.ExecuteAsync(null);
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        blocking.Finish(new InstallResult(InstallOutcome.DownloadFailed, "failed"));
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        vm2.InstallNotice.Should().Be("failed");

        blocking.Reset();
        var second = vm2.Issues.Single().InstallDriverCommand.ExecuteAsync(null);
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm2.InstallNotice.Should().BeNull("an old outcome shouldn't sit beside a new install");
        blocking.Finish(new InstallResult(InstallOutcome.DownloadFailed, "failed again"));
        await second.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Cancel_shown_only_while_downloading()
    {
        var installer = new BlockingInstaller();
        var probe = new FakeProbe { Result = new ProbeResult(new[] { Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver) }, null) };
        var vm = new AdapterHelpViewModel(probe, installer, _ => Task.CompletedTask, _ => Task.CompletedTask, a => a(), TimeProvider.System);
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        issue.CanCancelInstall.Should().BeFalse("nothing is downloading yet");

        var install = issue.InstallDriverCommand.ExecuteAsync(null);
        await installer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        issue.CanCancelInstall.Should().BeTrue();
        issue.CancelInstallCommand.CanExecute(null).Should().BeTrue();

        // Download done: WCH's installer is running now, and it can't be cancelled from PSA Scan.
        issue.InstallProgress = 1.0;
        issue.CanCancelInstall.Should().BeFalse();
        issue.CancelInstallCommand.CanExecute(null).Should().BeFalse();

        installer.Finish(new InstallResult(InstallOutcome.Installed, "Driver installed. Unplug the adapter and plug it back in."));
        await install.WaitAsync(TimeSpan.FromSeconds(5));
        issue.CanCancelInstall.Should().BeFalse();
    }

    [Fact]
    public async Task Cancel_during_download_says_cancelled_and_unfreezes_notes()
    {
        var installer = new BlockingInstaller();
        var probe = new FakeProbe { Result = new ProbeResult(new[] { Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver) }, null) };
        var vm = new AdapterHelpViewModel(probe, installer, _ => Task.CompletedTask, _ => Task.CompletedTask, a => a(), TimeProvider.System);
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();

        var install = issue.InstallDriverCommand.ExecuteAsync(null);
        await installer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        issue.CancelInstallCommand.Execute(null);
        await install.WaitAsync(TimeSpan.FromSeconds(5));

        installer.TokenWasCancelled.Should().BeTrue();
        issue.InstallMessage.Should().Be("Install cancelled.");
        vm.InstallNotice.Should().Be("Install cancelled.");
        issue.IsInstalling.Should().BeFalse();
        issue.CanCancelInstall.Should().BeFalse();
        issue.InstallDriverCommand.CanExecute(null).Should().BeTrue();

        // Notes are no longer frozen: a new check replaces the rows.
        probe.Result = new ProbeResult(new[] { Ad(ChipFamily.Ftdi, "FTDI", AdapterProblem.NoDriver) }, null);
        await vm.CheckCommand.ExecuteAsync(null);
        vm.Issues.Should().ContainSingle().Which.Adapter.Family.Should().Be(ChipFamily.Ftdi);
    }

    [Fact]
    public async Task Probe_runs_off_the_callers_thread()
    {
        var probe = new ContextRecordingProbe();
        var vm = new AdapterHelpViewModel(probe, null, _ => Task.CompletedTask, _ => Task.CompletedTask, a => a(), TimeProvider.System);
        var ui = new MarkerContext();
        var previous = SynchronizationContext.Current;
        Task check;
        SynchronizationContext.SetSynchronizationContext(ui);
        try { check = vm.CheckCommand.ExecuteAsync(null); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }

        await check.WaitAsync(TimeSpan.FromSeconds(5));
        probe.Context.Should().NotBeSameAs(ui, "the probe must not run on the UI thread's context");
    }

    /// <summary>Stands in for the UI thread's context: runs posted work on the pool, with itself as Current.</summary>
    private sealed class MarkerContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => ThreadPool.QueueUserWorkItem(_ =>
        {
            SetSynchronizationContext(this);
            d(state);
        });
    }

    private sealed class ContextRecordingProbe : IUsbProbe
    {
        public SynchronizationContext? Context;
        public Task<ProbeResult> ProbeAsync(CancellationToken ct)
        {
            Context = SynchronizationContext.Current;
            return Task.FromResult(new ProbeResult(Array.Empty<DetectedAdapter>(), null));
        }
    }

    /// <summary>Reports 0.5 then waits until <see cref="Finish"/> or until its token is cancelled (→ Cancelled).</summary>
    private sealed class BlockingInstaller : IDriverInstaller
    {
        private TaskCompletionSource<InstallResult> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool TokenWasCancelled { get; private set; }

        public void Finish(InstallResult r) => _done.TrySetResult(r);
        public void Reset()
        {
            _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async Task<InstallResult> InstallAsync(IProgress<double>? progress, CancellationToken ct)
        {
            Started.TrySetResult();
            using var reg = ct.Register(() =>
            {
                TokenWasCancelled = true;
                _done.TrySetResult(new InstallResult(InstallOutcome.Cancelled, "Install cancelled."));
            });
            return await _done.Task;
        }
    }

    [Fact]
    public async Task Install_cancelled_shows_message_keeps_button()
    {
        var (vm, probe, installer, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver));
        installer.Result = new InstallResult(InstallOutcome.Cancelled, "Install cancelled.");
        var refreshes = 0;
        vm.RefreshPorts = () => refreshes++;
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();

        await issue.InstallDriverCommand.ExecuteAsync(null);

        issue.InstallMessage.Should().Be("Install cancelled.");
        issue.CanInstallDriver.Should().BeTrue();
        issue.InstallDriverCommand.CanExecute(null).Should().BeTrue();
        probe.Calls.Should().Be(1);
        refreshes.Should().Be(0);
        vm.Issues.Should().ContainSingle().Which.Should().BeSameAs(issue);
    }

    [Fact]
    public async Task Install_download_failure_offers_wch_page()
    {
        var (vm, _, installer, _, _, _) = Make(Ad(ChipFamily.Wch, "CH340/CH341", AdapterProblem.NoDriver));
        installer.Result = new InstallResult(InstallOutcome.DownloadFailed, "Couldn't download the driver from WCH.");
        await vm.CheckCommand.ExecuteAsync(null);
        var issue = vm.Issues.Single();
        await issue.InstallDriverCommand.ExecuteAsync(null);
        issue.LinkUrl.Should().Be(WchDriverInstaller.PageUrl);
        issue.InstallDriverCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Connection_refresh_updates_ports_and_probes()
    {
        var (vm, probe, _, _, _, _) = Make();
        var ports = new List<string> { "COM3" };
        using var rig = new Rig();
        var conn = new ConnectionViewModel(rig.Database, rig.Log, _ => throw new NotSupportedException(), () => ports.ToList(), vm);
        conn.AvailablePorts.Should().Equal("COM3");

        ports.Add("COM5");
        conn.RefreshPorts();
        await vm.CheckIfStaleAsync();

        conn.AvailablePorts.Should().Equal("COM3", "COM5");
        conn.PortName.Should().Be("COM3");
        probe.Calls.Should().Be(1);
    }
}
