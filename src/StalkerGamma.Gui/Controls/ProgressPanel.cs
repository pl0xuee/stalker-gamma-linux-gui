using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;

namespace StalkerGamma.Gui.Controls;

/// <summary>
/// The live readout for a long operation: eyebrow (DEPLOYING, UPDATING, VERIFYING), stage title,
/// big percentage, a stats line, the bar, the item being worked on and a Cancel button. Host it
/// inside a HeroCard.
/// </summary>
/// <remarks>
/// Fraction is 0..1, or null while the size of the job is unknown (the bar goes indeterminate and
/// the percentage hides). The stats line is built from Completed/Total, BytesDone/BytesTotal,
/// BytesPerSecond and Remaining by <see cref="ProgressText.Stats"/>; unknown parts are left out.
/// </remarks>
public class ProgressPanel : TemplatedControl
{
    public static readonly StyledProperty<string?> EyebrowProperty = AvaloniaProperty.Register<
        ProgressPanel,
        string?
    >(nameof(Eyebrow));

    public static readonly StyledProperty<string?> StageProperty = AvaloniaProperty.Register<
        ProgressPanel,
        string?
    >(nameof(Stage));

    public static readonly StyledProperty<double?> FractionProperty = AvaloniaProperty.Register<
        ProgressPanel,
        double?
    >(nameof(Fraction));

    public static readonly StyledProperty<int> CompletedProperty = AvaloniaProperty.Register<
        ProgressPanel,
        int
    >(nameof(Completed));

    public static readonly StyledProperty<int> TotalProperty = AvaloniaProperty.Register<
        ProgressPanel,
        int
    >(nameof(Total));

    public static readonly StyledProperty<string> ItemsLabelProperty = AvaloniaProperty.Register<
        ProgressPanel,
        string
    >(nameof(ItemsLabel), "mods");

    public static readonly StyledProperty<long> BytesDoneProperty = AvaloniaProperty.Register<
        ProgressPanel,
        long
    >(nameof(BytesDone));

    public static readonly StyledProperty<long> BytesTotalProperty = AvaloniaProperty.Register<
        ProgressPanel,
        long
    >(nameof(BytesTotal));

    public static readonly StyledProperty<double> BytesPerSecondProperty =
        AvaloniaProperty.Register<ProgressPanel, double>(nameof(BytesPerSecond));

    public static readonly StyledProperty<TimeSpan?> RemainingProperty = AvaloniaProperty.Register<
        ProgressPanel,
        TimeSpan?
    >(nameof(Remaining));

    public static readonly StyledProperty<string?> CurrentItemProperty = AvaloniaProperty.Register<
        ProgressPanel,
        string?
    >(nameof(CurrentItem));

    public static readonly StyledProperty<ICommand?> CancelCommandProperty =
        AvaloniaProperty.Register<ProgressPanel, ICommand?>(nameof(CancelCommand));

    public static readonly StyledProperty<string> CancelTextProperty = AvaloniaProperty.Register<
        ProgressPanel,
        string
    >(nameof(CancelText), "Cancel");

    public static readonly DirectProperty<ProgressPanel, string> PercentTextProperty =
        AvaloniaProperty.RegisterDirect<ProgressPanel, string>(
            nameof(PercentText),
            o => o.PercentText
        );

    public static readonly DirectProperty<ProgressPanel, string> StatsTextProperty =
        AvaloniaProperty.RegisterDirect<ProgressPanel, string>(nameof(StatsText), o => o.StatsText);

    public static readonly DirectProperty<ProgressPanel, bool> HasReadoutProperty =
        AvaloniaProperty.RegisterDirect<ProgressPanel, bool>(nameof(HasReadout), o => o.HasReadout);

    public static readonly DirectProperty<ProgressPanel, bool> IsIndeterminateProperty =
        AvaloniaProperty.RegisterDirect<ProgressPanel, bool>(
            nameof(IsIndeterminate),
            o => o.IsIndeterminate
        );

    public static readonly DirectProperty<ProgressPanel, double> BarValueProperty =
        AvaloniaProperty.RegisterDirect<ProgressPanel, double>(nameof(BarValue), o => o.BarValue);

    private string _percentText = "";
    private string _statsText = "";
    private bool _hasReadout;
    private bool _isIndeterminate = true;
    private double _barValue;

    public string? Eyebrow
    {
        get => GetValue(EyebrowProperty);
        set => SetValue(EyebrowProperty, value);
    }

    public string? Stage
    {
        get => GetValue(StageProperty);
        set => SetValue(StageProperty, value);
    }

    public double? Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public int Completed
    {
        get => GetValue(CompletedProperty);
        set => SetValue(CompletedProperty, value);
    }

    public int Total
    {
        get => GetValue(TotalProperty);
        set => SetValue(TotalProperty, value);
    }

    /// <summary>Noun after the count ("152 / 412 mods"). Defaults to "mods".</summary>
    public string ItemsLabel
    {
        get => GetValue(ItemsLabelProperty);
        set => SetValue(ItemsLabelProperty, value);
    }

    public long BytesDone
    {
        get => GetValue(BytesDoneProperty);
        set => SetValue(BytesDoneProperty, value);
    }

    public long BytesTotal
    {
        get => GetValue(BytesTotalProperty);
        set => SetValue(BytesTotalProperty, value);
    }

    public double BytesPerSecond
    {
        get => GetValue(BytesPerSecondProperty);
        set => SetValue(BytesPerSecondProperty, value);
    }

    public TimeSpan? Remaining
    {
        get => GetValue(RemainingProperty);
        set => SetValue(RemainingProperty, value);
    }

    public string? CurrentItem
    {
        get => GetValue(CurrentItemProperty);
        set => SetValue(CurrentItemProperty, value);
    }

    /// <summary>The Cancel button only shows when this is set.</summary>
    public ICommand? CancelCommand
    {
        get => GetValue(CancelCommandProperty);
        set => SetValue(CancelCommandProperty, value);
    }

    public string CancelText
    {
        get => GetValue(CancelTextProperty);
        set => SetValue(CancelTextProperty, value);
    }

    public string PercentText
    {
        get => _percentText;
        private set => SetAndRaise(PercentTextProperty, ref _percentText, value);
    }

    public string StatsText
    {
        get => _statsText;
        private set => SetAndRaise(StatsTextProperty, ref _statsText, value);
    }

    /// <summary>True when there is a percentage or a stats line to show above the bar.</summary>
    public bool HasReadout
    {
        get => _hasReadout;
        private set => SetAndRaise(HasReadoutProperty, ref _hasReadout, value);
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        private set => SetAndRaise(IsIndeterminateProperty, ref _isIndeterminate, value);
    }

    public double BarValue
    {
        get => _barValue;
        private set => SetAndRaise(BarValueProperty, ref _barValue, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        var property = change.Property;
        if (property == FractionProperty)
        {
            var fraction = Fraction;
            IsIndeterminate = fraction is null;
            BarValue = fraction is { } f && !double.IsNaN(f) ? Math.Clamp(f, 0, 1) : 0;
            PercentText = fraction is { } p ? ProgressText.Percent(p) : "";
        }
        else if (
            property == CompletedProperty
            || property == TotalProperty
            || property == ItemsLabelProperty
            || property == BytesDoneProperty
            || property == BytesTotalProperty
            || property == BytesPerSecondProperty
            || property == RemainingProperty
        )
        {
            StatsText = ProgressText.Stats(
                Completed,
                Total,
                ItemsLabel,
                BytesDone,
                BytesTotal,
                BytesPerSecond,
                Remaining
            );
        }
        else
        {
            return;
        }
        HasReadout = PercentText.Length > 0 || StatsText.Length > 0;
    }
}
