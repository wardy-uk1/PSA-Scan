using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PsaScan.Core.Adapters.UsbSerial;

namespace PsaScan.Presentation.Adapters;

/// <summary>
/// Finds USB-serial adapters that are plugged in but unusable and offers the fix for each. One instance is shared by
/// the Vehicle page (a note under the port list) and Settings (an on-demand "Check my adapter").
/// <para>
/// Only one probe runs at a time: callers that arrive while one is running share it, and a finished result is reused
/// for <see cref="CacheTime"/> unless the user asks explicitly (<see cref="CheckCommand"/>).
/// Probe failures never throw: they set <see cref="LastProbeError"/> and <see cref="CheckStatus"/> and show no note.
/// (The app's traffic log is for ELM327 traffic, so probe errors are not written to it.)
/// </para>
/// <para>
/// After a successful driver install the view-model re-probes and then calls <see cref="RefreshPorts"/> (inside dispatch, on the UI thread), which
/// ConnectionViewModel sets so the port list is re-read.
/// </para>
/// </summary>
public partial class AdapterHelpViewModel : ObservableObject
{
    public static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(5);

    private readonly IUsbProbe _probe;
    private readonly IDriverInstaller? _installer;
    private readonly Func<string, Task> _copy;
    private readonly Func<string, Task> _openUrl;
    private readonly Action<Action> _dispatch;
    private readonly TimeProvider _clock;

    private readonly object _gate = new();
    private Task? _running;
    private DateTimeOffset? _lastDone;
    private int _installs;

    public AdapterHelpViewModel(IUsbProbe probe, IDriverInstaller? installer, Func<string, Task> copyToClipboard,
        Func<string, Task> openUrl, Action<Action> dispatch, TimeProvider clock)
    {
        _probe = probe;
        _installer = installer;
        _copy = copyToClipboard;
        _openUrl = openUrl;
        _dispatch = dispatch;
        _clock = clock;
    }

    public ObservableCollection<AdapterIssueViewModel> Issues { get; } = new();

    public bool HasIssues => Issues.Count > 0;

    [ObservableProperty] private string? checkStatus;
    /// <summary>The last install's outcome message; stays visible after the issue row has gone (the driver worked).</summary>
    [ObservableProperty] private string? installNotice;

    /// <summary>Why the last check couldn't run, or null.</summary>
    public string? LastProbeError { get; private set; }

    /// <summary>Set by ConnectionViewModel: re-reads the serial port list. Called after a successful driver install.</summary>
    public Action? RefreshPorts { get; set; }

    /// <summary>The "Check my adapter" button: always runs a fresh probe (sharing one that is already running).</summary>
    [RelayCommand]
    private Task CheckAsync() => RunProbeAsync(force: true);

    /// <summary>Re-checks unless a result younger than <see cref="CacheTime"/> exists. Call when the port list refreshes.</summary>
    public Task CheckIfStaleAsync() => RunProbeAsync(force: false);

    private Task RunProbeAsync(bool force)
    {
        lock (_gate)
        {
            if (_running is { } running) return running;
            if (!force && _lastDone is { } done && _clock.GetUtcNow() - done < CacheTime) return Task.CompletedTask;
            return _running = ProbeAndApplyAsync();
        }
    }

    private async Task ProbeAndApplyAsync()
    {
        await Task.Yield();   // lets RunProbeAsync store _running before the probe can finish
        ProbeResult result;
        try
        {
            result = await _probe.ProbeAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = new ProbeResult(Array.Empty<DetectedAdapter>(), ex.Message);
        }

        lock (_gate)
        {
            _lastDone = _clock.GetUtcNow();
            _running = null;
        }
        LastProbeError = result.Error;
        _dispatch(() => Apply(result));
    }

    private void Apply(ProbeResult result)
    {
        if (result.Error is not null)
        {
            Replace(Array.Empty<AdapterIssueViewModel>());
            CheckStatus = $"Couldn't check adapters: {result.Error}";
            return;
        }

        var broken = result.Adapters.Where(a => a.Problem != AdapterProblem.Ok).ToList();
        if (Volatile.Read(ref _installs) == 0)   // don't swap out a row whose install is showing progress
            Replace(broken.Select(a => new AdapterIssueViewModel(a, _copy, _openUrl,
                _installer is null ? null : InstallAsync)).ToList());

        CheckStatus = result.Adapters.Count == 0 ? "No USB adapters found."
            : broken.Count > 0 ? (broken.Count == 1 ? "Found a problem with your adapter." : "Found problems with your adapters.")
            : "Your adapter looks fine (" + string.Join(", ", result.Adapters.Select(a => a.PortName ?? a.ChipName)) + ").";
    }

    private void Replace(IReadOnlyList<AdapterIssueViewModel> issues)
    {
        Issues.Clear();
        foreach (var i in issues) Issues.Add(i);
        OnPropertyChanged(nameof(HasIssues));
    }

    private async Task InstallAsync(AdapterIssueViewModel issue)
    {
        if (_installer is null) return;
        Interlocked.Increment(ref _installs);
        _dispatch(() => { issue.IsInstalling = true; issue.InstallProgress = 0; issue.InstallMessage = null; });
        InstallResult result;
        try
        {
            var progress = new Progress<double>(p => _dispatch(() => issue.InstallProgress = p));
            result = await _installer.InstallAsync(progress, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = new InstallResult(InstallOutcome.LaunchFailed, $"Couldn't install the driver: {ex.Message.TrimEnd('.')}.");
        }

        _dispatch(() =>
        {
            issue.InstallMessage = result.Message;
            InstallNotice = result.Message;
            if (result.Outcome is InstallOutcome.DownloadFailed or InstallOutcome.BadSignature or InstallOutcome.LaunchFailed)
                issue.ShowDownloadPage();
            issue.IsInstalling = false;
        });
        Interlocked.Decrement(ref _installs);

        if (result.Outcome != InstallOutcome.Installed) return;
        await RunProbeAsync(force: true).ConfigureAwait(false);
        // The port list is bound to the UI: change it on the UI thread.
        _dispatch(() =>
        {
            try { RefreshPorts?.Invoke(); }
            catch (Exception) { /* a failed port refresh must not surface as a crash */ }
        });
    }
}
