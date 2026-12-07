namespace PsaScan.Core.Protocols;

/// <summary>Which diagnostic protocol produced a DTC; decides what the status byte means.</summary>
public enum DtcKind { Uds, Kwp }

public record Dtc(string Code, byte? FailureType, byte Status, string RawHex, DtcKind Kind = DtcKind.Uds)
{
    public bool IsCurrent => Kind == DtcKind.Kwp ? (Status & 0x40) != 0 : (Status & 0x01) != 0;
    public bool IsStored => Kind == DtcKind.Kwp || (Status & 0x08) != 0;
    public bool IsPending => Kind == DtcKind.Uds && (Status & 0x04) != 0;
}
