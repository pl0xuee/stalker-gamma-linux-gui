using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;

namespace StalkerGamma.Gui.Controls;

public enum ModProgressFilter
{
    Active,
    All,
    Failed,
}

/// <summary>The "218 done · 3 waiting" row that stands in for finished work under the Active filter.</summary>
public sealed record ModProgressSummary(int Done, int Queued, ICommand ShowAllCommand)
{
    public string Text =>
        (Done, Queued) switch
        {
            (> 0, > 0) => $"{Done} done · {Queued} waiting",
            (_, > 0) => $"{Queued} waiting",
            _ => $"{Done} done",
        };
}

/// <summary>
/// The "Activity" card that lists per-mod progress during an install or update.
/// </summary>
/// <remarks>
/// <para>
/// ItemsSource takes any collection of row objects; see <see cref="ModProgressEntry"/> for the
/// property names it reads. Rows that raise PropertyChanged update in place, and an
/// INotifyCollectionChanged source is followed as it grows.
/// </para>
/// <para>
/// The Active filter (default) pins running rows on top, then failures with their error, then
/// one summary row for everything finished or waiting. All lists every row in source order;
/// Failed lists only failures and is disabled while there are none. Re-sorting is coalesced to
/// once per 200 ms so a busy install does not reshuffle rows under the pointer.
/// </para>
/// <para>
/// With no rows the control hides itself, so a page never shows an empty table. Give it a
/// bounded height (a star row) so long lists scroll inside the card.
/// </para>
/// </remarks>
[TemplatePart("PART_FilterActive", typeof(ToggleButton))]
[TemplatePart("PART_FilterAll", typeof(ToggleButton))]
[TemplatePart("PART_FilterFailed", typeof(ToggleButton))]
public class ModProgressGrid : TemplatedControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<ModProgressGrid, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<ModProgressFilter> FilterProperty =
        AvaloniaProperty.Register<ModProgressGrid, ModProgressFilter>(nameof(Filter));

    public static readonly StyledProperty<string> TitleProperty = AvaloniaProperty.Register<
        ModProgressGrid,
        string
    >(nameof(Title), "Activity");

    public static readonly DirectProperty<ModProgressGrid, IEnumerable?> RowsProperty =
        AvaloniaProperty.RegisterDirect<ModProgressGrid, IEnumerable?>(nameof(Rows), o => o.Rows);

    public static readonly DirectProperty<ModProgressGrid, int> TotalCountProperty =
        AvaloniaProperty.RegisterDirect<ModProgressGrid, int>(nameof(TotalCount), o => o.TotalCount);

    public static readonly DirectProperty<ModProgressGrid, int> ActiveCountProperty =
        AvaloniaProperty.RegisterDirect<ModProgressGrid, int>(
            nameof(ActiveCount),
            o => o.ActiveCount
        );

    public static readonly DirectProperty<ModProgressGrid, int> FailedCountProperty =
        AvaloniaProperty.RegisterDirect<ModProgressGrid, int>(
            nameof(FailedCount),
            o => o.FailedCount
        );

    private static readonly TimeSpan RefilterDelay = TimeSpan.FromMilliseconds(200);

    private readonly ObservableCollection<ModProgressEntry> _entries = [];
    private readonly Dictionary<object, ModProgressEntry> _bySource = new(
        ReferenceEqualityComparer.Instance
    );
    private readonly DispatcherTimer _refilterTimer;
    private readonly ICommand _showAll;
    private INotifyCollectionChanged? _observed;
    private bool _isAttached;

    private ToggleButton? _filterActive;
    private ToggleButton? _filterAll;
    private ToggleButton? _filterFailed;

    private IEnumerable? _rows;
    private int _totalCount;
    private int _activeCount;
    private int _failedCount;

    public ModProgressGrid()
    {
        _refilterTimer = new DispatcherTimer { Interval = RefilterDelay };
        _refilterTimer.Tick += (_, _) =>
        {
            _refilterTimer.Stop();
            Refilter();
        };
        _showAll = new RelayCommand(() => SetCurrentValue(FilterProperty, ModProgressFilter.All));
        SetCurrentValue(IsVisibleProperty, false);
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public ModProgressFilter Filter
    {
        get => GetValue(FilterProperty);
        set => SetValue(FilterProperty, value);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>What the list shows under the current filter: entries and, under Active, a summary.</summary>
    public IEnumerable? Rows
    {
        get => _rows;
        private set => SetAndRaise(RowsProperty, ref _rows, value);
    }

    public int TotalCount
    {
        get => _totalCount;
        private set => SetAndRaise(TotalCountProperty, ref _totalCount, value);
    }

    public int ActiveCount
    {
        get => _activeCount;
        private set => SetAndRaise(ActiveCountProperty, ref _activeCount, value);
    }

    public int FailedCount
    {
        get => _failedCount;
        private set => SetAndRaise(FailedCountProperty, ref _failedCount, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        foreach (var button in new[] { _filterActive, _filterAll, _filterFailed })
        {
            if (button is not null)
            {
                button.Click -= OnFilterClick;
            }
        }

        _filterActive = e.NameScope.Find<ToggleButton>("PART_FilterActive");
        _filterAll = e.NameScope.Find<ToggleButton>("PART_FilterAll");
        _filterFailed = e.NameScope.Find<ToggleButton>("PART_FilterFailed");

        foreach (var button in new[] { _filterActive, _filterAll, _filterFailed })
        {
            if (button is not null)
            {
                button.Click += OnFilterClick;
            }
        }
        UpdateFilterButtons();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        Subscribe(ItemsSource);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        Unsubscribe();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty && _isAttached)
        {
            Unsubscribe();
            Subscribe(ItemsSource);
        }
        else if (change.Property == FilterProperty)
        {
            Refilter();
        }
    }

    private void OnFilterClick(object? sender, RoutedEventArgs e)
    {
        var filter =
            sender == _filterAll ? ModProgressFilter.All
            : sender == _filterFailed ? ModProgressFilter.Failed
            : ModProgressFilter.Active;
        SetCurrentValue(FilterProperty, filter);
        // Clicking the checked filter again would untoggle it; a segmented control stays put.
        UpdateFilterButtons();
    }

    private void Subscribe(IEnumerable? source)
    {
        if (source is not null)
        {
            foreach (var item in source)
            {
                if (item is not null)
                {
                    _entries.Add(GetOrCreateEntry(item));
                }
            }
            if (source is INotifyCollectionChanged observable)
            {
                _observed = observable;
                observable.CollectionChanged += OnSourceCollectionChanged;
            }
        }
        Refilter();
    }

    private void Unsubscribe()
    {
        _refilterTimer.Stop();
        if (_observed is not null)
        {
            _observed.CollectionChanged -= OnSourceCollectionChanged;
            _observed = null;
        }
        foreach (var entry in _bySource.Values)
        {
            entry.Detach();
        }
        _bySource.Clear();
        _entries.Clear();
    }

    private ModProgressEntry GetOrCreateEntry(object source)
    {
        if (!_bySource.TryGetValue(source, out var entry))
        {
            entry = new ModProgressEntry(source, _ => ScheduleRefilter());
            entry.Attach();
            _bySource[source] = entry;
        }
        return entry;
    }

    private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (
            e.Action == NotifyCollectionChangedAction.Add
            && e.NewItems is not null
            && e.NewStartingIndex >= 0
            && e.NewStartingIndex <= _entries.Count
        )
        {
            var index = e.NewStartingIndex;
            foreach (var item in e.NewItems)
            {
                if (item is not null)
                {
                    _entries.Insert(index++, GetOrCreateEntry(item));
                }
            }
        }
        else
        {
            Resync();
        }
        ScheduleRefilter();
    }

    // Replace, Move, Remove and Reset: rebuild the mirror from the source, keeping existing entries.
    private void Resync()
    {
        var current = new HashSet<object>(ReferenceEqualityComparer.Instance);
        List<ModProgressEntry> ordered = [];
        if (ItemsSource is { } source)
        {
            foreach (var item in source)
            {
                if (item is not null && current.Add(item))
                {
                    ordered.Add(GetOrCreateEntry(item));
                }
            }
        }
        foreach (var stale in _bySource.Keys.Where(k => !current.Contains(k)).ToList())
        {
            _bySource[stale].Detach();
            _bySource.Remove(stale);
        }
        _entries.Clear();
        foreach (var entry in ordered)
        {
            _entries.Add(entry);
        }
    }

    private void ScheduleRefilter()
    {
        if (!_refilterTimer.IsEnabled)
        {
            _refilterTimer.Start();
        }
    }

    private void Refilter()
    {
        _refilterTimer.Stop();

        int active = 0, failed = 0, done = 0, queued = 0;
        foreach (var entry in _entries)
        {
            switch (entry.State)
            {
                case ModProgressState.Active:
                    active++;
                    break;
                case ModProgressState.Failed:
                    failed++;
                    break;
                case ModProgressState.Done:
                    done++;
                    break;
                default:
                    queued++;
                    break;
            }
        }
        TotalCount = _entries.Count;
        ActiveCount = active;
        FailedCount = failed;
        SetCurrentValue(IsVisibleProperty, _entries.Count > 0);

        if (Filter == ModProgressFilter.Failed && failed == 0)
        {
            // Setting the filter re-enters Refilter with Active.
            SetCurrentValue(FilterProperty, ModProgressFilter.Active);
            return;
        }

        IEnumerable rows = Filter switch
        {
            ModProgressFilter.All => _entries,
            ModProgressFilter.Failed => _entries.Where(x => x.IsFailed).ToList(),
            _ => ActiveView(done, queued),
        };
        if (rows is IList list && Rows is IList shown && !ReferenceEquals(list, shown) && SameRows(list, shown))
        {
            UpdateFilterButtons();
            return;
        }
        Rows = rows;
        UpdateFilterButtons();
    }

    private List<object> ActiveView(int done, int queued)
    {
        List<object> rows = [];
        rows.AddRange(_entries.Where(x => x.IsActive));
        rows.AddRange(_entries.Where(x => x.IsFailed));
        if (done + queued > 0)
        {
            rows.Add(new ModProgressSummary(done, queued, _showAll));
        }
        return rows;
    }

    // Swapping in an identical list would recreate every row container and lose hover state.
    private static bool SameRows(IList a, IList b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }
        for (var i = 0; i < a.Count; i++)
        {
            if (!Equals(a[i], b[i]))
            {
                return false;
            }
        }
        return true;
    }

    private void UpdateFilterButtons()
    {
        var filter = Filter;
        if (_filterActive is not null)
        {
            _filterActive.IsChecked = filter == ModProgressFilter.Active;
        }
        if (_filterAll is not null)
        {
            _filterAll.IsChecked = filter == ModProgressFilter.All;
        }
        if (_filterFailed is not null)
        {
            _filterFailed.IsChecked = filter == ModProgressFilter.Failed;
            _filterFailed.IsEnabled = FailedCount > 0;
        }
    }
}
