using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Metadata;

namespace StalkerGamma.Gui.Views.Home;

/// <summary>
/// The top line of a status card on the PLAY page: an icon, what the card is about, and a
/// status glyph or pill on the right. Its look lives in HomeView's resources.
/// </summary>
public class HomeCardHeader : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<
        HomeCardHeader,
        Geometry?
    >(nameof(Icon));

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<
        HomeCardHeader,
        string?
    >(nameof(Text));

    public static readonly StyledProperty<object?> StatusProperty = AvaloniaProperty.Register<
        HomeCardHeader,
        object?
    >(nameof(Status));

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    [Content]
    public object? Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }
}
