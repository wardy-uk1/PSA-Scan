using CommunityToolkit.Mvvm.ComponentModel;

namespace PsaScan.Presentation;

public record NavItem(string Title, bool IsEnabled, string? ToolTip);

public partial class ShellViewModel : ObservableObject
{
    private const string LaterVersion = "Coming in a later version";

    public ShellViewModel(ConnectionViewModel connection, FaultsViewModel faults, LogViewModel log, DocsViewModel docs)
    {
        Connection = connection;
        Faults = faults;
        Log = log;
        Docs = docs;
        NavItems = new[]
        {
            new NavItem("Vehicle", true, null),
            new NavItem("Faults", true, null),
            new NavItem("Live data", false, LaterVersion),
            new NavItem("Coding", false, LaterVersion),
            new NavItem("Service", false, LaterVersion),
            new NavItem("Docs", true, "Workshop documents from ServiceBook"),
            new NavItem("Log", true, null),
            new NavItem("Settings", true, null),
        };
        selectedNav = NavItems[0];

        // Clicking a fault code opens its documents on the Docs page.
        faults.DocsRequested += (_, lookup) =>
        {
            docs.Show(lookup);
            SelectedNav = NavItems.First(n => n.Title == "Docs");
        };
    }

    public ConnectionViewModel Connection { get; }
    public FaultsViewModel Faults { get; }
    public LogViewModel Log { get; }
    public DocsViewModel Docs { get; }
    public IReadOnlyList<NavItem> NavItems { get; }

    [ObservableProperty] private NavItem selectedNav;
}
