using PsaScan.Core.Protocols;

namespace PsaScan.Core.Database;

public record ModuleDefinition(
    string Id,
    string Name,
    ProtocolKind Protocol,
    ushort RequestId,
    ushort ResponseId,
    int BusSpeedKbps,
    bool Verified,
    string Source,
    IReadOnlyDictionary<string, string> Dtcs,
    string? DocsSearch = null);
