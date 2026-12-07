using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;

namespace PsaScan.App.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();

        // Start with the radio button that matches the theme in use.
        var current = Application.Current?.RequestedThemeVariant;
        (current == ThemeVariant.Dark ? ThemeDark : current == ThemeVariant.Light ? ThemeLight : ThemeSystem).IsChecked = true;

        ThemeSystem.IsCheckedChanged += OnThemeChanged;
        ThemeLight.IsCheckedChanged += OnThemeChanged;
        ThemeDark.IsCheckedChanged += OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true } picked || Application.Current is not { } app) return;
        // ThemeVariant.Default follows the operating system's light/dark setting.
        app.RequestedThemeVariant =
            picked == ThemeDark ? ThemeVariant.Dark :
            picked == ThemeLight ? ThemeVariant.Light :
            ThemeVariant.Default;
    }
}
