using System.Globalization;
using Avalonia.Logging;

namespace PsaScan.App.Tests;

/// <summary>Collects binding warnings and errors so a test can assert that a view has none.</summary>
public sealed class BindingErrorSink : ILogSink
{
    private readonly List<string> _errors = new();
    private readonly object _gate = new();

    public IReadOnlyList<string> Errors
    {
        get { lock (_gate) return _errors.ToList(); }
    }

    public bool IsEnabled(LogEventLevel level, string area) =>
        area == LogArea.Binding && level >= LogEventLevel.Warning;

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
        Log(level, area, source, messageTemplate, Array.Empty<object?>());

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        if (!IsEnabled(level, area)) return;
        var values = string.Join(", ", propertyValues.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)));
        lock (_gate) _errors.Add($"[{level}] {messageTemplate} | {values} | source: {source}");
    }
}
