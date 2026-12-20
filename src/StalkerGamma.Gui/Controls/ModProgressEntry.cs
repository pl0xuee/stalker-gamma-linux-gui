using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StalkerGamma.Gui.Controls;

public enum ModProgressState
{
    Queued,
    Active,
    Done,
    Failed,
}

/// <summary>
/// One row of <see cref="ModProgressGrid"/>, read from any row object by property name so the grid
/// does not depend on a particular view model: Name, Phase, Progress (0..1), IsIndeterminate,
/// Detail, and optionally State (an enum or string named Queued/Active/Done/Failed) and Error.
/// </summary>
/// <remarks>
/// Without a State property the state is inferred: a "Skipped" phase or a complete, determinate
/// bar counts as done, anything else as active.
/// </remarks>
public sealed partial class ModProgressEntry : ObservableObject
{
    private static readonly ConcurrentDictionary<Type, Accessors> AccessorCache = new();

    private readonly Accessors _accessors;
    private readonly Action<ModProgressEntry> _stateChanged;

    internal ModProgressEntry(object source, Action<ModProgressEntry> stateChanged)
    {
        Source = source;
        _stateChanged = stateChanged;
        _accessors = AccessorCache.GetOrAdd(source.GetType(), Accessors.Build);
        Refresh(notify: false);
    }

    internal object Source { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PillText))]
    public partial string Phase { get; private set; } = "";

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial bool IsIndeterminate { get; private set; }

    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(PillText),
        nameof(IsQueued),
        nameof(IsActive),
        nameof(IsDone),
        nameof(IsFailed),
        nameof(ShowsBar)
    )]
    public partial ModProgressState State { get; private set; }

    public bool IsQueued => State == ModProgressState.Queued;
    public bool IsActive => State == ModProgressState.Active;
    public bool IsDone => State == ModProgressState.Done;
    public bool IsFailed => State == ModProgressState.Failed;
    public bool ShowsBar => State is ModProgressState.Active or ModProgressState.Done;

    public string PillText =>
        State switch
        {
            ModProgressState.Queued => "QUEUED",
            ModProgressState.Done => "DONE",
            ModProgressState.Failed => "FAILED",
            _ => string.IsNullOrWhiteSpace(Phase)
                ? "WORKING"
                : Phase.ToUpper(CultureInfo.CurrentCulture),
        };

    internal void Attach()
    {
        if (Source is INotifyPropertyChanged npc)
        {
            npc.PropertyChanged += OnSourceChanged;
        }
    }

    internal void Detach()
    {
        if (Source is INotifyPropertyChanged npc)
        {
            npc.PropertyChanged -= OnSourceChanged;
        }
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e) => Refresh(notify: true);

    private void Refresh(bool notify)
    {
        var a = _accessors;
        Name = AsString(a.Name?.Invoke(Source));
        Phase = AsString(a.Phase?.Invoke(Source));
        Progress = AsDouble(a.Progress?.Invoke(Source));
        IsIndeterminate = a.IsIndeterminate?.Invoke(Source) is true;
        Detail = AsString(a.Detail?.Invoke(Source));
        Error = AsString(a.Error?.Invoke(Source));

        var state = ReadState(a.State?.Invoke(Source));
        if (state != State)
        {
            State = state;
            if (notify)
            {
                _stateChanged(this);
            }
        }
    }

    private ModProgressState ReadState(object? raw)
    {
        if (
            raw is not null
            && Enum.TryParse<ModProgressState>(raw.ToString(), ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed)
        )
        {
            return parsed;
        }
        if (string.Equals(Phase, "Skipped", StringComparison.OrdinalIgnoreCase))
        {
            return ModProgressState.Done;
        }
        return !IsIndeterminate && Progress >= 1 ? ModProgressState.Done : ModProgressState.Active;
    }

    private static string AsString(object? value) =>
        Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";

    private static double AsDouble(object? value) =>
        value switch
        {
            double d when !double.IsNaN(d) => d,
            float f when !float.IsNaN(f) => f,
            IConvertible c and not string => c.ToDouble(CultureInfo.InvariantCulture),
            _ => 0,
        };

    private sealed class Accessors
    {
        public Func<object, object?>? Name { get; private init; }
        public Func<object, object?>? Phase { get; private init; }
        public Func<object, object?>? Progress { get; private init; }
        public Func<object, object?>? IsIndeterminate { get; private init; }
        public Func<object, object?>? Detail { get; private init; }
        public Func<object, object?>? State { get; private init; }
        public Func<object, object?>? Error { get; private init; }

        public static Accessors Build(Type type) =>
            new()
            {
                Name = Getter(type, nameof(Name)),
                Phase = Getter(type, nameof(Phase)),
                Progress = Getter(type, nameof(Progress)),
                IsIndeterminate = Getter(type, nameof(IsIndeterminate)),
                Detail = Getter(type, nameof(Detail)),
                State = Getter(type, nameof(State)),
                Error = Getter(type, nameof(Error)),
            };

        private static Func<object, object?>? Getter(Type type, string name)
        {
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return property is { CanRead: true } && property.GetIndexParameters().Length == 0
                ? property.GetValue
                : null;
        }
    }
}
