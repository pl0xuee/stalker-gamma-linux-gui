using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Shell;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views;

public partial class MainWindow : Window
{
    public static readonly IValueConverter AlertSeverityToCallout = new FuncValueConverter<AlertSeverity, CalloutSeverity>(
        severity =>
            severity switch
            {
                AlertSeverity.Danger => CalloutSeverity.Danger,
                AlertSeverity.Warning => CalloutSeverity.Warning,
                AlertSeverity.Success => CalloutSeverity.Success,
                _ => CalloutSeverity.Info,
            }
    );

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as MainViewModel);
        PositionChanged += (_, _) => RememberNormalBounds();
        Resized += (_, _) => RememberNormalBounds();
        Activated += (_, _) => _vm?.SetWindowActive(true);
        Deactivated += (_, _) => _vm?.SetWindowActive(false);
        ContentColumn.SizeChanged += (_, _) => UpdateLogRow();
        LogSplitter.DragCompleted += (_, _) => OnSplitterReleased();
    }

    /// <summary>Asks before closing; the view model's guard unless a test sets its own.</summary>
    internal CloseGuard? CloseGuard { get; set; }

    private RowDefinition LogRow => ContentColumn.RowDefinitions[2];

    private void Attach(MainViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.Log.PropertyChanged -= OnLogPropertyChanged;
        }
        _vm = vm;
        if (vm is null)
        {
            return;
        }
        vm.Log.PropertyChanged += OnLogPropertyChanged;
        _logHeight = vm.SavedLogPaneHeight;
        UpdateLogRow();
        if (!_placed)
        {
            _placed = true;
            ApplyPlacement(vm.SavedWindow);
        }
    }

    // Window size and position ---------------------------------------------------------------

    /// <summary>
    /// Restores the last size and position, fitted to the monitor it was on. With no saved
    /// position (first run) the window stays centred.
    /// </summary>
    private void ApplyPlacement(WindowPlacement saved)
    {
        var screens = Screens.All;
        var primary = Screens.Primary ?? screens.FirstOrDefault();
        if (primary is null)
        {
            return;
        }
        var area = WindowLayout.ChooseArea(
            screens.Select(s => s.WorkingArea),
            saved,
            primary.Scaling,
            primary.WorkingArea
        );
        var screen = screens.FirstOrDefault(s => s.WorkingArea == area) ?? primary;
        var fitted = WindowLayout.Fit(saved, area, screen.Scaling);
        Width = fitted.Width;
        Height = fitted.Height;
        if (fitted.Position is { } position)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = position;
        }
        if (fitted.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
        _normalSize = new Size(fitted.Width, fitted.Height);
        _normalPosition = fitted.Position;
    }

    /// <summary>Tracks the un-maximised bounds, which are what the next start restores.</summary>
    private void RememberNormalBounds()
    {
        if (WindowState != WindowState.Normal || !IsVisible)
        {
            return;
        }
        _normalSize = ClientSize;
        _normalPosition = Position;
    }

    private WindowPlacement CapturePlacement()
    {
        RememberNormalBounds();
        return new WindowPlacement
        {
            Width = _normalSize?.Width,
            Height = _normalSize?.Height,
            X = _normalPosition?.X,
            Y = _normalPosition?.Y,
            Maximized = WindowState == WindowState.Maximized,
        };
    }

    // Log pane -------------------------------------------------------------------------------

    private void OnLogPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActivityLog.IsOpen))
        {
            UpdateLogRow();
        }
    }

    /// <summary>
    /// Sizes the log row: its saved height while open, kept between 120px and 60% of the
    /// column so the page always stays usable; nothing while closed.
    /// </summary>
    private void UpdateLogRow()
    {
        if (_vm?.Log.IsOpen != true)
        {
            LogRow.MinHeight = 0;
            LogRow.MaxHeight = double.PositiveInfinity;
            LogRow.Height = new GridLength(0);
            return;
        }
        var available = ContentColumn.Bounds.Height;
        if (available <= 0)
        {
            available = Height;
        }
        var height = WindowLayout.ClampLogPane(_logHeight, available);
        LogRow.MinHeight = WindowLayout.LogPaneMinHeight;
        LogRow.MaxHeight = Math.Max(WindowLayout.LogPaneMinHeight, available * WindowLayout.LogPaneMaxShare);
        LogRow.Height = new GridLength(height);
    }

    private void OnSplitterReleased()
    {
        if (_vm is null || _vm.Log.IsOpen != true)
        {
            return;
        }
        var height = LogRow.ActualHeight;
        if (height <= 0 || Math.Abs(height - _logHeight) < 1)
        {
            return;
        }
        _logHeight = height;
        _ = _vm.SaveLayoutAsync(null, height);
    }

    // Closing --------------------------------------------------------------------------------

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _closeConfirmed || _vm is not { } vm)
        {
            return;
        }
        if (e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown)
        {
            // The session is ending or the app restarts after its own update: nothing to ask.
            // Stop the run so it can tidy up while the process winds down.
            vm.CancelCommand.Execute(null);
            _ = vm.SaveLayoutAsync(CapturePlacement(), _logHeight);
            return;
        }
        // Asking may need a dialog, so close for real once the answer is in.
        e.Cancel = true;
        if (!_closing)
        {
            _closing = true;
            _ = ConfirmAndCloseAsync(vm);
        }
    }

    private async Task ConfirmAndCloseAsync(MainViewModel vm)
    {
        try
        {
            if (!await vm.ConfirmCloseAsync(CloseGuard))
            {
                return;
            }
            await vm.SaveLayoutAsync(CapturePlacement(), _logHeight);
            _closeConfirmed = true;
            Close();
        }
        finally
        {
            _closing = false;
        }
    }

    private MainViewModel? _vm;
    private bool _placed;
    private Size? _normalSize;
    private PixelPoint? _normalPosition;
    private double _logHeight = WindowLayout.LogPaneDefaultHeight;
    private bool _closing;
    private bool _closeConfirmed;
}
