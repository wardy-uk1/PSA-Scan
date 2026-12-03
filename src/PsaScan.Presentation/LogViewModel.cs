using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using PsaScan.Core.Logging;

namespace PsaScan.Presentation;

public partial class LogViewModel : IDisposable
{
    private readonly TrafficLog _log;
    private readonly IFileSaver _saver;
    private readonly Action<Action> _dispatch;
    private bool _disposed;

    public LogViewModel(TrafficLog log, IFileSaver saver, Action<Action> dispatch)
    {
        _log = log;
        _saver = saver;
        _dispatch = dispatch;
        _log.EntryAdded += OnEntryAdded;
        foreach (var e in log.Entries) Entries.Add(e);
    }

    public ObservableCollection<TrafficEntry> Entries { get; } = new();

    private void OnEntryAdded(TrafficEntry entry) => _dispatch(() =>
    {
        if (!_disposed) Entries.Add(entry);
    });

    [RelayCommand]
    private Task SaveAsync() =>
        _saver.SaveTextAsync(
            $"psa-scan-log-{DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.json",
            _log.ToJson());

    public void Dispose()
    {
        _disposed = true;
        _log.EntryAdded -= OnEntryAdded;
    }
}
