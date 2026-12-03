using System.Threading.Channels;

namespace PsaScan.Core.Transport;

/// <summary>
/// Reads a stream on a background task into a buffer, so timeouts and cancellation do not depend on the
/// underlying stream honouring cancellation tokens (Windows serial ports do not).
/// </summary>
public sealed class StreamPump : IAsyncDisposable
{
    private readonly Stream _stream;
    // Not SingleReader: that variant cannot report Reader.Count, which BufferedCount needs.
    private readonly Channel<char> _buffer = Channel.CreateUnbounded<char>(
        new UnboundedChannelOptions { SingleWriter = true });
    private readonly CancellationTokenSource _stop = new();

    public StreamPump(Stream stream)
    {
        _stream = stream;
        _ = Task.Run(PumpAsync);
    }

    private async Task PumpAsync()
    {
        var bytes = new byte[256];
        try
        {
            while (true)
            {
                var n = await _stream.ReadAsync(bytes, _stop.Token).ConfigureAwait(false);
                if (n == 0)
                {
                    _buffer.Writer.TryComplete(new AdapterDisconnectedException("The adapter closed the connection."));
                    return;
                }
                for (var i = 0; i < n; i++) _buffer.Writer.TryWrite((char)bytes[i]);
            }
        }
        catch (Exception ex)
        {
            _buffer.Writer.TryComplete(new AdapterDisconnectedException("The adapter connection was lost.", ex));
        }
    }

    /// <summary>How many characters are buffered and not yet read (for tests).</summary>
    internal int BufferedCount => _buffer.Reader.Count;

    /// <summary>Discards everything buffered so far.</summary>
    public void Discard()
    {
        while (_buffer.Reader.TryRead(out _)) { }
    }

    /// <summary>Returns the text before the next '&gt;' (consumed, not included).</summary>
    public async Task<string> ReadUntilPromptAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var sb = new System.Text.StringBuilder();
        try
        {
            while (true)
            {
                while (_buffer.Reader.TryRead(out var c))
                {
                    if (c == '>') return sb.ToString();
                    sb.Append(c);
                }
                await _buffer.Reader.WaitToReadAsync(cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The adapter did not answer in time.");
        }
        catch (ChannelClosedException ex) when (ex.InnerException is AdapterDisconnectedException inner)
        {
            throw inner;
        }
    }

    public ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _buffer.Writer.TryComplete(new AdapterDisconnectedException("The connection was closed."));
        return ValueTask.CompletedTask;
    }
}
