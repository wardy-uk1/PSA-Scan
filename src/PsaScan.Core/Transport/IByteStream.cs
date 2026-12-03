using System.Net.Sockets;
using System.Text;

namespace PsaScan.Core.Transport;

/// <summary>A raw text link to an ELM327-style adapter (serial port or Wi-Fi socket).</summary>
public interface IByteStream : IAsyncDisposable
{
    Task OpenAsync(CancellationToken ct);
    Task WriteAsync(string text, CancellationToken ct);

    /// <summary>
    /// Reads until the adapter's '&gt;' prompt and returns the text before it (the prompt is not included).
    /// Throws <see cref="AdapterDisconnectedException"/> if the port or socket closes and
    /// <see cref="TimeoutException"/> if no prompt arrives in time.
    /// </summary>
    Task<string> ReadUntilPromptAsync(TimeSpan timeout, CancellationToken ct);
}

/// <summary>Shared plumbing for the real streams.</summary>
internal static class StreamHelper
{
    public static async Task WriteAsync(Stream stream, string text, CancellationToken ct)
    {
        try
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDisconnect(ex))
        {
            throw new AdapterDisconnectedException("The adapter connection was lost.", ex);
        }
    }

    public static async Task<string> ReadUntilPromptAsync(Stream stream, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var sb = new StringBuilder();
        var buffer = new byte[256];
        try
        {
            while (true)
            {
                var n = await stream.ReadAsync(buffer, timeoutCts.Token).ConfigureAwait(false);
                if (n == 0) throw new AdapterDisconnectedException("The adapter closed the connection.");
                for (var i = 0; i < n; i++)
                {
                    var c = (char)buffer[i];
                    if (c == '>') return sb.ToString();
                    sb.Append(c);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The adapter did not answer in time.");
        }
        catch (Exception ex) when (IsDisconnect(ex))
        {
            throw new AdapterDisconnectedException("The adapter connection was lost.", ex);
        }
    }

    private static bool IsDisconnect(Exception ex) =>
        ex is IOException or ObjectDisposedException or SocketException or InvalidOperationException or UnauthorizedAccessException;
}
