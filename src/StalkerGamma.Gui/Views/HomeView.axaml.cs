using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
    }

    public static readonly IValueConverter HeroIcon = new FuncValueConverter<HeroKind, Geometry?>(kind =>
        Icon(
            kind switch
            {
                HeroKind.Install or HeroKind.ResumeInstall => "Icon.Download",
                HeroKind.ResumeUpdate => "Icon.Refresh",
                HeroKind.AddToSteam => "Icon.Steam",
                _ => "Icon.Play",
            }
        )
    );

    public static readonly IValueConverter UpdatesState = new FuncValueConverter<UpdatesCardKind, StatusState>(kind =>
        kind switch
        {
            UpdatesCardKind.Checking => StatusState.Running,
            UpdatesCardKind.UpToDate => StatusState.Ok,
            UpdatesCardKind.Failed => StatusState.Failed,
            UpdatesCardKind.Waiting => StatusState.Warning,
            _ => StatusState.Pending,
        }
    );

    public static readonly IValueConverter SteamState = new FuncValueConverter<SteamCard?, StatusState>(card =>
        card switch
        {
            { Kind: SteamCardKind.Added, NeedsSetup: false } => StatusState.Ok,
            { Kind: SteamCardKind.Added } => StatusState.Warning,
            { Kind: SteamCardKind.NotFound or SteamCardKind.Unreadable } => StatusState.Failed,
            _ => StatusState.Pending,
        }
    );

    /// <summary>True when the bound enum value has the name given as the converter parameter.</summary>
    public static readonly IValueConverter Is = new FuncValueConverter<object?, string?, bool>(
        (value, name) => value?.ToString() == name
    );

    public static readonly IValueConverter IsNot = new FuncValueConverter<object?, string?, bool>(
        (value, name) => value?.ToString() != name
    );

    private static Geometry? Icon(string key) =>
        Application.Current?.TryFindResource(key, out var resource) == true ? resource as Geometry : null;
}
