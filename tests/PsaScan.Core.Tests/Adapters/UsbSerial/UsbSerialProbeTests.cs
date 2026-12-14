using FluentAssertions;
using PsaScan.Core.Adapters.UsbSerial;
using PsaScan.Core.Tests.Fakes;

namespace PsaScan.Core.Tests.Adapters.UsbSerial;

public class UsbSerialProbeTests
{
    private const string PortsArgs = "/enum-devices /connected /class Ports";
    private const string ProblemArgs = "/enum-devices /connected /problem";
    private const string Sys = "/sys/bus/usb/devices";

    private static string Sample(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Adapters", "UsbSerial", "Samples", name));

    private static FakeCommandRunner Pnputil(string ports, string problem) =>
        new FakeCommandRunner()
            .Answer("pnputil", PortsArgs, Sample(ports))
            .Answer("pnputil", ProblemArgs, Sample(problem));

    // ---------- Windows ----------

    [Fact]
    public async Task Windows_ch340_with_com_port_is_ok()
    {
        var result = await new WindowsUsbProbe(Pnputil("pnputil-ports-ch340-ok.txt", "pnputil-problem-none.txt"))
            .ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Family.Should().Be(ChipFamily.Wch);
        a.ChipName.Should().Be("CH340/CH341");
        a.VidPid.Should().Be("1A86:7523");
        a.PortName.Should().Be("COM5");
        a.Problem.Should().Be(AdapterProblem.Ok);
    }

    [Fact]
    public async Task Windows_german_labels_working_ch340_is_ok()
    {
        // German Windows: "Klassenname" is localised and its value is "Anschlüsse (COM & LPT)", not "Ports".
        var result = await new WindowsUsbProbe(Pnputil("pnputil-ports-ch340-ok-de.txt", "pnputil-problem-none.txt"))
            .ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Family.Should().Be(ChipFamily.Wch);
        a.PortName.Should().Be("COM5");
        a.Problem.Should().Be(AdapterProblem.Ok);
    }

    [Fact]
    public async Task Windows_german_labels_problem_ch340_is_no_driver()
    {
        var result = await new WindowsUsbProbe(Pnputil("pnputil-ports-none.txt", "pnputil-problem-ch340-28-de.txt"))
            .ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Family.Should().Be(ChipFamily.Wch);
        a.Problem.Should().Be(AdapterProblem.NoDriver);
        a.PortName.Should().BeNull();
        a.Detail.Should().Contain("28");
    }

    [Fact]
    public async Task Windows_crlf_output_parsed()
    {
        var result = await new WindowsUsbProbe(Pnputil("pnputil-ports-ch340-ok-crlf.txt", "pnputil-problem-none.txt"))
            .ProbeAsync(CancellationToken.None);

        result.Adapters.Should().ContainSingle().Which.PortName.Should().Be("COM5");
    }

    [Fact]
    public async Task Windows_ch340_problem_28_is_no_driver()
    {
        var result = await new WindowsUsbProbe(Pnputil("pnputil-ports-none.txt", "pnputil-problem-ch340-28.txt"))
            .ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Family.Should().Be(ChipFamily.Wch);
        a.Problem.Should().Be(AdapterProblem.NoDriver);
        a.PortName.Should().BeNull();
        a.Detail.Should().Contain("28");
    }

    [Fact]
    public async Task Windows_two_adapters_one_broken()
    {
        var result = await new WindowsUsbProbe(Pnputil("pnputil-ports-ftdi-ok.txt", "pnputil-problem-ch340-28.txt"))
            .ProbeAsync(CancellationToken.None);

        result.Adapters.Should().HaveCount(2);
        result.Adapters.Should().ContainSingle(a => a.Family == ChipFamily.Ftdi)
            .Which.Should().Match<DetectedAdapter>(a =>
                a.Problem == AdapterProblem.Ok && a.PortName == "COM7" && a.VidPid == "0403:6001");
        result.Adapters.Should().ContainSingle(a => a.Family == ChipFamily.Wch)
            .Which.Problem.Should().Be(AdapterProblem.NoDriver);
    }

    [Fact]
    public async Task Windows_no_ports_but_problem_ch340_is_no_driver()
    {
        var runner = new FakeCommandRunner()
            .Answer("pnputil", PortsArgs, Sample("pnputil-ports-nodevices.txt"), exitCode: 259)
            .Answer("pnputil", ProblemArgs, Sample("pnputil-problem-ch340-28.txt"));

        var result = await new WindowsUsbProbe(runner).ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        result.Adapters.Should().ContainSingle().Which.Problem.Should().Be(AdapterProblem.NoDriver);
    }

    [Fact]
    public async Task Windows_nothing_found_with_nonzero_exits_is_no_devices_not_error()
    {
        var runner = new FakeCommandRunner()
            .Answer("pnputil", PortsArgs, Sample("pnputil-ports-nodevices.txt"), exitCode: 259)
            .Answer("pnputil", ProblemArgs, Sample("pnputil-problem-none.txt"), exitCode: 259);

        var result = await new WindowsUsbProbe(runner).ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        result.Adapters.Should().BeEmpty();
    }

    [Fact]
    public async Task Windows_failing_with_no_output_at_all_gives_error()
    {
        var runner = new FakeCommandRunner()
            .Answer("pnputil", PortsArgs, "", exitCode: 87)
            .Answer("pnputil", ProblemArgs, "", exitCode: 87);

        var result = await new WindowsUsbProbe(runner).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().BeEmpty();
        result.Error.Should().Contain("pnputil");
    }

    [Fact]
    public async Task Windows_pnputil_missing_gives_error_not_throw()
    {
        var result = await new WindowsUsbProbe(new FakeCommandRunner()).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().BeEmpty();
        result.Error.Should().Contain("pnputil");
    }

    [Fact]
    public async Task Windows_commands_use_5s_timeout()
    {
        var runner = Pnputil("pnputil-ports-none.txt", "pnputil-problem-none.txt");
        await new WindowsUsbProbe(runner).ProbeAsync(CancellationToken.None);

        runner.Calls.Should().NotBeEmpty().And.OnlyContain(c => c.Timeout == TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Unknown_vidpid_ignored()
    {
        var result = await new WindowsUsbProbe(Pnputil("pnputil-ports-unknown-vidpid.txt", "pnputil-problem-none.txt"))
            .ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        result.Adapters.Should().BeEmpty();
    }

    [Fact]
    public async Task Timeout_gives_error()
    {
        var runner = new FakeCommandRunner().TimesOut("pnputil", PortsArgs)
            .Answer("pnputil", ProblemArgs, Sample("pnputil-problem-none.txt"));

        var result = await new WindowsUsbProbe(runner).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().BeEmpty();
        result.Error.Should().Contain("timed out");
    }

    [Fact]
    public async Task Runner_exception_gives_error_not_throw()
    {
        var runner = new FakeCommandRunner().Throws("ioreg", "-p IOUSB -l -w0", new InvalidOperationException("boom"));

        var result = await new MacUsbProbe(runner, new FakeFileSystemView()).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().BeEmpty();
        result.Error.Should().Contain("boom");
    }

    // ---------- Linux ----------

    private static FakeFileSystemView LinuxCh340(string group = "dialout")
    {
        return new FakeFileSystemView()
            .File("/etc/group", $"root:x:0:\n{group}:x:20:\nplugdev:x:46:alan\n")
            .File($"{Sys}/usb1/idVendor", "1d6b\n").File($"{Sys}/usb1/idProduct", "0002\n")
            .File($"{Sys}/1-1/idVendor", "1a86\n").File($"{Sys}/1-1/idProduct", "7523\n")
            .Dir($"{Sys}/1-1:1.0")
            .Dir($"{Sys}/1-1/1-1:1.0/ttyUSB0");
    }

    [Fact]
    public async Task Linux_ttyUSB_accessible_is_ok()
    {
        var fs = LinuxCh340().Accessible("/dev/ttyUSB0");

        var result = await new LinuxUsbProbe(new FakeCommandRunner(), fs).ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Problem.Should().Be(AdapterProblem.Ok);
        a.PortName.Should().Be("/dev/ttyUSB0");
        a.VidPid.Should().Be("1A86:7523");
    }

    [Fact]
    public async Task Linux_ttyUSB_not_accessible_is_no_permission_with_dialout()
    {
        var result = await new LinuxUsbProbe(new FakeCommandRunner(), LinuxCh340()).ProbeAsync(CancellationToken.None);

        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Problem.Should().Be(AdapterProblem.NoPermission);
        a.PortName.Should().Be("/dev/ttyUSB0");
        a.Detail.Should().Be("dialout");
    }

    [Fact]
    public async Task Linux_uucp_group_used_when_no_dialout()
    {
        var result = await new LinuxUsbProbe(new FakeCommandRunner(), LinuxCh340("uucp")).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().ContainSingle().Which.Detail.Should().Be("uucp");
    }

    [Fact]
    public async Task Linux_acm_style_tty_subfolder_found()
    {
        var fs = new FakeFileSystemView()
            .File($"{Sys}/3-2/idVendor", "10c4").File($"{Sys}/3-2/idProduct", "ea60")
            .Dir($"{Sys}/3-2/3-2:1.0/tty/ttyUSB1")
            .Accessible("/dev/ttyUSB1");

        var result = await new LinuxUsbProbe(new FakeCommandRunner(), fs).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().ContainSingle().Which.Should().Match<DetectedAdapter>(a =>
            a.Family == ChipFamily.SiliconLabs && a.PortName == "/dev/ttyUSB1" && a.Problem == AdapterProblem.Ok);
    }

    private static FakeFileSystemView LinuxCh340NoTty() =>
        new FakeFileSystemView()
            .File("/etc/group", "dialout:x:20:\n")
            .File($"{Sys}/1-1/idVendor", "1a86").File($"{Sys}/1-1/idProduct", "7523")
            .Dir($"{Sys}/1-1/1-1:1.0");

    [Fact]
    public async Task Linux_no_tty_and_brltty_active_is_grabbed()
    {
        var runner = new FakeCommandRunner().Answer("systemctl", "is-active brltty-udev.service", "active\n");

        var result = await new LinuxUsbProbe(runner, LinuxCh340NoTty()).ProbeAsync(CancellationToken.None);

        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Problem.Should().Be(AdapterProblem.GrabbedByBrltty);
        a.PortName.Should().BeNull();
    }

    [Fact]
    public async Task Linux_no_tty_and_brltty_unit_in_run_systemd_is_grabbed()
    {
        var fs = LinuxCh340NoTty().File("/run/systemd/units/invocation:brltty-udev.service", "x");

        var result = await new LinuxUsbProbe(new FakeCommandRunner(), fs).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().ContainSingle().Which.Problem.Should().Be(AdapterProblem.GrabbedByBrltty);
    }

    [Fact]
    public async Task Linux_no_tty_without_brltty_is_unknown()
    {
        var runner = new FakeCommandRunner().Answer("systemctl", "is-active brltty-udev.service", "inactive\n", exitCode: 3);

        var result = await new LinuxUsbProbe(runner, LinuxCh340NoTty()).ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        result.Adapters.Should().ContainSingle().Which.Problem.Should().Be(AdapterProblem.Unknown);
    }

    [Fact]
    public async Task Linux_sys_unreadable_gives_error()
    {
        var fs = LinuxCh340().Unreadable("/sys");

        var result = await new LinuxUsbProbe(new FakeCommandRunner(), fs).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().BeEmpty();
        result.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Linux_no_sys_folder_gives_error()
    {
        var result = await new LinuxUsbProbe(new FakeCommandRunner(), new FakeFileSystemView()).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().BeEmpty();
        result.Error.Should().Contain("/sys/bus/usb/devices");
    }

    // ---------- macOS ----------

    private static FakeCommandRunner Ioreg(string sample) =>
        new FakeCommandRunner().Answer("ioreg", "-p IOUSB -l -w0", Sample(sample));

    [Fact]
    public async Task Mac_ch340_with_cu_port_is_ok()
    {
        var fs = new FakeFileSystemView().File("/dev/cu.Bluetooth-Incoming-Port").File("/dev/cu.usbserial-110");

        var result = await new MacUsbProbe(Ioreg("ioreg-ch340.txt"), fs).ProbeAsync(CancellationToken.None);

        result.Error.Should().BeNull();
        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Problem.Should().Be(AdapterProblem.Ok);
        a.PortName.Should().Be("/dev/cu.usbserial-110");
    }

    [Fact]
    public async Task Mac_ch340_no_port_with_wch_kext_is_clashing()
    {
        var fs = new FakeFileSystemView().File("/dev/cu.Bluetooth-Incoming-Port")
            .Dir("/Library/Extensions/CH34xVCPDriver.kext");

        var result = await new MacUsbProbe(Ioreg("ioreg-ch340.txt"), fs).ProbeAsync(CancellationToken.None);

        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Problem.Should().Be(AdapterProblem.ClashingDriver);
        a.Detail.Should().Be("/Library/Extensions/CH34xVCPDriver.kext");
    }

    [Fact]
    public async Task Mac_ch340_no_port_with_wch_dext_is_clashing()
    {
        var fs = new FakeFileSystemView().Dir("/dev")
            .Dir("/Library/DriverExtensions/cn.wch.CH34xVCPDriver.dext");

        var result = await new MacUsbProbe(Ioreg("ioreg-ch340.txt"), fs).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().ContainSingle().Which.Detail
            .Should().Be("/Library/DriverExtensions/cn.wch.CH34xVCPDriver.dext");
    }

    [Fact]
    public async Task Mac_ch340_no_port_no_kext_is_unknown()
    {
        var fs = new FakeFileSystemView().Dir("/dev");

        var result = await new MacUsbProbe(Ioreg("ioreg-ch340.txt"), fs).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().ContainSingle().Which.Problem.Should().Be(AdapterProblem.Unknown);
    }

    [Fact]
    public async Task Mac_decimal_ids_parsed()
    {
        var fs = new FakeFileSystemView().File("/dev/cu.usbserial-A50285BI");

        var result = await new MacUsbProbe(Ioreg("ioreg-other-device.txt"), fs).ProbeAsync(CancellationToken.None);

        // Keyboard (1452:667 = 05AC:029B) ignored; FT232R (1027:24577 = 0403:6001) found.
        var a = result.Adapters.Should().ContainSingle().Subject;
        a.Family.Should().Be(ChipFamily.Ftdi);
        a.VidPid.Should().Be("0403:6001");
        a.Problem.Should().Be(AdapterProblem.Ok);
    }

    [Fact]
    public async Task Mac_ioreg_missing_gives_error()
    {
        var result = await new MacUsbProbe(new FakeCommandRunner(), new FakeFileSystemView()).ProbeAsync(CancellationToken.None);

        result.Adapters.Should().BeEmpty();
        result.Error.Should().Contain("ioreg");
    }

    // ---------- Known chips / OS pick ----------

    [Theory]
    [InlineData("1a86", "7523", ChipFamily.Wch, "CH340/CH341")]
    [InlineData("1A86", "5523", ChipFamily.Wch, "CH340/CH341")]
    [InlineData("1A86", "7522", ChipFamily.Wch, "CH340/CH341")]
    [InlineData("0403", "6001", ChipFamily.Ftdi, "FTDI")]
    [InlineData("0403", "6015", ChipFamily.Ftdi, "FTDI")]
    [InlineData("067b", "2303", ChipFamily.Prolific, "Prolific PL2303")]
    [InlineData("10C4", "EA60", ChipFamily.SiliconLabs, "Silicon Labs CP210x")]
    public void Known_chips_match_case_insensitively(string vid, string pid, ChipFamily family, string name)
    {
        KnownChips.TryFind(vid, pid, out var chip).Should().BeTrue();
        chip!.Family.Should().Be(family);
        chip.Name.Should().Be(name);
    }

    [Fact]
    public void Unknown_chip_not_found()
    {
        KnownChips.TryFind("2341", "0043", out _).Should().BeFalse();
    }

    [Fact]
    public void ForCurrentOs_returns_a_probe()
    {
        UsbSerialProbe.ForCurrentOs(new FakeCommandRunner(), new FakeFileSystemView()).Should().NotBeNull();
    }

    [Fact]
    public void Real_access_check_true_for_dev_null_and_missing_path()
    {
        if (OperatingSystem.IsWindows()) return;
        var fs = new RealFileSystemView();

        fs.HasReadWriteAccess("/dev/null").Should().BeTrue();
        // ENOENT isn't a permission problem, so it must not be reported as one.
        fs.HasReadWriteAccess("/dev/definitely-not-a-tty-xyz").Should().BeTrue();
    }

    [Fact]
    public async Task Process_runner_reports_missing_program_as_not_found()
    {
        var r = await new ProcessCommandRunner().RunAsync("definitely-not-a-real-program-xyz", "", TimeSpan.FromSeconds(5), CancellationToken.None);

        r.NotFound.Should().BeTrue();
    }

    [Fact]
    public async Task Process_runner_times_out_and_kills()
    {
        if (OperatingSystem.IsWindows()) return;
        var r = await new ProcessCommandRunner().RunAsync("sleep", "10", TimeSpan.FromMilliseconds(300), CancellationToken.None);

        r.TimedOut.Should().BeTrue();
    }

    [Fact]
    public async Task Process_runner_captures_stdout()
    {
        if (OperatingSystem.IsWindows()) return;
        var r = await new ProcessCommandRunner().RunAsync("echo", "hello", TimeSpan.FromSeconds(5), CancellationToken.None);

        r.ExitCode.Should().Be(0);
        r.StdOut.Trim().Should().Be("hello");
    }
}
