using CommunityToolkit.Mvvm.ComponentModel;
using PsaScan.Core.Database;
using PsaScan.Core.Scanning;

namespace PsaScan.Presentation;

public partial class ModuleRowViewModel : ObservableObject
{
    public ModuleRowViewModel(ModuleDefinition module)
    {
        Module = module;
    }

    public ModuleDefinition Module { get; }
    public string Name => Module.Name;
    public bool IsUnverified => !Module.Verified;

    [ObservableProperty] private string statusText = "Waiting…";
    [ObservableProperty] private int faultCount;
    [ObservableProperty] private IReadOnlyList<ScannedFault> faults = Array.Empty<ScannedFault>();
    [ObservableProperty] private bool isSelected;

    /// <summary>Same words as the saved report.</summary>
    public void Update(ModuleScanResult r)
    {
        Faults = r.Faults;
        FaultCount = r.Faults.Count;
        StatusText = r.Status switch
        {
            ModuleScanStatus.Ok => "No faults",
            ModuleScanStatus.FaultsFound => $"{r.Faults.Count} fault(s)",
            ModuleScanStatus.NoResponse => "No response",
            ModuleScanStatus.Error => $"Error: {r.Message}",
            ModuleScanStatus.Unsupported => $"Not supported: {r.Message}",
            ModuleScanStatus.NotScanned => $"Not scanned: {r.Message}",
            _ => r.Status.ToString(),
        };
    }

    public void Reset()
    {
        Faults = Array.Empty<ScannedFault>();
        FaultCount = 0;
        StatusText = "Waiting…";
    }
}
