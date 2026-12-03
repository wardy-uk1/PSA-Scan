using PsaScan.Core.Database;
using PsaScan.Core.Protocols;

namespace PsaScan.Core.Scanning;

public enum ModuleScanStatus { Ok, FaultsFound, NoResponse, Error, Unsupported, NotScanned }

public record ScannedFault(Dtc Dtc, string Description);

public record ModuleScanResult(
    ModuleDefinition Module,
    ModuleScanStatus Status,
    ProtocolKind DetectedProtocol,
    IReadOnlyList<ScannedFault> Faults,
    string? Message);
