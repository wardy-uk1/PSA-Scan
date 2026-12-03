using PsaScan.Core.Transport;

namespace PsaScan.Core.Protocols;

/// <summary>UDS fault conversation with one module.</summary>
public sealed class UdsProtocol : IModuleProtocol
{
    private readonly IDiagnosticChannel _ch;
    private readonly ushort _req;
    private readonly ushort _resp;
    private readonly TimeSpan _timeout;

    public UdsProtocol(IDiagnosticChannel ch, ushort req, ushort resp, TimeSpan timeout)
    {
        _ch = ch;
        _req = req;
        _resp = resp;
        _timeout = timeout;
    }

    public ProtocolKind Kind => ProtocolKind.Uds;

    public async Task StartSessionAsync(CancellationToken ct)
    {
        var r = await _ch.SendAsync(_req, _resp, new byte[] { 0x10, 0x03 }, _timeout, ct);
        NegativeResponse.ThrowIfNegative(r, 0x10);
    }

    public async Task<IReadOnlyList<Dtc>> ReadFaultsAsync(CancellationToken ct)
    {
        var r = await _ch.SendAsync(_req, _resp, new byte[] { 0x19, 0x02, 0x09 }, _timeout, ct);
        NegativeResponse.ThrowIfNegative(r, 0x19);
        return DtcDecoder.DecodeUds(r);
    }

    public async Task ClearFaultsAsync(CancellationToken ct)
    {
        var r = await _ch.SendAsync(_req, _resp, new byte[] { 0x14, 0xFF, 0xFF, 0xFF }, _timeout, ct);
        NegativeResponse.ThrowIfNegative(r, 0x14);
    }
}
