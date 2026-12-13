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
/// After WCH's installer closes the view-model re-probes, sets <see cref="InstallNotice"/> from what the re-probe found
/// (the adapter has a port now, or still has no driver) and then calls <see cref="RefreshPorts"/> (inside dispatch, on
/// the UI thread), which ConnectionViewModel sets so the port list is re-read.
/// </para>
/// <para>
/// While the driver downloads, the issue's Cancel button cancels the install. Probes run on the thread pool, never on
/// the UI thread; their results are applied through dispatch.
/// </para>
/// </summary>
public partial class AdapterHelpViewModel : ObservableObject
{
    public static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(5);

    public const string InstalledNotice = "Driver installed. Unplug the adapter and plug it back in if it doesn't appear.";
    public const string StillNoDriverNotice = "The driver installer has closed, but the adapter still has no driver. "
                                              + "If you closed WCH's window without clicking INSTALL, try again.";
    public const string CheckingNotice = "The driver installer has closed. Checking your adapter…";
    public const string CancelledNotice = "Install cancelled.";

    private readonly IUsbProbe _probe;
    private readonly IDriverInstaller? _installer;
    private readonly Func<string, Task> _copy;
    private readonly Func<string, Task> _openUrl;
    private readonly Action<Action> _dispatch;
    private readonly TimeProvider _clock;

    private readonly object _gate = new();
    private Task? _running;
    private DateTimeOffset? _lastDone;
    private ProbeResult? _lastResult;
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
    /// <summary>
    /// The last install's outcome message, shown under the notes on the Vehicle page and in Settings. It stays visible
    /// after the issue row has gone (the driver worked); cleared when a new install starts.
    /// </summary>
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
            // Off the UI thread: a probe may do synchronous work (start processes, read /sys) before its first await.
            result = await Task.Run(() => _probe.ProbeAsync(CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = new ProbeResult(Array.Empty<DetectedAdapter>(), ex.Message);
        }

        lock (_gate)
        {
            _lastDone = _clock.GetUtcNow();
            _lastResult = result;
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
        InstallResult result;
        using (var cts = new CancellationTokenSource())
        {
            issue.InstallCancellation = cts;
            _dispatch(() =>
            {
                InstallNotice = null;
                issue.InstallMessage = null;
                issue.InstallProgress = 0;
                issue.IsInstalling = true;
            });
            try
            {
                // Straight to dispatch (not Progress<T>, which adds a hop through the captured context that can
                // deliver reports late or out of order).
                var progress = new DispatchProgress(p => _dispatch(() => issue.InstallProgress = p));
                result = await _installer.InstallAsync(progress, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                result = new InstallResult(InstallOutcome.Cancelled, CancelledNotice);
            }
            catch (Exception ex)
            {
                result = new InstallResult(InstallOutcome.LaunchFailed, $"Couldn't install the driver: {ex.Message.TrimEnd('.')}.");
            }
            finally
            {
                issue.InstallCancellation = null;
            }
        }

        var installed = result.Outcome == InstallOutcome.Installed;
        try
        {
            _dispatch(() =>
            {
                issue.InstallMessage = installed ? CheckingNotice : result.Message;
                InstallNotice = installed ? CheckingNotice : result.Message;
                if (result.Outcome is InstallOutcome.DownloadFailed or InstallOutcome.BadSignature or InstallOutcome.LaunchFailed)
                    issue.ShowDownloadPage();
                issue.IsInstalling = false;
            });
        }
        finally
        {
            Interlocked.Decrement(ref _installs);   // notes can be replaced again
        }

        if (!installed) return;

        // WCH's installer gives no useful exit code, so what the adapter looks like now decides the message.
        await FreshProbeAsync().ConfigureAwait(false);
        ProbeResult? after;
        lock (_gate) after = _lastResult;
        var notice = AfterInstallNotice(after);

        // The notice and the port list are bound to the UI: change them on the UI thread.
        _dispatch(() =>
        {
            issue.InstallMessage = notice;
            InstallNotice = notice;
            try { RefreshPorts?.Invoke(); }
            catch (Exception) { /* a failed port refresh must not surface as a crash */ }
        });
    }

    /// <summary>A probe that started after WCH's installer closed (one already running may have started before).</summary>
    private async Task FreshProbeAsync()
    {
        Task? running;
        lock (_gate) running = _running;
        if (running is not null) await running.ConfigureAwait(false);
        await RunProbeAsync(force: true).ConfigureAwait(false);
    }

    private static string AfterInstallNotice(ProbeResult? after)
    {
        var wch = after is { Error: null } ? after.Adapters.Where(a => a.Family == ChipFamily.Wch).ToList() : new List<DetectedAdapter>();
        if (wch.Any(a => a.Problem == AdapterProblem.NoDriver)) return StillNoDriverNotice;
        // Has a port now, or couldn't tell (unplugged, probe failed): the driver went in as far as PSA Scan can see.
        return InstalledNotice;
    }

    private sealed class DispatchProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
