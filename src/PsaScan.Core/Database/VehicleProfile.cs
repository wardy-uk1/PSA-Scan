namespace PsaScan.Core.Database;

public record VehicleProfile(
    string Id,
    string Name,
    IReadOnlyList<string> VinPatterns,
    IReadOnlyList<ModuleDefinition> Modules);
