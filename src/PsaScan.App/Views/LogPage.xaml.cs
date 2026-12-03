using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PsaScan.Presentation;

namespace PsaScan.App.Views;

public partial class LogPage : UserControl
{
    private INotifyCollectionChanged? _entries;

    public LogPage()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    // View-only behaviour: keep the newest line in view while "Follow new lines" is ticked.
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_entries is not null) _entries.CollectionChanged -= OnEntriesChanged;
        _entries = (e.NewValue as LogViewModel)?.Entries;
        if (_entries is not null) _entries.CollectionChanged += OnEntriesChanged;
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || AutoScroll.IsChecked != true) return;
        Dispatcher.InvokeAsync(() =>
        {
            var count = EntryList.Items.Count;
            if (count > 0) EntryList.ScrollIntoView(EntryList.Items[count - 1]);
        }, DispatcherPriority.Background);
    }
}
