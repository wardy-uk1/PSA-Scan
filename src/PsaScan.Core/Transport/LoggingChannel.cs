using PsaScan.Core.Logging;

namespace PsaScan.Core.Transport;

/// <summary>Wraps a channel and records every request, response and error in a <see cref="TrafficLog"/>.</summary>
public sealed class LoggingChannel : IDiagnosticChannel
{
    private readonly TrafficLog _log;

    public LoggingChannel(IDiagnosticChannel inner, TrafficLog log)
    {
        Inner = inner;
        _log = log;
    }

    public IDiagnosticChannel Inner { get; }
    public string Description => Inner.Description;
    public bool IsOpen => Inner.IsOpen;

    public Task OpenAsync(CancellationToken ct) => Inner.OpenAsync(ct);

    public async Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct)
    {
        _log.Add(new TrafficEntry(DateTimeOffset.UtcNow, TrafficDirection.Request, requestId, request, null));
        try
        {
            var response = await Inner.SendAsync(requestId, responseId, request, timeout, ct).ConfigureAwait(false);
            _log.Add(new TrafficEntry(DateTimeOffset.UtcNow, TrafficDirection.Response, responseId, response, null));
            return response;
        }
        catch (Exception ex)
        {
            _log.Add(new TrafficEntry(DateTimeOffset.UtcNow, TrafficDirection.Error, requestId, Array.Empty<byte>(), ex.Message));
            throw;
        }
    }

    public ValueTask DisposeAsync() => Inner.DisposeAsync();
}
