using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.ViewModels;

public partial class ToolsViewModel : ViewModelBase, IPageViewModel
{
    /// <summary>The tools work on an existing install, so without one the page points to Install.</summary>
    [ObservableProperty]
    public partial bool HasInstall { get; private set; }

    public ToolsViewModel(InstallStateService installState, NavigationService navigation)
    {
        _installState = installState;
        _navigation = navigation;
        installState.Changed += Update;
        Update();
    }

    public Task OnNavigatedToAsync(string? section)
    {
        _installState.Refresh();
        return Task.CompletedTask;
    }

    private void Update() => HasInstall = _installState.Current.GammaInstalled;

    [RelayCommand]
    private void OpenInstall() => _navigation.Navigate(PageKey.Install);

    private readonly InstallStateService _installState;
    private readonly NavigationService _navigation;
}
