using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace StalkerGamma.Gui.Controls;

public enum CalloutSeverity
{
    Info,
    Warning,
    Danger,
    Success,
}

/// <summary>
/// The one banner pattern: a tinted strip with a coloured left rule, an icon, a title in the
/// severity colour, a plain-language message and optional actions on the right.
/// </summary>
/// <remarks>
/// Icon overrides the severity's glyph (a lock for "page locked", say). A dismissible callout
/// runs DismissCommand when closed, or hides itself when there is none.
/// </remarks>
[TemplatePart("PART_Icon", typeof(PathIcon))]
[TemplatePart("PART_Dismiss", typeof(Button))]
[PseudoClasses(":info", ":warning", ":danger", ":success")]
public class Callout : TemplatedControl
{
    public static readonly StyledProperty<CalloutSeverity> SeverityProperty =
        AvaloniaProperty.Register<Callout, CalloutSeverity>(nameof(Severity));

    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<
        Callout,
        string?
    >(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty = AvaloniaProperty.Register<
        Callout,
        string?
    >(nameof(Message));

    public static readonly StyledProperty<object?> ActionsProperty = AvaloniaProperty.Register<
        Callout,
        object?
    >(nameof(Actions));

    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<
        Callout,
        Geometry?
    >(nameof(Icon));

    public static readonly StyledProperty<bool> IsDismissibleProperty = AvaloniaProperty.Register<
        Callout,
        bool
    >(nameof(IsDismissible));

    public static readonly StyledProperty<ICommand?> DismissCommandProperty =
        AvaloniaProperty.Register<Callout, ICommand?>(nameof(DismissCommand));

    private PathIcon? _icon;
    private Button? _dismiss;

    public Callout()
    {
        UpdatePseudoClasses();
    }

    public CalloutSeverity Severity
    {
        get => GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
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

    /// <summary>Buttons on the right. Use a horizontal StackPanel with Spacing 8 for several.</summary>
    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsDismissible
    {
        get => GetValue(IsDismissibleProperty);
        set => SetValue(IsDismissibleProperty, value);
    }

    public ICommand? DismissCommand
    {
        get => GetValue(DismissCommandProperty);
        set => SetValue(DismissCommandProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        if (_dismiss is not null)
        {
            _dismiss.Click -= OnDismissClick;
        }

        _icon = e.NameScope.Find<PathIcon>("PART_Icon");
        _dismiss = e.NameScope.Find<Button>("PART_Dismiss");

        if (_dismiss is not null)
        {
            _dismiss.Click += OnDismissClick;
        }
        UpdateIcon();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SeverityProperty)
        {
            UpdatePseudoClasses();
        }
        else if (change.Property == IconProperty)
        {
            UpdateIcon();
        }
    }

    private void OnDismissClick(object? sender, RoutedEventArgs e)
    {
        if (DismissCommand is { } command)
        {
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }
        }
        else
        {
            SetCurrentValue(IsVisibleProperty, false);
        }
    }

    // The severity glyph comes from the theme's styles; an explicit Icon is set locally so it wins.
    private void UpdateIcon()
    {
        if (_icon is null)
        {
            return;
        }
        if (Icon is { } icon)
        {
            _icon.Data = icon;
        }
        else
        {
            _icon.ClearValue(PathIcon.DataProperty);
        }
    }

    private void UpdatePseudoClasses()
    {
        var severity = Severity;
        PseudoClasses.Set(":info", severity == CalloutSeverity.Info);
        PseudoClasses.Set(":warning", severity == CalloutSeverity.Warning);
        PseudoClasses.Set(":danger", severity == CalloutSeverity.Danger);
        PseudoClasses.Set(":success", severity == CalloutSeverity.Success);
    }
}
