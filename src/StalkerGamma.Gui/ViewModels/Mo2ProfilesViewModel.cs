using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Mods;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>One MO2 profile folder as the MO2 Profiles list shows it.</summary>
public sealed class Mo2ProfileRow(Mo2ProfileInfo info, bool isInUse, bool isGammaTarget)
{
    public string Name => info.Name;

    /// <summary>Mod Organizer opens this profile (selected_profile in ModOrganizer.ini).</summary>
    public bool IsInUse => isInUse;

    /// <summary>GAMMA updates install into this profile (the config profile's Mo2Profile).</summary>
    public bool IsGammaTarget => isGammaTarget;

    public string ModsCaption => Mo2ProfileFolders.ModsCaption(info);

    public string ModifiedCaption => Mo2ProfileFolders.ModifiedCaption(info);

    /// <summary>Why this profile can't be deleted, or null when it can.</summary>
    public string? DeleteBlockedReason => Mo2ProfileFolders.DeleteBlockedReason(isInUse, isGammaTarget);
}

public partial class Mo2ProfilesViewModel : ViewModelBase, IPageViewModel
{
    public ObservableCollection<Mo2ProfileRow> Profiles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteTip), nameof(DuplicateTitle))]
    [NotifyCanExecuteChangedFor(nameof(UseInMo2Command), nameof(DeleteSelectedCommand), nameof(StartDuplicateCommand), nameof(CreateDuplicateCommand))]
    public partial Mo2ProfileRow? SelectedProfile { get; set; }

    /// <summary>"Mod Organizer opens Ironman"; null when there's no ini or no entry.</summary>
    [ObservableProperty]
    public partial string? InUseSummary { get; private set; }

    /// <summary>"GAMMA updates install into G.A.M.M.A"; null without a config profile.</summary>
    [ObservableProperty]
    public partial string? GammaTargetSummary { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    public partial bool HasProfiles { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    public partial string? LoadError { get; private set; }

    public bool ShowEmptyState => !HasProfiles && LoadError is null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseInMo2Command), nameof(DeleteSelectedCommand), nameof(StartDuplicateCommand), nameof(CreateDuplicateCommand))]
    public partial bool IsMo2Running { get; private set; }

    /// <summary>A copy, switch or delete is in progress.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseInMo2Command), nameof(DeleteSelectedCommand), nameof(StartDuplicateCommand), nameof(CreateDuplicateCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>The inline "new profile" row is open.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateDuplicateCommand))]
    public partial bool IsDuplicating { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateDuplicateCommand))]
    public partial string NewProfileName { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateDuplicateCommand))]
    public partial string? NewProfileNameError { get; private set; }

    public string DuplicateTitle => SelectedProfile is { } row ? $"New profile from {row.Name}" : "";

    public string DeleteTip =>
        SelectedProfile?.DeleteBlockedReason
        ?? "Deletes the profile's folder: its mod list, load order and settings. Mods stay installed.";

    [ObservableProperty]
    public partial CalloutSeverity NoticeSeverity { get; private set; }

    [ObservableProperty]
    public partial string? NoticeTitle { get; private set; }

    [ObservableProperty]
    public partial string? NoticeMessage { get; private set; }

    public Mo2ProfilesViewModel(
        SettingsService settings,
        Mo2ProfileService mo2Profiles,
        Mo2Guard guard,
        NavigationService navigation,
        LogService log,
        IDialogService dialogs,
        OperationRunner runner
    )
    {
        _settings = settings;
        _mo2Profiles = mo2Profiles;
        _guard = guard;
        _navigation = navigation;
        _log = log;
        _dialogs = dialogs;
        IsMo2Running = guard.IsMo2Running;
        guard.Changed += OnMo2Changed;
        // Raised on the UI thread, which starts every run the player sees.
        runner.Completed += (_, _) => OnRunCompleted();
    }

    public Task OnNavigatedToAsync(string? section)
    {
        Refresh();
        return Task.CompletedTask;
    }

    [RelayCommand]
    public void Refresh()
    {
        var previous = SelectedProfile?.Name;
        Profiles.Clear();
        LoadError = null;
        InUseSummary = null;
        GammaTargetSummary = null;
        var p = _settings.ActiveProfile;
        try
        {
            if (p is null)
            {
                return;
            }
            var layout = new GammaLayout(p.Gamma);
            if (!Directory.Exists(layout.ProfilesDir))
            {
                return;
            }
            GammaTargetSummary = $"GAMMA updates install into {p.Mo2Profile}";
            var inUse = _mo2Profiles.GetSelectedProfile(p.Gamma);
            InUseSummary = inUse is null ? null : $"Mod Organizer opens {inUse}";
            foreach (var name in Mo2ProfileFolders.Visible(_mo2Profiles.ListProfiles(p.Gamma)))
            {
                var info = Mo2ProfileFolders.Describe(layout, name);
                Profiles.Add(new Mo2ProfileRow(info, name == inUse, name == p.Mo2Profile));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Profiles.Clear();
            LoadError = $"{e.Message} Check that the GAMMA folder is readable, then press Refresh.";
            _log.Append($"Couldn't read the MO2 profiles: {e.Message}");
        }
        finally
        {
            HasProfiles = Profiles.Count > 0;
            SelectedProfile = Profiles.FirstOrDefault(r => r.Name == previous);
            if (SelectedProfile is null)
            {
                IsDuplicating = false;
            }
            UpdateNameError();
        }
    }

    private bool CanUseInMo2() => CanWrite() && SelectedProfile is { IsInUse: false };

    /// <summary>
    /// Makes Mod Organizer open the selected profile, and offers to point GAMMA updates at it
    /// too, since updates only touch the profile they install into.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseInMo2))]
    private async Task UseInMo2Async()
    {
        if (_settings.ActiveProfile is not { } p || SelectedProfile is not { } row)
        {
            return;
        }
        var alsoUpdates = false;
        if (!row.IsGammaTarget && !_settings.IsReadOnly)
        {
            var choice = await _dialogs.ChooseAsync(
                "Also install GAMMA updates into this profile?",
                $"GAMMA updates install into {p.Mo2Profile} now, and only change the mods in that profile. "
                    + $"Install them into {row.Name} instead to keep it up to date.",
                ["Install updates here too", "Only Mod Organizer"],
                1
            );
            if (choice is null)
            {
                return;
            }
            alsoUpdates = choice == 0;
        }
        IsBusy = true;
        try
        {
            _guard.ThrowIfRunning();
            await _mo2Profiles.SetSelectedProfileAsync(p.Gamma, row.Name, CancellationToken.None);
            if (alsoUpdates)
            {
                await SetGammaTargetAsync(p, row.Name);
            }
            ShowNotice(
                CalloutSeverity.Success,
                $"Mod Organizer opens {row.Name}",
                alsoUpdates ? "GAMMA updates install into it too." : "Start Mod Organizer to play with it."
            );
        }
        catch (Mo2RunningException)
        {
            ShowNotice(CalloutSeverity.Warning, "Not changed", Mo2Guard.RunningMessage);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SettingsReadOnlyException)
        {
            ShowNotice(CalloutSeverity.Danger, "Couldn't switch profiles", e.Message);
            _log.Append($"Couldn't switch MO2 profile: {e.Message}");
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    /// <summary>Points the active config profile's updates at another MO2 profile and saves.</summary>
    private async Task SetGammaTargetAsync(CliProfile p, string name)
    {
        var original = p.Clone();
        var edited = p.Clone();
        edited.Mo2Profile = name;
        _settings.ReplaceProfile(p, edited);
        try
        {
            await _settings.SaveAsync();
        }
        catch
        {
            _settings.ReplaceProfile(p, original);
            throw;
        }
        _log.Append($"GAMMA updates now install into the '{name}' MO2 profile");
    }

    private bool CanStartDuplicate() => CanWrite() && SelectedProfile is not null;

    [RelayCommand(CanExecute = nameof(CanStartDuplicate))]
    private void StartDuplicate()
    {
        NewProfileName = UniqueCopyName(SelectedProfile!.Name);
        IsDuplicating = true;
    }

    [RelayCommand]
    private void CancelDuplicate()
    {
        IsDuplicating = false;
        NewProfileName = "";
    }

    partial void OnNewProfileNameChanged(string value) => UpdateNameError();

    private void UpdateNameError() =>
        NewProfileNameError = Mo2ProfileFolders.ValidateNewName(NewProfileName, Profiles.Select(r => r.Name));

    private bool CanCreateDuplicate() =>
        CanWrite()
        && IsDuplicating
        && SelectedProfile is not null
        && NewProfileName.Trim().Length > 0
        && NewProfileNameError is null;

    [RelayCommand(CanExecute = nameof(CanCreateDuplicate))]
    private async Task CreateDuplicateAsync()
    {
        if (_settings.ActiveProfile is not { } p || SelectedProfile is not { } row)
        {
            return;
        }
        var name = NewProfileName.Trim();
        var layout = new GammaLayout(p.Gamma);
        IsBusy = true;
        try
        {
            _guard.ThrowIfRunning();
            await Mo2ProfileFolders.DuplicateAsync(layout.ProfileDir(row.Name), layout.ProfileDir(name));
            _log.Append($"Created MO2 profile '{name}' from '{row.Name}'");
            IsDuplicating = false;
            NewProfileName = "";
            Refresh();
            SelectedProfile = Profiles.FirstOrDefault(r => r.Name == name);
            ShowNotice(CalloutSeverity.Success, $"Created {name}", $"A copy of {row.Name}, with the same mods turned on.");
        }
        catch (Mo2RunningException)
        {
            ShowNotice(CalloutSeverity.Warning, "Not created", Mo2Guard.RunningMessage);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowNotice(CalloutSeverity.Danger, "Couldn't copy the profile", $"{e.Message} Nothing was created.");
            _log.Append($"Couldn't copy MO2 profile: {e.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanDelete() => CanWrite() && SelectedProfile is { DeleteBlockedReason: null };

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteSelectedAsync()
    {
        if (_settings.ActiveProfile is not { } p || SelectedProfile is not { } row)
        {
            return;
        }
        var confirmed = await _dialogs.ConfirmAsync(
            "Delete profile?",
            $"This deletes the {row.Name} profile: its mod list, load order and settings. "
                + "The mods themselves stay installed. It can't be undone.",
            "Delete profile",
            danger: true
        );
        if (!confirmed)
        {
            return;
        }
        IsBusy = true;
        try
        {
            _guard.ThrowIfRunning();
            // Mod Organizer or the settings may have changed while the dialog was open.
            var blocked = Mo2ProfileFolders.DeleteBlockedReason(
                _mo2Profiles.GetSelectedProfile(p.Gamma) == row.Name,
                p.Mo2Profile == row.Name
            );
            if (blocked is not null)
            {
                ShowNotice(CalloutSeverity.Warning, "Not deleted", blocked);
                return;
            }
            var dir = new GammaLayout(p.Gamma).ProfileDir(row.Name);
            // A profile folder linked in from elsewhere: only the link goes.
            var linkTarget = FolderRemoval.LinkTarget(dir);
            await Task.Run(() => FolderRemoval.Delete(dir));
            _log.Append($"Deleted MO2 profile '{row.Name}'");
            ShowNotice(
                CalloutSeverity.Success,
                $"Deleted {row.Name}",
                linkTarget is null
                    ? "Its mods are still installed."
                    : $"It was a link, so only the link is gone. Its files are still in {ModFolders.DisplayPath(linkTarget)}."
            );
        }
        catch (Mo2RunningException)
        {
            ShowNotice(CalloutSeverity.Warning, "Not deleted", Mo2Guard.RunningMessage);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowNotice(CalloutSeverity.Danger, "Couldn't delete the profile", e.Message);
            _log.Append($"Couldn't delete MO2 profile: {e.Message}");
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    [RelayCommand]
    private void GoToInstall() => _navigation.Navigate(PageKey.Install);

    [RelayCommand]
    private void DismissNotice() => NoticeTitle = NoticeMessage = null;

    private bool CanWrite() => !IsMo2Running && !IsBusy;

    private string UniqueCopyName(string source)
    {
        var name = $"{source} copy";
        for (var i = 2; Profiles.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)); i++)
        {
            name = $"{source} copy {i}";
        }
        return name;
    }

    private void ShowNotice(CalloutSeverity severity, string title, string message)
    {
        NoticeSeverity = severity;
        NoticeTitle = title;
        NoticeMessage = message;
    }

    private void OnMo2Changed()
    {
        var wasRunning = IsMo2Running;
        IsMo2Running = _guard.IsMo2Running;
        // Mod Organizer writes ModOrganizer.ini and the profiles when it closes.
        if (wasRunning && !IsMo2Running)
        {
            Refresh();
        }
    }

    // An install creates the GAMMA profile and an update rewrites its mod list.
    private void OnRunCompleted()
    {
        if (_navigation.Current == PageKey.Mo2Profiles)
        {
            Refresh();
        }
    }

    private readonly SettingsService _settings;
    private readonly Mo2ProfileService _mo2Profiles;
    private readonly Mo2Guard _guard;
    private readonly NavigationService _navigation;
    private readonly LogService _log;
    private readonly IDialogService _dialogs;
}
