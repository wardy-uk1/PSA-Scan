namespace PsaScan.App.Docs;

/// <summary>What the Docs page needs from <see cref="DocsServer"/> (an interface so page tests can use a fake).</summary>
public interface IDocsServer : IAsyncDisposable
{
    /// <summary>Starts listening on a free port on 127.0.0.1.</summary>
    Task StartAsync();

    /// <summary>The address to open, with this run's token: <c>http://127.0.0.1:&lt;port&gt;/index.html?t=&lt;token&gt;</c>.</summary>
    Uri EntryUrl { get; }

    /// <summary>Opens the car with this VIN (or ServiceBook's home) and searches its documents.</summary>
    void Navigate(string? vin, string? search);
}
