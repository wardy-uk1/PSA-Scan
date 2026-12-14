using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PsaScan.Core.Adapters.UsbSerial;

namespace PsaScan.Presentation.Adapters;

/// <summary>One plugged-in adapter that can't be used yet: what is wrong and what to do about it.</summary>
public partial class AdapterIssueViewModel : ObservableObject
{
    private readonly Func<string, Task> _copy;
    private readonly Func<string, Task> _openUrl;
    private readonly Func<AdapterIssueViewModel, Task>? _install;

    internal AdapterIssueViewModel(DetectedAdapter adapter, Func<string, Task> copy, Func<string, Task> openUrl,
        Func<AdapterIssueViewModel, Task>? install)
    {
        Adapter = adapter;
        _copy = copy;
        _openUrl = openUrl;
        _install = install;
        (Title, Explanation, Command, LinkText, LinkUrl) = Describe(adapter);
        CanInstallDriver = install is not null && adapter is { Family: ChipFamily.Wch, Problem: AdapterProblem.NoDriver };
    }

    public DetectedAdapter Adapter { get; }
    public string Title { get; }
    public string Explanation { get; }

    /// <summary>A command or steps the user can copy; null when there is nothing to copy.</summary>
    public string? Command { get; }

    [ObservableProperty] private string? linkText;
    [ObservableProperty] private string? linkUrl;

    public bool CanInstallDriver { get; }

    [ObservableProperty] private bool isInstalling;
    [ObservableProperty] private double installProgress;
    [ObservableProperty] private string? installMessage;

    partial void OnIsInstallingChanged(bool value)
    {
        InstallDriverCommand.NotifyCanExecuteChanged();
        OnCanCancelChanged();
    }

    partial void OnInstallProgressChanged(double value) => OnCanCancelChanged();

    private void OnCanCancelChanged()
    {
        OnPropertyChanged(nameof(CanCancelInstall));
        CancelInstallCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Set by <see cref="AdapterHelpViewModel"/> while an install runs; the Cancel button cancels it.</summary>
    internal CancellationTokenSource? InstallCancellation { get; set; }

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private Task InstallDriverAsync() => _install is null ? Task.CompletedTask : _install(this);

    private bool CanInstall() => CanInstallDriver && !IsInstalling;

    /// <summary>
    /// True while the driver is downloading. Once the download is complete WCH's installer starts, and it can't be
    /// cancelled from PSA Scan (the user closes WCH's window instead), so the Cancel button goes away.
    /// </summary>
    public bool CanCancelInstall => IsInstalling && InstallProgress < 1.0;

    [RelayCommand(CanExecute = nameof(CanCancelInstall))]
    private void CancelInstall()
    {
        try { InstallCancellation?.Cancel(); }
        catch (ObjectDisposedException) { /* the install has just finished */ }
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (Command is not null) await _copy(Command).ConfigureAwait(false);
    }

    [RelayCommand]
    private void OpenLink()
    {
        if (LinkUrl is { } url) _ = _openUrl(url);
    }

    internal void ShowDownloadPage()
    {
        LinkText = "Get the driver from WCH";
        LinkUrl = WchDriverInstaller.PageUrl;
    }

    // Only these exact paths get a copyable command; anything else is explained in words.
    private static readonly HashSet<string> RemovableKexts = new(StringComparer.Ordinal)
    {
        "/Library/Extensions/usbserial.kext",
        "/Library/Extensions/CH34xVCPDriver.kext",
    };

    private static (string Title, string Explanation, string? Command, string? LinkText, string? LinkUrl) Describe(DetectedAdapter a)
    {
        var chip = a.ChipName;
        switch (a.Problem)
        {
            case AdapterProblem.NoDriver:
            {
                var title = $"Your adapter ({chip}) is plugged in but has no driver.";
                if (a.Family == ChipFamily.Wch)
                    return (title,
                        "Windows doesn't know how to talk to this adapter yet, so no COM port appears. "
                        + "PSA Scan can download the official driver from WCH, the chip's maker, and start its installer for you. "
                        + "Windows will ask for permission first.",
                        null, null, null);
                var (maker, url) = Maker(a.Family);
                return (title,
                    "Windows doesn't know how to talk to this adapter yet, so no COM port appears. "
                    + $"Install the driver from {maker}, then unplug the adapter and plug it back in.",
                    null, $"Get the driver from {maker}", url);
            }
            case AdapterProblem.NoPermission:
            {
                var group = string.IsNullOrWhiteSpace(a.Detail) ? "dialout" : a.Detail!;
                return ($"Your adapter ({chip}) is plugged in but PSA Scan isn't allowed to use it.",
                    $"Your user account isn't in the \"{group}\" group, which Linux requires for serial adapters. "
                    + "Copy the command below, paste it into a terminal and press Enter, then log out and back in.",
                    $"sudo usermod -aG {group} $USER", null, null);
            }
            case AdapterProblem.GrabbedByBrltty:
                return ($"Your adapter ({chip}) was taken over by the Braille display service (brltty).",
                    "Linux sometimes mistakes this adapter for a Braille display and keeps it for itself. "
                    + "If you don't use a Braille display, copy the command below, paste it into a terminal and press Enter, "
                    + "then unplug the adapter and plug it back in.",
                    "sudo systemctl stop brltty-udev.service && sudo systemctl mask brltty-udev.service", null, null);
            case AdapterProblem.ClashingDriver:
            {
                var title = $"An old {chip} driver is stopping your adapter from appearing.";
                var found = string.IsNullOrWhiteSpace(a.Detail) ? null : a.Detail;
                if (found is not null && RemovableKexts.Contains(found))
                    return (title,
                        "macOS already includes a driver for this adapter, but an old driver from WCH is installed at "
                        + $"{found} and gets in the way. Copy the command below, paste it into Terminal and press Enter, "
                        + "then restart your Mac.",
                        $"sudo rm -rf \"{found}\"", null, null);
                var name = found is null ? "an old WCH driver" : Path.GetFileName(found.TrimEnd('/'));
                return (title,
                    "macOS already includes a driver for this adapter, but an old driver from WCH "
                    + $"({name}) gets in the way. Open WCH's CH34x app (or drag it to the Bin) to uninstall the driver extension, "
                    + "then restart your Mac.",
                    null, null, null);
            }
            default:
                return ($"Your adapter ({chip}) is plugged in but no port appeared.",
                    "PSA Scan couldn't tell why. Try a different USB port or cable, then unplug the adapter and plug it back in.",
                    null, null, null);
        }
    }

    private static (string Maker, string Url) Maker(ChipFamily f) => f switch
    {
        ChipFamily.Ftdi => ("FTDI", "https://ftdichip.com/drivers/vcp-drivers/"),
        ChipFamily.Prolific => ("Prolific", "https://www.prolific.com.tw/US/ShowProduct.aspx?p_id=225&pcid=41"),
        ChipFamily.SiliconLabs => ("Silicon Labs", "https://www.silabs.com/developers/usb-to-uart-bridge-vcp-drivers"),
        _ => ("WCH", WchDriverInstaller.PageUrl),
    };
}
