using System.Net.Sockets;
using System.Text;

namespace PsaScan.Core.Transport;

/// <summary>A raw text link to an ELM327-style adapter (serial port or Wi-Fi socket).</summary>
public interface IByteStream : IAsyncDisposable
{
    Task OpenAsync(CancellationToken ct);

    /// <summary>Throws away anything received but not yet read (e.g. a late reply to an abandoned request).</summary>
    void DiscardPendingInput();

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
    /// <param name="writeTimeoutIsDisconnect">True for serial ports: a write that times out means the adapter is gone.</param>
    public static async Task WriteAsync(Stream stream, string text, CancellationToken ct, bool writeTimeoutIsDisconnect = false)
    {
        try
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDisconnect(ex) || (writeTimeoutIsDisconnect && ex is TimeoutException))
        {
            throw new AdapterDisconnectedException("The adapter connection was lost.", ex);
        }
    }

    internal static bool IsDisconnect(Exception ex) =>
        ex is IOException or ObjectDisposedException or SocketException or InvalidOperationException or UnauthorizedAccessException;
}
