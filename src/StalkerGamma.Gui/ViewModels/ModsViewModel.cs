using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Stalker.Gamma.Utilities;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Mods;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>One modlist.txt line as the Mods grid shows it.</summary>
/// <param name="onToggled">Called whenever a toggleable row's checkbox changes.</param>
public sealed partial class ModRow(Action<ModRow> onToggled) : ObservableObject
{
    public required string Name { get; init; }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    /// <summary>Non-null for MO2 lines we don't manage (not +/-); preserved verbatim.</summary>
    public string? Raw { get; init; }

    public bool IsToggleable => Raw is null;

    /// <summary>
    /// Comments and blank lines are kept so the file round-trips, but they are not mods: keep
    /// them out of the grid.
    /// </summary>
    public bool IsListed => Raw is null || (!string.IsNullOrWhiteSpace(Raw) && Raw.TrimStart()[0] != '#');

    /// <summary>An MO2 separator: a group heading in Mod Organizer's list, with no files.</summary>
    public bool IsSeparator => Raw is null && ModFolders.IsSeparator(Name);

    /// <summary>A real mod the player can switch on or off.</summary>
    public bool IsMod => Raw is null && !IsSeparator;

    /// <summary>A line Mod Organizer manages itself, such as '*' for unmanaged game files.</summary>
    public bool IsUnmanaged => Raw is not null;

    public string DisplayName =>
        IsSeparator ? Name[..^ModFolders.SeparatorSuffix.Length].Trim()
        : Raw is not null ? Raw.Trim().TrimStart('*').Trim()
        : string.IsNullOrWhiteSpace(Name) ? "Unnamed entry"
        : Name;

    /// <summary>The separator heading, in capitals for the eyebrow style.</summary>
    public string GroupTitle => DisplayName.ToUpperInvariant();

    /// <summary>The separator this row sits under in Mod Organizer, if any.</summary>
    public ModRow? Group { get; internal set; }

    /// <summary>Separators only: the group's members are hidden.</summary>
    [ObservableProperty]
    public partial bool IsCollapsed { get; set; }

    /// <summary>Separators only: "3 of 12 on".</summary>
    [ObservableProperty]
    public partial string GroupSummary { get; set; } = "";

    partial void OnEnabledChanged(bool value)
    {
        if (IsToggleable)
        {
            onToggled(this);
        }
    }
}

/// <summary>An MO2 profile in the Mods page's picker.</summary>
/// <param name="IsGammaTarget">GAMMA installs its updates into this profile.</param>
public sealed record Mo2ProfileOption(string Name, bool IsGammaTarget);

public partial class ModsViewModel : ViewModelBase, IPageViewModel
{
    /// <summary>Every entry, in modlist order: this is what gets written back.</summary>
    public List<ModRow> Mods { get; } = [];

    /// <summary>
    /// What the grid shows, in Mod Organizer's order (modlist.txt lists the highest priority
    /// first, so the grid shows it bottom-up): <see cref="Mods"/> narrowed by the filter and
    /// collapsed groups.
    /// </summary>
    public ObservableCollection<ModRow> VisibleMods { get; } = [];

    public ObservableCollection<Mo2ProfileOption> Profiles { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand), nameof(DeleteSelectedFilesCommand))]
    public partial ModRow? SelectedMod { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfiles))]
    public partial Mo2ProfileOption? SelectedProfile { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltering))]
    public partial string Filter { get; set; } = "";

    public bool IsFiltering => !string.IsNullOrWhiteSpace(Filter);

    /// <summary>The "Collapse groups" toggle.</summary>
    [ObservableProperty]
    public partial bool GroupsCollapsed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsMo2Running { get; private set; }

    /// <summary>A list is loaded and Mod Organizer is closed, so changes can be saved.</summary>
    public bool CanEdit => HasMods && !IsMo2Running;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(ShowEmptyState))]
    public partial bool HasMods { get; private set; }

    [ObservableProperty]
    public partial bool HasGroups { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    public partial bool IsLoading { get; private set; }

    /// <summary>Nothing to show and nothing went wrong: no profile, or no modlist.txt.</summary>
    public bool ShowEmptyState => !HasMods && !IsLoading && LoadError is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    public partial string? LoadError { get; private set; }

    public bool HasProfiles => Profiles.Count > 0;

    public string EmptyMessage =>
        HasActiveProfile && HasProfiles
            ? "Install GAMMA first, or pick the MO2 profile above."
            : "Install GAMMA first. Its mod list shows up here.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    public partial bool HasActiveProfile { get; private set; }

    [ObservableProperty]
    public partial string EnabledSummary { get; private set; } = "";

    /// <summary>"3 matches" while filtering.</summary>
    [ObservableProperty]
    public partial string MatchSummary { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasNoMatches { get; private set; }

    /// <summary>Selected profile is not the one GAMMA updates install into.</summary>
    [ObservableProperty]
    public partial string? OtherProfileNote { get; private set; }

    // The page's one result callout: what the last action did, or why it failed.
    [ObservableProperty]
    public partial CalloutSeverity NoticeSeverity { get; private set; }

    [ObservableProperty]
    public partial string? NoticeTitle { get; private set; }

    [ObservableProperty]
    public partial string? NoticeMessage { get; private set; }

    /// <summary>Aspect ratios the bundled 2D-scope patches cover; see UltrawideFixService.</summary>
    public IReadOnlyList<string> AspectRatios => UltrawideFixService.AspectRatios;

    [ObservableProperty]
    public partial string SelectedAspectRatio { get; set; } = UltrawideFixService.AspectRatios[0];

    [ObservableProperty]
    public partial bool IsUltrawideExpanded { get; set; }

    [ObservableProperty]
    public partial CalloutSeverity UltrawideSeverity { get; private set; }

    [ObservableProperty]
    public partial string? UltrawideMessage { get; private set; }

    public ModsViewModel(
        SettingsService settings,
        GuiSettingsService gui,
        LogService log,
        UltrawideFixService ultrawideFix,
        ModListWriter writer,
        Mo2Guard guard,
        Mo2ProfileService mo2Profiles,
        NavigationService navigation,
        IDialogService dialogs
    )
    {
        _settings = settings;
        _gui = gui;
        _log = log;
        _ultrawideFix = ultrawideFix;
        _writer = writer;
        _guard = guard;
        _mo2Profiles = mo2Profiles;
        _navigation = navigation;
        _dialogs = dialogs;
        _toggled = OnRowToggled;
        IsMo2Running = guard.IsMo2Running;
        IsUltrawideExpanded = gui.Current.UltrawideCardExpanded ?? false;
        guard.Changed += OnMo2Changed;
        settings.ActiveProfileChanged += () => _keepSelection = false;
        Profiles.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasProfiles));
            OnPropertyChanged(nameof(EmptyMessage));
        };
    }

    public Task OnNavigatedToAsync(string? section) => RefreshAsync();

    /// <summary>The save in flight, if any; tests wait on it.</summary>
    internal Task PendingSave => _saving ?? Task.CompletedTask;

    /// <summary>
    /// Fills in what the remembered setting leaves open: whether the ultrawide card starts open
    /// and which ratio it offers, from the shape of the main screen.
    /// </summary>
    public void UseScreenAspect(double aspect)
    {
        if (aspect <= 0)
        {
            return;
        }
        if (_gui.Current.UltrawideCardExpanded is null)
        {
            _applyingScreenDefault = true;
            IsUltrawideExpanded = aspect > 1.9;
            _applyingScreenDefault = false;
        }
        if (!_aspectChosen)
        {
            SelectedAspectRatio = aspect switch
            {
                >= 3.0 => "32:9",
                > 1.9 => "21:9",
                >= 1.55 and < 1.7 => "16:10",
                _ => SelectedAspectRatio,
            };
            _aspectChosen = false;
        }
    }

    partial void OnSelectedAspectRatioChanged(string value) => _aspectChosen = true;

    partial void OnIsUltrawideExpandedChanged(bool value)
    {
        if (_applyingScreenDefault || _gui.Current.UltrawideCardExpanded == value)
        {
            return;
        }
        _gui.Current.UltrawideCardExpanded = value;
        _ = SaveGuiSettingsAsync();
    }

    private async Task SaveGuiSettingsAsync()
    {
        try
        {
            await _gui.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Append($"Couldn't save gui-settings.json: {e.Message}");
        }
    }

    partial void OnFilterChanged(string value)
    {
        ApplyFilter();
        SetShownCommand.NotifyCanExecuteChanged();
    }

    partial void OnGroupsCollapsedChanged(bool value)
    {
        if (_syncingGroups)
        {
            return;
        }
        foreach (var row in Mods.Where(m => m.IsSeparator))
        {
            row.IsCollapsed = value;
        }
        ApplyFilter();
    }

    partial void OnSelectedProfileChanged(Mo2ProfileOption? value)
    {
        OtherProfileNote = value is null || value.IsGammaTarget || _settings.ActiveProfile is not { } p
            ? null
            : $"GAMMA updates install into {p.Mo2Profile}, not this profile.";
        if (!_fillingProfiles)
        {
            _keepSelection = true;
            _ = LoadModsAsync();
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        FillProfiles();
        await LoadModsAsync();
    }

    /// <summary>Lists the GAMMA folder's MO2 profiles, keeping the picked one when it still exists.</summary>
    private void FillProfiles()
    {
        var p = _settings.ActiveProfile;
        HasActiveProfile = p is not null;
        var previous = _keepSelection ? SelectedProfile?.Name : null;
        _fillingProfiles = true;
        try
        {
            Profiles.Clear();
            if (p is null)
            {
                SelectedProfile = null;
                return;
            }
            foreach (var name in _mo2Profiles.ListProfiles(p.Gamma).Where(n => !n.StartsWith('.')))
            {
                Profiles.Add(new Mo2ProfileOption(name, name == p.Mo2Profile));
            }
            SelectedProfile =
                Profiles.FirstOrDefault(o => o.Name == previous)
                ?? Profiles.FirstOrDefault(o => o.IsGammaTarget)
                ?? Profiles.FirstOrDefault();
        }
        finally
        {
            _fillingProfiles = false;
        }
        _keepSelection = true;
    }

    private async Task LoadModsAsync()
    {
        // A queued save holds the previous list; let it land before reading the file back.
        await PendingSave;
        var load = ++_loadGeneration;
        IsLoading = true;
        LoadError = null;
        _loadedPath = null;
        SelectedMod = null;
        Mods.Clear();
        VisibleMods.Clear();
        try
        {
            var p = _settings.ActiveProfile;
            if (p is null || SelectedProfile is null)
            {
                return;
            }
            var path = new GammaLayout(p.Gamma).ModListPath(SelectedProfile.Name);
            if (!File.Exists(path))
            {
                return;
            }
            var records = await ModListUtility.GetModListAsync(path);
            if (load != _loadGeneration)
            {
                return;
            }
            _suppressSaves = true;
            foreach (var record in records)
            {
                Mods.Add(
                    new ModRow(_toggled)
                    {
                        Name = record.Name,
                        Enabled = record.Status == ModStatus.Enabled,
                        Raw = record.Status == ModStatus.Passthrough ? record.Raw : null,
                    }
                );
            }
            _suppressSaves = false;
            _loadedPath = path;
            AssignGroups();
        }
        catch (Exception e)
        {
            Mods.Clear();
            LoadError = $"{e.Message} Check that the file is readable, then press Refresh.";
            _log.Append($"Couldn't read the mod list: {e.Message}");
        }
        finally
        {
            _suppressSaves = false;
            if (load == _loadGeneration)
            {
                IsLoading = false;
                HasMods = Mods.Any(m => m.IsMod);
                HasGroups = Mods.Any(m => m.IsSeparator);
                ApplyFilter();
                UpdateCounts();
                NotifyCommands();
            }
        }
    }

    /// <summary>
    /// Ties each row to the separator above it in Mod Organizer, and applies the collapse
    /// toggle to the new separators.
    /// </summary>
    private void AssignGroups()
    {
        ModRow? group = null;
        foreach (var row in DisplayOrder())
        {
            if (row.IsSeparator)
            {
                group = row;
                row.IsCollapsed = GroupsCollapsed;
            }
            else
            {
                row.Group = group;
            }
        }
    }

    private IEnumerable<ModRow> DisplayOrder()
    {
        for (var i = Mods.Count - 1; i >= 0; i--)
        {
            if (Mods[i].IsListed)
            {
                yield return Mods[i];
            }
        }
    }

    internal static List<ModRow> SelectVisible(IEnumerable<ModRow> displayOrder, string filter)
    {
        var needle = filter.Trim();
        var visible = new List<ModRow>();
        if (needle.Length == 0)
        {
            foreach (var row in displayOrder)
            {
                if (row.IsSeparator || row.Group?.IsCollapsed != true)
                {
                    visible.Add(row);
                }
            }
            return visible;
        }

        // While filtering, groups are never collapsed, a match on a heading shows its whole
        // group, and a matching mod brings its heading along for context.
        ModRow? lastShownGroup = null;
        foreach (var row in displayOrder)
        {
            if (row.IsSeparator)
            {
                if (Matches(row, needle))
                {
                    visible.Add(row);
                    lastShownGroup = row;
                }
                continue;
            }
            var groupMatches = row.Group is { } g && Matches(g, needle);
            if (!groupMatches && !Matches(row, needle))
            {
                continue;
            }
            if (row.Group is { } group && lastShownGroup != group)
            {
                visible.Add(group);
                lastShownGroup = group;
            }
            visible.Add(row);
        }
        return visible;

        static bool Matches(ModRow row, string needle) =>
            row.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplyFilter()
    {
        var wanted = SelectVisible(DisplayOrder(), Filter ?? "");
        // Edit the shown list in place rather than replacing it, so collapsing a group or typing
        // in the filter doesn't throw the grid back to the top. Both lists keep display order.
        var keep = wanted.ToHashSet();
        var i = 0;
        foreach (var row in wanted)
        {
            while (i < VisibleMods.Count && VisibleMods[i] != row && !keep.Contains(VisibleMods[i]))
            {
                VisibleMods.RemoveAt(i);
            }
            if (i < VisibleMods.Count && VisibleMods[i] == row)
            {
                i++;
                continue;
            }
            VisibleMods.Insert(i++, row);
        }
        while (VisibleMods.Count > i)
        {
            VisibleMods.RemoveAt(VisibleMods.Count - 1);
        }

        var matches = VisibleMods.Count(m => m.IsMod);
        MatchSummary = matches == 1 ? "1 match" : $"{matches} matches";
        HasNoMatches = HasMods && IsFiltering && VisibleMods.Count == 0;
        SetShownCommand.NotifyCanExecuteChanged();
    }

    private void UpdateCounts()
    {
        var mods = Mods.Where(m => m.IsMod).ToList();
        EnabledSummary = mods.Count == 0 ? "" : $"{mods.Count(m => m.Enabled)} of {mods.Count} enabled";
        var members = mods.Where(m => m.Group is not null).ToLookup(m => m.Group!);
        foreach (var group in Mods.Where(m => m.IsSeparator))
        {
            var inGroup = members[group].ToList();
            group.GroupSummary = inGroup.Count == 0 ? "Empty" : $"{inGroup.Count(m => m.Enabled)} of {inGroup.Count} on";
        }
    }

    [RelayCommand]
    private void ToggleGroup(ModRow? separator)
    {
        if (separator is not { IsSeparator: true } || IsFiltering)
        {
            return;
        }
        separator.IsCollapsed = !separator.IsCollapsed;
        _syncingGroups = true;
        GroupsCollapsed = Mods.Where(m => m.IsSeparator).All(m => m.IsCollapsed);
        _syncingGroups = false;
        ApplyFilter();
    }

    [RelayCommand]
    private void ClearFilter() => Filter = "";

    private void OnRowToggled(ModRow row)
    {
        if (_suppressSaves)
        {
            return;
        }
        UpdateCounts();
        RequestSave();
    }

    /// <summary>
    /// Saves the current list. Toggles that arrive while a save runs are written by one more
    /// save afterwards, so the file always ends with the latest state.
    /// </summary>
    private void RequestSave()
    {
        _saveRequested = true;
        if (_saving is null || _saving.IsCompleted)
        {
            _saving = SaveLoopAsync();
        }
    }

    private async Task SaveLoopAsync()
    {
        while (_saveRequested)
        {
            _saveRequested = false;
            await SaveOnceAsync();
        }
    }

    private async Task SaveOnceAsync()
    {
        var path = _loadedPath;
        if (path is null)
        {
            return;
        }
        var records = Snapshot();
        try
        {
            await _writer.SaveAsync(path, records);
        }
        catch (Mo2RunningException)
        {
            _saveRequested = false;
            ShowNotice(CalloutSeverity.Warning, "Not saved", Mo2Guard.RunningMessage);
            await ReloadAfterFailedSaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _saveRequested = false;
            _log.Append($"Couldn't save {path}: {e.Message}");
            ShowNotice(
                CalloutSeverity.Danger,
                "Couldn't save the mod list",
                $"{e.Message} The list below is back to what's on disk."
            );
            await ReloadAfterFailedSaveAsync();
        }
    }

    // Puts the checkboxes back to what the file says, so the grid never shows unsaved state.
    private async Task ReloadAfterFailedSaveAsync()
    {
        _saving = null;
        await LoadModsAsync();
    }

    private List<ModListRecord> Snapshot() =>
        Mods.Select(m => m.Raw is not null
                ? new ModListRecord { Name = m.Name, Status = ModStatus.Passthrough, Raw = m.Raw }
                : new ModListRecord { Name = m.Name, Status = m.Enabled ? ModStatus.Enabled : ModStatus.Disabled })
            .ToList();

    /// <summary>
    /// Turns every mod the filter shows on or off in one write. Needs a filter, so a stray
    /// click can't switch on GAMMA's whole optional list.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSetShown))]
    private void SetShown(string? enable)
    {
        var target = enable == "on";
        var rows = VisibleMods.Where(m => m.IsMod && m.Enabled != target).ToList();
        if (rows.Count == 0)
        {
            return;
        }
        _suppressSaves = true;
        foreach (var row in rows)
        {
            row.Enabled = target;
        }
        _suppressSaves = false;
        UpdateCounts();
        RequestSave();
        _log.Append($"{(target ? "Enabled" : "Disabled")} {rows.Count} mod(s) in {SelectedProfile?.Name}");
    }

    private bool CanSetShown(string? enable) => CanEdit && IsFiltering && VisibleMods.Any(m => m.IsMod);

    /// <summary>Takes the mod off this profile's list, as the CLI does. Its files stay.</summary>
    [RelayCommand(CanExecute = nameof(CanActOnSelected))]
    private async Task RemoveSelectedAsync()
    {
        if (SelectedMod is not { IsMod: true } mod || SelectedProfile is not { } profile)
        {
            return;
        }
        if (
            !await _dialogs.ConfirmAsync(
                "Remove from profile?",
                $"{mod.DisplayName} comes off the mod list of the {profile.Name} profile. Its files stay in the mods folder: Mod Organizer lists it again, switched off, the next time it opens, and enabling it there adds it back.",
                "Remove from profile"
            )
        )
        {
            return;
        }
        if (!await RemoveRowAsync(mod))
        {
            return;
        }
        _log.Append($"Removed '{mod.Name}' from the {profile.Name} mod list");
        ShowNotice(CalloutSeverity.Success, $"Removed from {profile.Name}", mod.DisplayName);
    }

    /// <summary>Deletes the mod's folder, which every MO2 profile shares, and removes the entry.</summary>
    [RelayCommand(CanExecute = nameof(CanDeleteSelectedFiles))]
    private async Task DeleteSelectedFilesAsync()
    {
        var p = _settings.ActiveProfile;
        if (p is null || SelectedMod is not { IsMod: true } mod || SelectedProfile is not { } profile)
        {
            return;
        }
        var dir = ModFolders.ResolveModDir(p.Gamma, mod.Name);
        if (dir is null)
        {
            return;
        }
        var others = ModFolders.ProfilesListing(
            p.Gamma,
            Profiles.Select(o => o.Name),
            mod.Name,
            profile.Name
        );
        var message =
            $"This deletes the {mod.DisplayName} folder from {ModFolders.DisplayPath(new GammaLayout(p.Gamma).ModsDir)} and removes it from the {profile.Name} profile. It can't be undone.";
        if (others.Count > 0)
        {
            message +=
                $"\n\n{Join(others)} {(others.Count == 1 ? "still lists" : "still list")} it, and Mod Organizer will show it there as missing.";
        }
        message += "\n\nGAMMA updates will reinstall it. Disable it instead to keep it off.";
        if (!await _dialogs.ConfirmAsync("Delete mod files?", message, "Delete files", danger: true))
        {
            return;
        }
        if (IsMo2Running)
        {
            ShowNotice(CalloutSeverity.Warning, "Not deleted", Mo2Guard.RunningMessage);
            return;
        }
        try
        {
            if (Directory.Exists(dir))
            {
                await Task.Run(() =>
                {
                    DirUtils.NormalizePermissions(dir);
                    Directory.Delete(dir, true);
                });
                _log.Append($"Deleted mod folder {dir}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Usually a file the running game still holds open.
            _log.Append($"Couldn't delete {dir}: {e.Message}");
            ShowNotice(
                CalloutSeverity.Danger,
                $"Couldn't delete all of {mod.DisplayName}",
                $"{e.Message} Close the game if it's running, then try again."
            );
            return;
        }
        if (await RemoveRowAsync(mod))
        {
            ShowNotice(CalloutSeverity.Success, "Mod files deleted", mod.DisplayName);
        }
    }

    private bool CanActOnSelected() => CanEdit && SelectedMod is { IsMod: true };

    private bool CanDeleteSelectedFiles() =>
        CanActOnSelected()
        && _settings.ActiveProfile is { } p
        && ModFolders.ResolveModDir(p.Gamma, SelectedMod!.Name) is { } dir
        && Directory.Exists(dir);

    /// <summary>Drops the row and writes the list; puts the row back if the write fails.</summary>
    private async Task<bool> RemoveRowAsync(ModRow mod)
    {
        var index = Mods.IndexOf(mod);
        if (index < 0 || _loadedPath is null)
        {
            return false;
        }
        await PendingSave;
        Mods.RemoveAt(index);
        var records = Snapshot();
        try
        {
            await _writer.SaveAsync(_loadedPath, records);
        }
        catch (Exception e) when (e is Mo2RunningException or IOException or UnauthorizedAccessException)
        {
            Mods.Insert(index, mod);
            _log.Append($"Couldn't save the mod list: {e.Message}");
            ShowNotice(
                e is Mo2RunningException ? CalloutSeverity.Warning : CalloutSeverity.Danger,
                "Couldn't save the mod list",
                e.Message
            );
            return false;
        }
        VisibleMods.Remove(mod);
        if (SelectedMod == mod)
        {
            SelectedMod = null;
        }
        HasMods = Mods.Any(m => m.IsMod);
        ApplyFilter();
        UpdateCounts();
        NotifyCommands();
        return true;
    }

    /// <summary>
    /// Un-stretches the in-game UI on ultrawide monitors by switching on the widescreen fixes
    /// GAMMA already installs but ships disabled. Undo it by unticking them in the list.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task FixUltrawideAsync()
    {
        var p = _settings.ActiveProfile;
        if (p is null || SelectedProfile is null)
        {
            return;
        }
        await PendingSave;
        try
        {
            var result = await _ultrawideFix.ApplyAsync(p.Gamma, SelectedProfile.Name, SelectedAspectRatio);
            UltrawideSeverity = !result.Ok ? CalloutSeverity.Danger
                : result.Warning is not null ? CalloutSeverity.Warning
                : CalloutSeverity.Success;
            UltrawideMessage = result.Warning is null ? result.Message : $"{result.Message} {result.Warning}";
            if (result.Ok)
            {
                await LoadModsAsync();
            }
        }
        catch (Mo2RunningException e)
        {
            UltrawideSeverity = CalloutSeverity.Warning;
            UltrawideMessage = e.Message;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            UltrawideSeverity = CalloutSeverity.Danger;
            UltrawideMessage = $"Couldn't change the mod list. {e.Message}";
            _log.Append($"Ultrawide fix failed: {e.Message}");
        }
    }

    [RelayCommand]
    private void GoToInstall() => _navigation.Navigate(PageKey.Install);

    [RelayCommand]
    private void DismissNotice() => NoticeTitle = NoticeMessage = null;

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
        NotifyCommands();
        // Mod Organizer writes its own copy of the list when it closes; show that one.
        if (wasRunning && !IsMo2Running && _loadedPath is not null)
        {
            _ = LoadModsAsync();
        }
    }

    partial void OnIsMo2RunningChanged(bool value) => NotifyCommands();

    partial void OnHasModsChanged(bool value) => NotifyCommands();

    private void NotifyCommands()
    {
        SetShownCommand.NotifyCanExecuteChanged();
        RemoveSelectedCommand.NotifyCanExecuteChanged();
        DeleteSelectedFilesCommand.NotifyCanExecuteChanged();
        FixUltrawideCommand.NotifyCanExecuteChanged();
    }

    private static string Join(IReadOnlyList<string> names) =>
        names.Count switch
        {
            1 => names[0],
            2 => $"{names[0]} and {names[1]}",
            _ => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
        };

    private readonly SettingsService _settings;
    private readonly GuiSettingsService _gui;
    private readonly LogService _log;
    private readonly IDialogService _dialogs;
    private readonly UltrawideFixService _ultrawideFix;
    private readonly ModListWriter _writer;
    private readonly Mo2Guard _guard;
    private readonly Mo2ProfileService _mo2Profiles;
    private readonly NavigationService _navigation;
    private readonly Action<ModRow> _toggled;
    private string? _loadedPath;
    private Task? _saving;
    private bool _saveRequested;
    private bool _suppressSaves;
    private bool _fillingProfiles;
    private bool _keepSelection;
    private bool _syncingGroups;
    private bool _applyingScreenDefault;
    private bool _aspectChosen;
    private int _loadGeneration;
}
