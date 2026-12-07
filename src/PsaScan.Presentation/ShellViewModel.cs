using CommunityToolkit.Mvvm.ComponentModel;

namespace PsaScan.Presentation;

public record NavItem(string Title, bool IsEnabled, string? ToolTip);

public partial class ShellViewModel : ObservableObject
{
    private const string LaterVersion = "Coming in a later version";

    public ShellViewModel(ConnectionViewModel connection, FaultsViewModel faults, LogViewModel log)
    {
        Connection = connection;
        Faults = faults;
        Log = log;
        NavItems = new[]
        {
            new NavItem("Vehicle", true, null),
            new NavItem("Faults", true, null),
            new NavItem("Live data", false, LaterVersion),
            new NavItem("Coding", false, LaterVersion),
            new NavItem("Service", false, LaterVersion),
            new NavItem("Log", true, null),
            new NavItem("Settings", true, null),
        };
        selectedNav = NavItems[0];
    }

    public ConnectionViewModel Connection { get; }
    public FaultsViewModel Faults { get; }
    public LogViewModel Log { get; }
    public IReadOnlyList<NavItem> NavItems { get; }

    [ObservableProperty] private NavItem selectedNav;
}
