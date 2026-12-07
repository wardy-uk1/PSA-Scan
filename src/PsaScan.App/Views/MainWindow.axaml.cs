using Avalonia.Controls;
using PsaScan.Presentation;

namespace PsaScan.App.Views;

public partial class MainWindow : Window
{
    /// <summary>For the XAML designer only; the app uses <see cref="MainWindow(ShellViewModel)"/>.</summary>
    public MainWindow() => InitializeComponent();

    public MainWindow(ShellViewModel shell)
    {
        InitializeComponent();
        DataContext = shell;
    }
}
