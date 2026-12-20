using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace StalkerGamma.Gui.Controls;

/// <summary>
/// Centred placeholder for a list or page with nothing to show yet: a 48px icon (the trefoil by
/// default), a title, one or two sentences and an optional action.
/// </summary>
public class EmptyState : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<
        EmptyState,
        Geometry?
    >(nameof(Icon));

    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<
        EmptyState,
        string?
    >(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty = AvaloniaProperty.Register<
        EmptyState,
        string?
    >(nameof(Message));

    public static readonly StyledProperty<object?> ActionProperty = AvaloniaProperty.Register<
        EmptyState,
        object?
    >(nameof(Action));

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public object? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }
}
