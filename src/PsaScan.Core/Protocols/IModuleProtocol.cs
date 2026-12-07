using PsaScan.Core.Transport;

namespace PsaScan.Core.Protocols;

public enum ProtocolKind { Auto, Uds, Kwp }

/// <summary>Fault-code conversation with one module. Callers start a session before reading or clearing.</summary>
public interface IModuleProtocol
{
    ProtocolKind Kind { get; }
    Task StartSessionAsync(CancellationToken ct);
    Task<IReadOnlyList<Dtc>> ReadFaultsAsync(CancellationToken ct);
    Task ClearFaultsAsync(CancellationToken ct);
}

public static class ProtocolFactory
{
    /// <summary>
    /// Tries UDS then KWP and returns the protocol whose session started. Throws NoResponseException if the
    /// module answered neither; if it answered but rejected both, throws the KWP rejection (else the UDS one).
    /// Adapter errors and cancellation propagate immediately.
    /// </summary>
    public static async Task<IModuleProtocol> DetectAsync(
        IDiagnosticChannel ch, ushort req, ushort resp, TimeSpan timeout, CancellationToken ct)
    {
        var uds = new UdsProtocol(ch, req, resp, timeout);
        Exception udsError;
        try
        {
            await uds.StartSessionAsync(ct);
            return uds;
        }
        catch (Exception e) when (e is NegativeResponseException or UnexpectedResponseException or NoResponseException)
        {
            udsError = e;
        }

        var kwp = new KwpProtocol(ch, req, resp, timeout);
        try
        {
            await kwp.StartSessionAsync(ct);
            return kwp;
        }
        catch (Exception e) when (e is NegativeResponseException or UnexpectedResponseException or NoResponseException)
        {
            if (udsError is NoResponseException && e is NoResponseException)
                throw new NoResponseException("Module did not answer UDS or KWP");
            if (e is not NoResponseException)
                throw;
            throw udsError;
        }
    }
}
