namespace PsaScan.Core.Transport;

/// <summary>A link to the car that can send one diagnostic request and return its final response.</summary>
public interface IDiagnosticChannel : IAsyncDisposable
{
    string Description { get; }
    bool IsOpen { get; }
    Task OpenAsync(CancellationToken ct);

    /// <summary>
    /// Sends a request and returns the final response: positive, or a 0x7F negative response other than
    /// 0x78 (response pending, which implementations wait through).
    /// </summary>
    Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct);
}

/// <summary>No answer arrived in time (timeout or NO DATA).</summary>
public class NoResponseException : Exception
{
    public NoResponseException(string message) : base(message) { }
    public NoResponseException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>The adapter was unplugged or the connection to it was lost.</summary>
public class AdapterDisconnectedException : Exception
{
    public AdapterDisconnectedException(string message) : base(message) { }
    public AdapterDisconnectedException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>The adapter itself reported an error; its text is in <see cref="Exception.Message"/>.</summary>
public class AdapterException : Exception
{
    public AdapterException(string message) : base(message) { }
    public AdapterException(string message, Exception inner) : base(message, inner) { }
}
