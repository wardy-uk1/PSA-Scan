using System.Net.Sockets;

namespace PsaScan.Core.Transport;

/// <summary>ELM327 over Wi-Fi (a TCP socket, usually 192.168.0.10:35000).</summary>
public sealed class TcpByteStream : IByteStream
{
    private readonly string _host;
    private readonly int _port;
    private readonly TcpClient _client = new();
    private NetworkStream? _stream;
    private StreamPump? _pump;

    public TcpByteStream(string host, int port = 35000)
    {
        _host = host;
        _port = port;
    }

    public async Task OpenAsync(CancellationToken ct)
    {
        try
        {
            await _client.ConnectAsync(_host, _port, ct).ConfigureAwait(false);
            _stream = _client.GetStream();
            _pump = new StreamPump(_stream);
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException)
        {
            throw new AdapterDisconnectedException($"Could not connect to {_host}:{_port}: {ex.Message}", ex);
        }
    }

    private NetworkStream Stream => _stream ?? throw new InvalidOperationException("The connection is not open.");

    public Task WriteAsync(string text, CancellationToken ct) => StreamHelper.WriteAsync(Stream, text, ct);

    public void DiscardPendingInput() => _pump?.Discard();

    public Task<string> ReadUntilPromptAsync(TimeSpan timeout, CancellationToken ct) =>
        (_pump ?? throw new InvalidOperationException("The connection is not open.")).ReadUntilPromptAsync(timeout, ct);

    public async ValueTask DisposeAsync()
    {
        if (_pump is not null) await _pump.DisposeAsync().ConfigureAwait(false);
        _client.Dispose();
    }
}
