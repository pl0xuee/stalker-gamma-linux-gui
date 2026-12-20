using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Stalker.Gamma.Utilities;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.ViewModels;

public partial class Mo2ProfilesViewModel : ViewModelBase, IPageViewModel
{
    public ObservableCollection<string> Profiles { get; } = [];

    [ObservableProperty]
    public partial string? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial string CurrentProfileText { get; set; } = "";

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    public partial string NewProfileName { get; set; } = "";

    public Mo2ProfilesViewModel(
        SettingsService settings,
        Mo2ProfileService mo2Profiles,
        LogService log,
        IDialogService dialogs
    )
    {
        _settings = settings;
        _mo2Profiles = mo2Profiles;
        _log = log;
        _dialogs = dialogs;
    }

    public Task OnNavigatedToAsync(string? section)
    {
        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Copies the selected profile into a new one. An empty MO2 profile is useless for GAMMA —
    /// it needs at least modlist.txt — so duplicating is the only sensible "new".
    /// </summary>
    [RelayCommand]
    private void Duplicate()
    {
        var p = _settings.ActiveProfile;
        if (p is null || SelectedProfile is null)
        {
            StatusText = "Select a profile to copy first.";
            return;
        }
        var name = NewProfileName.Trim();
        if (name.Length == 0)
        {
            StatusText = "Type a name for the new profile.";
            return;
        }
        if (!Models.CliProfile.IsValidMo2ProfileName(name))
        {
            StatusText = "That name can't be used for a folder. Leave out / \\ and \"..\".";
            return;
        }
        var layout = new GammaLayout(p.Gamma);
        var source = layout.ProfileDir(SelectedProfile);
        var target = layout.ProfileDir(name);
        if (Directory.Exists(target))
        {
            StatusText = $"A profile named '{name}' already exists.";
            return;
        }
        try
        {
            Directory.CreateDirectory(target);
            foreach (var file in new DirectoryInfo(source).GetFiles())
            {
                file.CopyTo(Path.Join(target, file.Name));
            }
            _log.Append($"Created MO2 profile '{name}' from '{SelectedProfile}'");
            NewProfileName = "";
        }
        catch (Exception e)
        {
            StatusText = $"Could not create profile: {e.Message}";
            _log.Append($"Could not create MO2 profile: {e.Message}");
            return;
        }
        Refresh();
        SelectedProfile = name;
    }

    [RelayCommand]
    public void Refresh()
    {
        // Clearing the list drops the ListBox selection, so put it back afterwards — otherwise
        // "Set as selected" and "Delete" deselect the row you were just working on.
        var previous = SelectedProfile;
        Profiles.Clear();
        var p = _settings.ActiveProfile;
        if (p is null)
        {
            StatusText = Strings.NoActiveProfile;
            return;
        }
        try
        {
            ProfileUtility.ValidateProfileExists(p.Gamma);
            foreach (var name in _mo2Profiles.ListProfiles(p.Gamma))
            {
                Profiles.Add(name);
            }
            if (previous is not null && Profiles.Contains(previous))
            {
                SelectedProfile = previous;
            }
            CurrentProfileText = _mo2Profiles.GetSelectedProfile(p.Gamma) is { } sel
                ? $"Selected in ModOrganizer.ini: {sel}"
                : "ModOrganizer.ini not found or has no selected profile";
            StatusText = $"{Profiles.Count} profile(s)";
        }
        catch (Exception e)
        {
            StatusText = e.Message;
        }
    }

    [RelayCommand]
    private async Task SetSelectedAsync()
    {
        var p = _settings.ActiveProfile;
        if (p is null || SelectedProfile is null)
        {
            return;
        }
        try
        {
            await _mo2Profiles.SetSelectedProfileAsync(p.Gamma, SelectedProfile, CancellationToken.None);
        }
        catch (Exception e)
        {
            _log.Append($"Could not set MO2 profile: {e.Message}");
            Refresh();
            // Refresh overwrites StatusText with the profile count; keep the error visible.
            StatusText = $"Could not set profile: {e.Message}";
            return;
        }
        Refresh();
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        var p = _settings.ActiveProfile;
        if (p is null || SelectedProfile is null)
        {
            return;
        }
        var profilePath = new GammaLayout(p.Gamma).ProfileDir(SelectedProfile);
        if (!Directory.Exists(profilePath))
        {
            return;
        }
        if (
            !await _dialogs.ConfirmAsync(
                "Delete MO2 profile",
                $"Delete the MO2 profile '{SelectedProfile}' and its settings? This cannot be undone.",
                "Delete",
                danger: true
            )
        )
        {
            return;
        }
        try
        {
            DirUtils.NormalizePermissions(profilePath);
            Directory.Delete(profilePath, true);
            _log.Append($"Deleted MO2 profile {SelectedProfile}");
        }
        catch (Exception e)
        {
            _log.Append($"Could not delete MO2 profile: {e.Message}");
            Refresh();
            // Refresh overwrites StatusText with the profile count; keep the error visible.
            StatusText = $"Could not delete profile: {e.Message}";
            return;
        }
        Refresh();
    }

    private readonly SettingsService _settings;
    private readonly Mo2ProfileService _mo2Profiles;
    private readonly LogService _log;
    private readonly IDialogService _dialogs;
}
