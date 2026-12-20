using Avalonia;
using Avalonia.Controls;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views.Steam;

/// <summary>
/// A checklist line: status icon, name and detail, an optional control on the right
/// (<see cref="Accessory"/>), the row's fix (a command to copy or a button) and an optional
/// <see cref="Footer"/> under it. The accessory and footer keep the page's DataContext.
/// </summary>
public partial class RequirementRowView : UserControl
{
    public static readonly StyledProperty<RequirementRow?> RowProperty = AvaloniaProperty.Register<
        RequirementRowView,
        RequirementRow?
    >(nameof(Row));

    public static readonly StyledProperty<object?> AccessoryProperty = AvaloniaProperty.Register<
        RequirementRowView,
        object?
    >(nameof(Accessory));

    public static readonly StyledProperty<object?> FooterProperty = AvaloniaProperty.Register<
        RequirementRowView,
        object?
    >(nameof(Footer));

    public RequirementRowView()
    {
        InitializeComponent();
    }

    public RequirementRow? Row
    {
        get => GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public object? Accessory
    {
        get => GetValue(AccessoryProperty);
        set => SetValue(AccessoryProperty, value);
    }

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }
}
