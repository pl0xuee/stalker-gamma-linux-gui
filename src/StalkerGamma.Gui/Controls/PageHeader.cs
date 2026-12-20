using Avalonia;
using Avalonia.Controls.Primitives;

namespace StalkerGamma.Gui.Controls;

/// <summary>
/// Top of every page: amber eyebrow, display title, one static sentence of description, an
/// optional row of chips (Meta) and right-aligned page actions. Live status belongs in the
/// page body, never in Description.
/// </summary>
public class PageHeader : TemplatedControl
{
    public static readonly StyledProperty<string?> EyebrowProperty = AvaloniaProperty.Register<
        PageHeader,
        string?
    >(nameof(Eyebrow));

    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<
        PageHeader,
        string?
    >(nameof(Title));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Description));

    public static readonly StyledProperty<object?> MetaProperty = AvaloniaProperty.Register<
        PageHeader,
        object?
    >(nameof(Meta));

    public static readonly StyledProperty<object?> ActionsProperty = AvaloniaProperty.Register<
        PageHeader,
        object?
    >(nameof(Actions));

    public string? Eyebrow
    {
        get => GetValue(EyebrowProperty);
        set => SetValue(EyebrowProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public object? Meta
    {
        get => GetValue(MetaProperty);
        set => SetValue(MetaProperty, value);
    }

    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }
}
