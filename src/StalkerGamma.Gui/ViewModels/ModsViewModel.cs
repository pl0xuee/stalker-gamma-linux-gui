using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
        IDialogService dialogs,
        OperationRunner runner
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
        // Raised on the UI thread, which starts every run the player sees.
        runner.Completed += (_, _) => OnRunCompleted();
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

    /// <summary>The reload after a run, if any; tests wait on it.</summary>
    internal Task PendingReload => _reloading ?? Task.CompletedTask;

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
        _onDisk = [];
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
            _onDisk = Lines(records);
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
        _pendingToggles[row.Name] = row.Enabled;
        UpdateCounts();
        RequestSave();
    }

    /// <summary>
    /// Saves the checkboxes changed since the last save. Toggles that arrive while a save runs are written by one more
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
        var reload = false;
        while (_saveRequested)
        {
            _saveRequested = false;
            reload |= await SaveOnceAsync();
        }
        if (reload)
        {
            // LoadModsAsync waits for the save in flight, which is this one.
            _saving = null;
            await LoadModsAsync();
        }
    }

    /// <summary>
    /// Applies the pending checkbox changes to the file as it is now, by mod name, so a list that
    /// changed on disk since the page loaded (a GAMMA update, the CLI) keeps its new entries and
    /// order. Returns true when the grid no longer matches the file and has to be reloaded.
    /// </summary>
    private async Task<bool> SaveOnceAsync()
    {
        var path = _loadedPath;
        var changes = new Dictionary<string, bool>(_pendingToggles, StringComparer.Ordinal);
        _pendingToggles.Clear();
        if (path is null || changes.Count == 0)
        {
            return false;
        }
        try
        {
            var edit = await EditFileAsync(
                path,
                changes.Keys,
                records =>
                {
                    var changed = false;
                    foreach (var record in records)
                    {
                        if (record.Status != ModStatus.Passthrough && changes.TryGetValue(record.Name, out var on))
                        {
                            var status = on ? ModStatus.Enabled : ModStatus.Disabled;
                            changed |= record.Status != status;
                            record.Status = status;
                        }
                    }
                    return changed;
                }
            );
            if (edit.Missing.Count > 0)
            {
                ShowNotice(
                    CalloutSeverity.Warning,
                    "Not saved",
                    $"{Join(edit.Missing)} {(edit.Missing.Count == 1 ? "isn't" : "aren't")} in this profile's mod list any more. The list below is the file as it is now."
                );
                return true;
            }
            if (edit.ChangedOnDisk)
            {
                ShowNotice(
                    CalloutSeverity.Info,
                    "Mod list reloaded",
                    "Something else changed modlist.txt since this page opened, such as a GAMMA update. Your change is saved, and the list below is the file as it is now."
                );
                return true;
            }
            return false;
        }
        catch (Mo2RunningException)
        {
            DropPendingSaves();
            ShowNotice(CalloutSeverity.Warning, "Not saved", Mo2Guard.RunningMessage);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DropPendingSaves();
            _log.Append($"Couldn't save {path}: {e.Message}");
            ShowNotice(
                CalloutSeverity.Danger,
                "Couldn't save the mod list",
                $"{e.Message} The list below is back to what's on disk."
            );
            return true;
        }
    }

    // After a failed save the grid goes back to the file, so the checkboxes never show unsaved state.
    private void DropPendingSaves()
    {
        _saveRequested = false;
        _pendingToggles.Clear();
    }

    /// <summary>What an edit found in the file besides the change itself.</summary>
    /// <param name="ChangedOnDisk">The file no longer matched what this page last read or wrote.</param>
    /// <param name="Missing">Names the edit was for that the file doesn't list.</param>
    private sealed record FileEdit(bool ChangedOnDisk, IReadOnlyList<string> Missing);

    /// <summary>
    /// Runs <paramref name="edit"/> on the file as it is now, under the writer's lock, and
    /// remembers the result as what's on disk.
    /// </summary>
    private async Task<FileEdit> EditFileAsync(
        string path,
        IEnumerable<string> names,
        Func<List<ModListRecord>, bool> edit
    )
    {
        var expected = _onDisk;
        var changedOnDisk = false;
        List<string> missing = [];
        List<string> after = [];
        await _writer.EditAsync(
            path,
            records =>
            {
                changedOnDisk = !Lines(records).SequenceEqual(expected);
                var listed = records
                    .Where(r => r.Status != ModStatus.Passthrough)
                    .Select(r => r.Name)
                    .ToHashSet(StringComparer.Ordinal);
                missing = names.Where(n => !listed.Contains(n)).ToList();
                var changed = edit(records);
                after = Lines(records);
                return changed;
            }
        );
        _onDisk = after;
        return new FileEdit(changedOnDisk, missing);
    }

    // The file's lines as the writer writes them, to tell whether something else changed it.
    private static List<string> Lines(IEnumerable<ModListRecord> records) =>
        records
            .Select(r => r.Status switch
            {
                ModStatus.Passthrough => r.Raw ?? r.Name,
                ModStatus.Enabled => $"+{r.Name}",
                _ => $"-{r.Name}",
            })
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
            _pendingToggles[row.Name] = target;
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
        var othersNote = others.Count == 0
            ? ""
            : $"\n\n{Join(others)} {(others.Count == 1 ? "still lists" : "still list")} it, and Mod Organizer will show it there as missing.";
        // A symlinked working copy: only the link goes, the files it points to stay.
        var linkTarget = FolderRemoval.LinkTarget(dir);
        var confirmed = linkTarget is not null
            ? await _dialogs.ConfirmAsync(
                "Remove mod link?",
                $"{mod.DisplayName} is a link to a folder outside GAMMA. This removes the link and takes it off the {profile.Name} profile. The files stay where they are:\n\n{ModFolders.DisplayPath(linkTarget)}{othersNote}",
                "Remove link"
            )
            : await _dialogs.ConfirmAsync(
                "Delete mod files?",
                $"This deletes the {mod.DisplayName} folder and takes it off the {profile.Name} profile. It can't be undone.\n\n{ModFolders.DisplayPath(dir)}{othersNote}\n\nGAMMA updates will reinstall it. Disable it instead to keep it off.",
                "Delete files",
                danger: true
            );
        if (!confirmed)
        {
            return;
        }
        if (IsMo2Running)
        {
            ShowNotice(CalloutSeverity.Warning, "Not deleted", Mo2Guard.RunningMessage);
            return;
        }
        var removedLink = false;
        try
        {
            if (Directory.Exists(dir))
            {
                // Checked again: the folder may have been swapped for a link while the dialog was open.
                removedLink = FolderRemoval.LinkTarget(dir) is not null;
                await Task.Run(() => FolderRemoval.Delete(dir));
                _log.Append(removedLink ? $"Removed mod link {dir}" : $"Deleted mod folder {dir}");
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
            if (removedLink)
            {
                ShowNotice(CalloutSeverity.Success, "Mod link removed", $"{mod.DisplayName}. Its files are still in {ModFolders.DisplayPath(linkTarget ?? dir)}.");
            }
            else
            {
                ShowNotice(CalloutSeverity.Success, "Mod files deleted", mod.DisplayName);
            }
        }
    }

    private bool CanActOnSelected() => CanEdit && SelectedMod is { IsMod: true };

    private bool CanDeleteSelectedFiles() =>
        CanActOnSelected()
        && _settings.ActiveProfile is { } p
        && ModFolders.ResolveModDir(p.Gamma, SelectedMod!.Name) is { } dir
        && Directory.Exists(dir);

    /// <summary>Takes the mod's line out of the file; the grid follows when that worked.</summary>
    private async Task<bool> RemoveRowAsync(ModRow mod)
    {
        await PendingSave;
        var path = _loadedPath;
        if (path is null || !Mods.Contains(mod))
        {
            return false;
        }
        FileEdit edit;
        try
        {
            edit = await EditFileAsync(
                path,
                [mod.Name],
                records => records.RemoveAll(r => r.Status != ModStatus.Passthrough && r.Name == mod.Name) > 0
            );
        }
        catch (Exception e) when (e is Mo2RunningException or IOException or UnauthorizedAccessException)
        {
            _log.Append($"Couldn't save the mod list: {e.Message}");
            ShowNotice(
                e is Mo2RunningException ? CalloutSeverity.Warning : CalloutSeverity.Danger,
                "Couldn't save the mod list",
                e.Message
            );
            return false;
        }
        if (edit.ChangedOnDisk)
        {
            await LoadModsAsync();
            return true;
        }
        Mods.Remove(mod);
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

    // An install or update rewrites modlist.txt; show the new list rather than the one from before.
    private void OnRunCompleted()
    {
        if (_navigation.Current == PageKey.Mods)
        {
            _reloading = RefreshAsync();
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

    /// <summary>modlist.txt's lines as this page last read or wrote them.</summary>
    private List<string> _onDisk = [];

    /// <summary>Checkbox changes not yet written, by mod name.</summary>
    private readonly Dictionary<string, bool> _pendingToggles = new(StringComparer.Ordinal);
    private Task? _saving;
    private Task? _reloading;
    private bool _saveRequested;
    private bool _suppressSaves;
    private bool _fillingProfiles;
    private bool _keepSelection;
    private bool _syncingGroups;
    private bool _applyingScreenDefault;
    private bool _aspectChosen;
    private int _loadGeneration;
}
