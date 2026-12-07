using PsaScan.Presentation;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace PsaScan.App;

public partial class MainWindow : FluentWindow
{
    public MainWindow(ShellViewModel shell)
    {
        InitializeComponent();
        DataContext = shell;

        // Light/dark follows Windows until the user picks one in Settings.
        ApplicationThemeManager.ApplySystemTheme();
        Loaded += (_, _) => FollowSystemTheme(true);
    }

    private bool _watchingSystemTheme;

    /// <summary>Starts or stops following the Windows light/dark setting.</summary>
    public void FollowSystemTheme(bool follow)
    {
        if (follow && !_watchingSystemTheme)
        {
            SystemThemeWatcher.Watch(this);
            _watchingSystemTheme = true;
        }
        else if (!follow && _watchingSystemTheme)
        {
            SystemThemeWatcher.UnWatch(this);
            _watchingSystemTheme = false;
        }
    }
}
