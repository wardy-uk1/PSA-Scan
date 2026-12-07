using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PsaScan.Presentation;

/// <summary>A fault the user clicked, and the words used to search the car's documents for it.</summary>
public sealed record DocsLookup(string Code, string Description, string ModuleName, string SearchText);

/// <summary>What the Docs page should show: the car (by VIN, when one was read) and an optional search.</summary>
public sealed record DocsNavigation(string? Vin, string? Search);

/// <summary>
/// The Docs page: ServiceBook's workshop documents for the connected car. The view hosts
/// ServiceBook's screens and carries out <see cref="NavigationRequested"/>.
/// </summary>
public partial class DocsViewModel : ObservableObject
{
    private readonly ConnectionViewModel _connection;

    public DocsViewModel(ConnectionViewModel connection)
    {
        _connection = connection;
        _connection.PropertyChanged += OnConnectionChanged;
    }

    /// <summary>Raised when the page should open a car and/or search. Also kept in <see cref="LastNavigation"/>
    /// for a view that starts after the request was made.</summary>
    public event EventHandler<DocsNavigation>? NavigationRequested;

    public DocsNavigation? LastNavigation { get; private set; }

    public string? Vin => _connection.Vin;

    public string Hint => Vin is null
        ? "No VIN has been read from the car yet, so pick your car in ServiceBook below. It's remembered in My garage."
        : $"Documents for the car with VIN {Vin}.";

    /// <summary>Set while showing documents for a clicked fault code.</summary>
    [ObservableProperty] private DocsLookup? lookup;

    public string LookupText => Lookup is null
        ? ""
        : $"{Lookup.Code} ({Lookup.ModuleName}): searched for “{Lookup.SearchText}”. Citroën's documents don't list fault codes, so this finds the part by name.";

    partial void OnLookupChanged(DocsLookup? value) => OnPropertyChanged(nameof(LookupText));

    public void Show(DocsLookup lookup)
    {
        Lookup = lookup;
        Request(new DocsNavigation(Vin, lookup.SearchText));
    }

    [RelayCommand]
    private void ClearLookup() => Lookup = null;

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ConnectionViewModel.Vin)) return;
        OnPropertyChanged(nameof(Vin));
        OnPropertyChanged(nameof(Hint));
        // Open the manuals for the car as soon as its VIN is read.
        if (Vin is not null) Request(new DocsNavigation(Vin, null));
    }

    private void Request(DocsNavigation navigation)
    {
        LastNavigation = navigation;
        NavigationRequested?.Invoke(this, navigation);
    }
}
