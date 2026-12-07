using System.Collections.Specialized;
using Avalonia.Controls;
using PsaScan.Presentation;

namespace PsaScan.App.Views;

public partial class LogPage : UserControl
{
    private LogViewModel? _watched;

    public LogPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_watched is not null) _watched.Entries.CollectionChanged -= OnEntriesChanged;
            _watched = DataContext as LogViewModel;
            if (_watched is not null) _watched.Entries.CollectionChanged += OnEntriesChanged;
        };
    }

    /// <summary>Keeps the newest line in view while "Follow new lines" is ticked.</summary>
    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (AutoScroll.IsChecked == true && e.Action == NotifyCollectionChangedAction.Add && _watched is { Entries.Count: > 0 } vm)
            LogList.ScrollIntoView(vm.Entries.Count - 1);
    }
}
