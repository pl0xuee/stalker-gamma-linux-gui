using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>Where the active profile's install stands, as far as the PLAY page is concerned.</summary>
public enum HomeStatus
{
    NotInstalled,
    InstallUnfinished,
    UpdateUnfinished,
    Installed,
}

public partial class HomeViewModel : ViewModelBase, IPageViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotInstalled))]
    [NotifyPropertyChangedFor(nameof(IsInstallUnfinished))]
    [NotifyPropertyChangedFor(nameof(IsUpdateUnfinished))]
    [NotifyPropertyChangedFor(nameof(IsInstalled))]
    public partial HomeStatus Status { get; private set; }

    [ObservableProperty]
    public partial string InstalledText { get; private set; } = "";

    public bool IsNotInstalled => Status == HomeStatus.NotInstalled;
    public bool IsInstallUnfinished => Status == HomeStatus.InstallUnfinished;
    public bool IsUpdateUnfinished => Status == HomeStatus.UpdateUnfinished;
    public bool IsInstalled => Status == HomeStatus.Installed;

    public HomeViewModel(
        InstallStateService installState,
        SettingsService settings,
        ResumeService resume,
        NavigationService navigation
    )
    {
        _installState = installState;
        _settings = settings;
        _resume = resume;
        _navigation = navigation;
        installState.Changed += Update;
        Update();
    }

    public Task OnNavigatedToAsync(string? section)
    {
        _installState.Refresh();
        return Task.CompletedTask;
    }

    /// <summary>An unfinished run comes first: until it's resumed or discarded the install is incomplete.</summary>
    internal static HomeStatus Classify(InstallState state, string? pendingCommand) =>
        pendingCommand switch
        {
            ResumeService.FullInstallCommand => HomeStatus.InstallUnfinished,
            ResumeService.UpdateApplyCommand => HomeStatus.UpdateUnfinished,
            _ when state.HasProfile && state.GammaInstalled => HomeStatus.Installed,
            _ => HomeStatus.NotInstalled,
        };

    internal static string DescribeInstalled(InstallState state) =>
        state switch
        {
            { GammaCommitShort: { } sha, GammaCommitDate: { } date } =>
                $"Version {sha}, committed {date.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}. Add it to Steam to play it with Proton.",
            { GammaCommitShort: { } sha } => $"Version {sha}. Add it to Steam to play it with Proton.",
            _ => "Add it to Steam to play it with Proton.",
        };

    private void Update()
    {
        var state = _installState.Current;
        var pending = state.HasResume ? _resume.Find(_settings.ActiveProfile?.Gamma)?.Command : null;
        Status = Classify(state, pending);
        InstalledText = DescribeInstalled(state);
    }

    [RelayCommand]
    private void OpenInstall() => _navigation.Navigate(PageKey.Install);

    [RelayCommand]
    private void OpenUpdates() => _navigation.Navigate(PageKey.Updates);

    [RelayCommand]
    private void OpenSteam() => _navigation.Navigate(PageKey.Steam);

    private readonly InstallStateService _installState;
    private readonly SettingsService _settings;
    private readonly ResumeService _resume;
    private readonly NavigationService _navigation;
}
