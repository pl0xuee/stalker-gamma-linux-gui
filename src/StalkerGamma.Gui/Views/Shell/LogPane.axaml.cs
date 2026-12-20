using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using StalkerGamma.Gui.Services.Shell;

namespace StalkerGamma.Gui.Views.Shell;

/// <summary>
/// The activity log pane. Tails new lines while Follow is on: without that it stays pinned to the
/// first line while an install scrolls thousands of entries past.
/// </summary>
public partial class LogPane : UserControl
{
    public LogPane()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as ActivityLog);
    }

    private void Attach(ActivityLog? log)
    {
        if (_log is not null)
        {
            _log.Lines.CollectionChanged -= OnLinesChanged;
            _log.PropertyChanged -= OnLogPropertyChanged;
        }
        _log = log;
        if (_log is not null)
        {
            _log.Lines.CollectionChanged += OnLinesChanged;
            _log.PropertyChanged += OnLogPropertyChanged;
            ScrollToEnd();
        }
    }

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add)
        {
            ScrollToEnd();
        }
    }

    private void OnLogPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ActivityLog.IsOpen) or nameof(ActivityLog.Follow))
        {
            ScrollToEnd();
        }
    }

    private void ScrollToEnd()
    {
        if (_log is not { IsOpen: true, Follow: true } || _scrollQueued)
        {
            return;
        }
        // Batch a burst of lines into one scroll, after layout has measured the new rows.
        _scrollQueued = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                _scrollQueued = false;
                if (LineList.ItemCount > 0)
                {
                    LineList.ScrollIntoView(LineList.ItemCount - 1);
                }
            },
            DispatcherPriority.Background
        );
    }

    private ActivityLog? _log;
    private bool _scrollQueued;
}
