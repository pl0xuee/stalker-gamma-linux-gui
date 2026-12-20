using Avalonia;
using Avalonia.Controls;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views;

public partial class ModsView : UserControl
{
    public ModsView()
    {
        InitializeComponent();
        // Rows are recycled as the grid scrolls, so the class follows each row's current item.
        ModsGrid.LoadingRow += (_, e) =>
            e.Row.Classes.Set("separator", e.Row.DataContext is ModRow { IsSeparator: true });
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (
            DataContext is ModsViewModel vm
            && TopLevel.GetTopLevel(this)?.Screens?.Primary is { } screen
            && screen.Bounds.Height > 0
        )
        {
            vm.UseScreenAspect((double)screen.Bounds.Width / screen.Bounds.Height);
        }
    }
}
