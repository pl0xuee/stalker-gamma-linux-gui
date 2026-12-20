using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;

namespace StalkerGamma.Gui.Controls;

public enum StatusState
{
    Pending,
    Running,
    Ok,
    Failed,
    Skipped,
    Warning,
}

/// <summary>
/// A 16px state glyph for step lists and status bars: hollow circle, spinning amber arc, check,
/// cross, dash or warning triangle. Set Width/Height to resize it.
/// </summary>
[PseudoClasses(":pending", ":running", ":ok", ":failed", ":skipped", ":warning")]
public class StatusIcon : TemplatedControl
{
    public static readonly StyledProperty<StatusState> StateProperty = AvaloniaProperty.Register<
        StatusIcon,
        StatusState
    >(nameof(State));

    public StatusState State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public StatusIcon()
    {
        UpdatePseudoClasses();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StateProperty)
        {
            UpdatePseudoClasses();
        }
    }

    private void UpdatePseudoClasses()
    {
        var state = State;
        PseudoClasses.Set(":pending", state == StatusState.Pending);
        PseudoClasses.Set(":running", state == StatusState.Running);
        PseudoClasses.Set(":ok", state == StatusState.Ok);
        PseudoClasses.Set(":failed", state == StatusState.Failed);
        PseudoClasses.Set(":skipped", state == StatusState.Skipped);
        PseudoClasses.Set(":warning", state == StatusState.Warning);
    }
}
