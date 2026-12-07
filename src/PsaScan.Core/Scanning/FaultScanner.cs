using PsaScan.Core.Database;
using PsaScan.Core.Protocols;
using PsaScan.Core.Transport;

namespace PsaScan.Core.Scanning;

/// <summary>Reads and clears fault codes module by module, producing one result per module.</summary>
public class FaultScanner
{
    private const int SupportedBusSpeedKbps = 500;
    private const string DisconnectedMessage = "Adapter disconnected";

    private readonly IDiagnosticChannel _ch;
    private readonly DtcCatalog _catalog;
    private readonly TimeSpan _timeout;
    private readonly Dictionary<string, IModuleProtocol> _protocols = new();

    public FaultScanner(IDiagnosticChannel ch, DtcCatalog catalog, TimeSpan timeout)
    {
        _ch = ch;
        _catalog = catalog;
        _timeout = timeout;
    }

    public Task<IReadOnlyList<ModuleScanResult>> ScanAsync(
        VehicleProfile v, IProgress<ModuleScanResult>? progress, CancellationToken ct) =>
        RunAllAsync(v, progress, ct, (m, c) => ScanOneAsync(m, clear: false, c));

    public async Task<ModuleScanResult> ClearAndRescanAsync(ModuleDefinition m, CancellationToken ct) =>
        (await ScanOneAsync(m, clear: true, ct)).Result;

    public Task<IReadOnlyList<ModuleScanResult>> ClearAllAndRescanAsync(
        VehicleProfile v, IProgress<ModuleScanResult>? progress, CancellationToken ct) =>
        RunAllAsync(v, progress, ct, (m, c) => ScanOneAsync(m, clear: true, c));

    private static async Task<IReadOnlyList<ModuleScanResult>> RunAllAsync(
        VehicleProfile v, IProgress<ModuleScanResult>? progress, CancellationToken ct,
        Func<ModuleDefinition, CancellationToken, Task<(ModuleScanResult Result, bool AdapterLost)>> one)
    {
        var results = new List<ModuleScanResult>();
        var disconnected = false;
        foreach (var module in v.Modules)
        {
            ct.ThrowIfCancellationRequested();
            ModuleScanResult result;
            if (disconnected) result = NotScanned(module);
            else (result, disconnected) = await one(module, ct);
            results.Add(result);
            progress?.Report(result);
        }
        return results;
    }

    /// <summary>Scans one module; <c>AdapterLost</c> is true when the adapter went away during it.</summary>
    private async Task<(ModuleScanResult Result, bool AdapterLost)> ScanOneAsync(ModuleDefinition module, bool clear, CancellationToken ct)
    {
        if (module.BusSpeedKbps != SupportedBusSpeedKbps)
            return (new ModuleScanResult(module, ModuleScanStatus.Unsupported, ProtocolKind.Auto, Array.Empty<ScannedFault>(),
                $"Bus speed {module.BusSpeedKbps} kbit/s not supported yet"), false);

        var kind = ProtocolKind.Auto;
        try
        {
            var protocol = await GetProtocolAsync(module, ct);
            kind = protocol.Kind;
            if (clear)
            {
                await protocol.ClearFaultsAsync(ct);
                await protocol.StartSessionAsync(ct);
            }
            var dtcs = await protocol.ReadFaultsAsync(ct);
            var faults = dtcs.Select(d => new ScannedFault(d, _catalog.Describe(d, module))).ToList();
            return (new ModuleScanResult(module,
                faults.Count > 0 ? ModuleScanStatus.FaultsFound : ModuleScanStatus.Ok, kind, faults, null), false);
        }
        catch (NoResponseException)
        {
            return (Failed(module, ModuleScanStatus.NoResponse, kind, "No response"), false);
        }
        catch (AdapterDisconnectedException)
        {
            return (NotScanned(module), true);
        }
        catch (Exception e) when (e is NegativeResponseException or UnexpectedResponseException or AdapterException)
        {
            return (Failed(module, ModuleScanStatus.Error, kind, e.Message), false);
        }
    }

    /// <summary>Returns the module's protocol with a session started, detecting it on first use.</summary>
    private async Task<IModuleProtocol> GetProtocolAsync(ModuleDefinition module, CancellationToken ct)
    {
        if (_protocols.TryGetValue(module.Id, out var cached))
        {
            await cached.StartSessionAsync(ct);
            return cached;
        }

        IModuleProtocol protocol;
        switch (module.Protocol)
        {
            case ProtocolKind.Uds:
                protocol = new UdsProtocol(_ch, module.RequestId, module.ResponseId, _timeout);
                await protocol.StartSessionAsync(ct);
                break;
            case ProtocolKind.Kwp:
                protocol = new KwpProtocol(_ch, module.RequestId, module.ResponseId, _timeout);
                await protocol.StartSessionAsync(ct);
                break;
            default:
                protocol = await ProtocolFactory.DetectAsync(_ch, module.RequestId, module.ResponseId, _timeout, ct);
                break;
        }
        _protocols[module.Id] = protocol;
        return protocol;
    }

    private static ModuleScanResult Failed(ModuleDefinition m, ModuleScanStatus status, ProtocolKind kind, string message) =>
        new(m, status, kind, Array.Empty<ScannedFault>(), message);

    private static ModuleScanResult NotScanned(ModuleDefinition m) =>
        new(m, ModuleScanStatus.NotScanned, ProtocolKind.Auto, Array.Empty<ScannedFault>(), DisconnectedMessage);
}
