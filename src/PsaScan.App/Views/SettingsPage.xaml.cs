using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Appearance;

namespace PsaScan.App.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
    }

    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        // The initial IsChecked="True" raises Checked while the page is being built; ignore that one.
        if (!IsLoaded) return;

        var window = Window.GetWindow(this) as MainWindow;
        if (ThemeSystem.IsChecked == true)
        {
            ApplicationThemeManager.ApplySystemTheme();
            window?.FollowSystemTheme(true);
        }
        else
        {
            window?.FollowSystemTheme(false);
            ApplicationThemeManager.Apply(ThemeDark.IsChecked == true ? ApplicationTheme.Dark : ApplicationTheme.Light);
        }
    }
}
