using Avalonia.Controls;
using Avalonia.Data.Converters;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views;

public partial class SteamSetupView : UserControl
{
    // SetupStep.Status still carries the glyph strings SetupStep.Apply writes; map them to the
    // design system's state icon instead of printing them.
    public static readonly IValueConverter StepState = new FuncValueConverter<string?, StatusState>(
        status =>
            status switch
            {
                "⏳" => StatusState.Running,
                "✅" => StatusState.Ok,
                "❌" => StatusState.Failed,
                _ => StatusState.Pending,
            }
    );

    public SteamSetupView()
    {
        InitializeComponent();
        AttachedToVisualTree += async (_, _) =>
        {
            if (DataContext is SteamSetupViewModel vm)
            {
                await vm.EnsurePreflightAsync();
            }
        };
    }
}
