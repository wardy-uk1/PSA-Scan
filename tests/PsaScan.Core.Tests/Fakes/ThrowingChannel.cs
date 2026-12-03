using PsaScan.Core.Transport;

namespace PsaScan.Core.Tests.Fakes;

/// <summary>
/// Wraps another channel and throws a scripted exception on the Nth call (1-based) or for every call
/// to a given request ID. All other calls pass through to the inner channel.
/// </summary>
public sealed class ThrowingChannel : IDiagnosticChannel
{
    private readonly IDiagnosticChannel _inner;
    private readonly Dictionary<int, Exception> _onCall = new();
    private readonly Dictionary<ushort, Exception> _onRequestId = new();

    public ThrowingChannel(IDiagnosticChannel inner) => _inner = inner;

    public int Calls { get; private set; }
    public List<(ushort RequestId, byte[] Data)> Sent { get; } = new();

    public ThrowingChannel ThrowOnCall(int callNumber, Exception ex)
    {
        _onCall[callNumber] = ex;
        return this;
    }

    public ThrowingChannel ThrowForRequestId(ushort requestId, Exception ex)
    {
        _onRequestId[requestId] = ex;
        return this;
    }

    public string Description => "Throwing";
    public bool IsOpen => _inner.IsOpen;
    public Task OpenAsync(CancellationToken ct) => _inner.OpenAsync(ct);

    public Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct)
    {
        Calls++;
        Sent.Add((requestId, request));
        if (_onCall.TryGetValue(Calls, out var byCall)) throw byCall;
        if (_onRequestId.TryGetValue(requestId, out var byId)) throw byId;
        return _inner.SendAsync(requestId, responseId, request, timeout, ct);
    }

    public ValueTask DisposeAsync() => _inner.DisposeAsync();
}
