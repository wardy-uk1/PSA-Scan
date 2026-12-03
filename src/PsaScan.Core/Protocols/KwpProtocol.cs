using PsaScan.Core.Transport;

namespace PsaScan.Core.Protocols;

/// <summary>KWP fault conversation with one module.</summary>
public sealed class KwpProtocol : IModuleProtocol
{
    private readonly IDiagnosticChannel _ch;
    private readonly ushort _req;
    private readonly ushort _resp;
    private readonly TimeSpan _timeout;

    public KwpProtocol(IDiagnosticChannel ch, ushort req, ushort resp, TimeSpan timeout)
    {
        _ch = ch;
        _req = req;
        _resp = resp;
        _timeout = timeout;
    }

    public ProtocolKind Kind => ProtocolKind.Kwp;

    public async Task StartSessionAsync(CancellationToken ct)
    {
        var r = await _ch.SendAsync(_req, _resp, new byte[] { 0x10, 0xC0 }, _timeout, ct);
        NegativeResponse.ThrowIfNegative(r, 0x10);
    }

    public async Task<IReadOnlyList<Dtc>> ReadFaultsAsync(CancellationToken ct)
    {
        var r = await _ch.SendAsync(_req, _resp, new byte[] { 0x17, 0xFF, 0x00 }, _timeout, ct);
        NegativeResponse.ThrowIfNegative(r, 0x17);
        return DtcDecoder.DecodeKwp(r);
    }

    public async Task ClearFaultsAsync(CancellationToken ct)
    {
        var r = await _ch.SendAsync(_req, _resp, new byte[] { 0x14, 0xFF, 0x00 }, _timeout, ct);
        NegativeResponse.ThrowIfNegative(r, 0x14);
    }
}
