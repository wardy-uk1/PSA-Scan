using System.IO.Ports;

namespace PsaScan.Core.Transport;

/// <summary>ELM327 over a (USB or Bluetooth) serial port.</summary>
public sealed class SerialByteStream : IByteStream
{
    private readonly SerialPort _port;

    public SerialByteStream(string portName, int baud = 38400)
    {
        _port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One);
    }

    public Task OpenAsync(CancellationToken ct)
    {
        try
        {
            _port.Open();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new AdapterDisconnectedException($"Could not open {_port.PortName}: {ex.Message}", ex);
        }
        return Task.CompletedTask;
    }

    public Task WriteAsync(string text, CancellationToken ct) => StreamHelper.WriteAsync(_port.BaseStream, text, ct);

    public Task<string> ReadUntilPromptAsync(TimeSpan timeout, CancellationToken ct) =>
        StreamHelper.ReadUntilPromptAsync(_port.BaseStream, timeout, ct);

    public ValueTask DisposeAsync()
    {
        _port.Dispose();
        return ValueTask.CompletedTask;
    }
}
