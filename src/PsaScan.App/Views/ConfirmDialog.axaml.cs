using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PsaScan.App.Views;

/// <summary>A small modal box: a Yes/No question, or an error with an OK button.</summary>
public partial class ConfirmDialog : Window
{
    public enum Kind { YesNo, Error }

    public ConfirmDialog() : this(string.Empty, Kind.YesNo) { }

    public ConfirmDialog(string message, Kind kind)
    {
        InitializeComponent();
        MessageText.Text = message;
        var yesNo = kind == Kind.YesNo;
        YesButton.IsVisible = yesNo;
        NoButton.IsVisible = yesNo;
        OkButton.IsVisible = !yesNo;
        // "No" is the safe default for questions: Enter does not clear anything by accident.
        NoButton.IsDefault = yesNo;
    }

    /// <summary>True when the user picked Yes.</summary>
    public bool Result { get; private set; }

    private void OnYes(object? sender, RoutedEventArgs e)
    {
        Result = true;
        Close(true);
    }

    private void OnNo(object? sender, RoutedEventArgs e)
    {
        Result = false;
        Close(false);
    }
}
