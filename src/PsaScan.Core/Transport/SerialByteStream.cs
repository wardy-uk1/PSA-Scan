using System.IO.Ports;

namespace PsaScan.Core.Transport;

/// <summary>ELM327 over a (USB or Bluetooth) serial port.</summary>
public sealed class SerialByteStream : IByteStream
{
    private readonly SerialPort _port;
    private StreamPump? _pump;

    public SerialByteStream(string portName, int baud = 38400)
    {
        // A write that cannot finish in 2 s means the adapter is gone (unplugged or Bluetooth dropped).
        _port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One) { WriteTimeout = 2000 };
    }

    public Task OpenAsync(CancellationToken ct)
    {
        try
        {
            _port.Open();
            _pump = new StreamPump(_port.BaseStream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new AdapterDisconnectedException($"Could not open {_port.PortName}: {ex.Message}", ex);
        }
        return Task.CompletedTask;
    }

    public Task WriteAsync(string text, CancellationToken ct) =>
        StreamHelper.WriteAsync(_port.BaseStream, text, ct, writeTimeoutIsDisconnect: true);

    public void DiscardPendingInput() => _pump?.Discard();

    public Task<string> ReadUntilPromptAsync(TimeSpan timeout, CancellationToken ct) =>
        (_pump ?? throw new InvalidOperationException("The port is not open.")).ReadUntilPromptAsync(timeout, ct);

    public async ValueTask DisposeAsync()
    {
        if (_pump is not null) await _pump.DisposeAsync().ConfigureAwait(false);
        _port.Dispose();
    }
}
