using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Stalker.Gamma.ModDb.Services;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Desktop;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>A problem shown on the page; <see cref="Command"/> is a terminal command that fixes it.</summary>
public sealed record SettingsProblem(string Title, string Message, string? Command = null)
{
    public bool HasCommand => Command is not null;
}

/// <summary>
/// The Settings page. Profiles are edited on a copy and only reach settings.json, and so the
/// next install or update, when Save is pressed. The Application and Network cards save as soon
/// as they change: they don't belong to a profile and must work with none.
/// </summary>
public partial class SettingsViewModel : ViewModelBase, IPageViewModel
{
    public const string ProfilesSection = "profiles";
    public const string ApplicationSection = "application";
    public const string NetworkSection = "network";

    public SettingsViewModel(
        SettingsService settings,
        GuiSettingsService gui,
        Mo2ProfileService mo2Profiles,
        DiskInfoService disk,
        LogService log,
        IDialogService dialogs,
        OperationRunner runner,
        AppUpdateService appUpdate,
        UpdateStatusService updateStatus,
        DesktopIntegrationService desktop
    )
    {
        _settings = settings;
        _mo2Profiles = mo2Profiles;
        _disk = disk;
        _log = log;
        _dialogs = dialogs;
        Folders =
        [
            new FolderField(this, "Anomaly", "Choose the Anomaly folder", p => p.Anomaly, (p, v) => p.Anomaly = v),
            new FolderField(this, "GAMMA", "Choose the GAMMA folder", p => p.Gamma, (p, v) => p.Gamma = v),
            new FolderField(this, "Download cache", "Choose the download cache folder", p => p.Cache, (p, v) => p.Cache = v),
        ];
        Application = new ApplicationSettingsViewModel(gui, log, dialogs, runner, appUpdate, updateStatus, desktop, settings);
        Network = new NetworkSettingsViewModel(gui, log, dialogs);
        Reload();
    }

    public ApplicationSettingsViewModel Application { get; }

    public NetworkSettingsViewModel Network { get; }

    /// <summary>The saved profiles, as stored. The form edits <see cref="Editor"/>, a copy.</summary>
    public ObservableCollection<CliProfile> Profiles { get; } = [];

    public IReadOnlyList<FolderField> Folders { get; }

    [ObservableProperty]
    public partial CliProfile? SelectedProfile { get; set; }

    /// <summary>
    /// A copy of <see cref="_stored"/> that the form binds to. While the unsaved-changes question
    /// is open the list already shows the next profile, so the copy keeps its own original.
    /// </summary>
    [ObservableProperty]
    public partial CliProfile? Editor { get; private set; }

    private CliProfile? _stored;

    [ObservableProperty]
    public partial bool IsDirty { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreateFirstProfile))]
    public partial bool HasProfiles { get; private set; }

    /// <summary>
    /// The zero-profile state. Not while settings.json is unreadable: its profiles exist but
    /// can't be shown, and a new one couldn't be saved.
    /// </summary>
    public bool CanCreateFirstProfile => !HasProfiles && !IsReadOnly;

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    [ObservableProperty]
    public partial string? Mo2ProfileError { get; private set; }

    [ObservableProperty]
    public partial bool SourcesCustomized { get; private set; }

    /// <summary>Why Save is off while there are changes, e.g. a folder that isn't a full path.</summary>
    [ObservableProperty]
    public partial string? SaveBlockedReason { get; private set; }

    [ObservableProperty]
    public partial SettingsProblem? Problem { get; private set; }

    [ObservableProperty]
    public partial bool IsWorking { get; private set; }

    [ObservableProperty]
    public partial bool IsActivating { get; private set; }

    [ObservableProperty]
    public partial string? ActivatingText { get; private set; }

    public bool IsReadOnly => _settings.IsReadOnly;


    public bool IsSelectedActive => _stored?.Active == true;

    public bool CanMakeActive => _stored is { Active: false } && !IsWorking;

    /// <summary>Asks the view to scroll a card into view.</summary>
    public event Action<string>? SectionRequested;

    /// <summary>The section asked for before the view was shown; the view takes it once loaded.</summary>
    public string? TakePendingSection()
    {
        var section = _pendingSection;
        _pendingSection = null;
        return section;
    }

    public Task OnNavigatedToAsync(string? section)
    {
        Reload();
        Application.Refresh();
        Network.Refresh();
        _pendingSection = section ?? ProfilesSection;
        SectionRequested?.Invoke(_pendingSection);
        return Task.CompletedTask;
    }

    public async Task<bool> ConfirmLeaveAsync()
    {
        if (!IsDirty)
        {
            return true;
        }
        switch (await AskAboutChangesAsync())
        {
            case UnsavedChoice.Save:
                return await SaveEditorAsync();
            case UnsavedChoice.Discard:
                Revert();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Re-reads the profile list. A one-click install can create the first profile while
    /// another page shows, and the CLI may have changed settings.json. Unsaved edits to a
    /// profile that still exists are kept.
    /// </summary>
    public void Reload()
    {
        var keepEdits = IsDirty && _stored is { } edited && _settings.Settings.Profiles.Contains(edited);
        var previous = keepEdits ? _stored : SelectedProfile;
        _switching = true;
        try
        {
            Profiles.Clear();
            foreach (var p in _settings.Settings.Profiles)
            {
                Profiles.Add(p);
            }
            SelectedProfile = previous is not null && Profiles.Contains(previous)
                ? previous
                : _settings.ActiveProfile ?? Profiles.FirstOrDefault();
        }
        finally
        {
            _switching = false;
        }
        HasProfiles = Profiles.Count > 0;
        if (!keepEdits)
        {
            LoadEditor(SelectedProfile);
        }
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(CanCreateFirstProfile));
    }

    partial void OnSelectedProfileChanged(CliProfile? value)
    {
        if (_switching || value is null || ReferenceEquals(_stored, value))
        {
            return;
        }
        if (!IsDirty || _stored is null)
        {
            LoadEditor(value);
            return;
        }
        _ = SwitchWithChangesAsync(_stored, value);
    }

    private async Task SwitchWithChangesAsync(CliProfile from, CliProfile to)
    {
        var choice = await AskAboutChangesAsync();
        if (choice == UnsavedChoice.Save && !await SaveEditorAsync(from))
        {
            choice = UnsavedChoice.Cancel;
        }
        if (choice == UnsavedChoice.Cancel)
        {
            // Posted so the list has finished its own selection change before it's undone.
            Dispatcher.UIThread.Post(() => Select(from));
            return;
        }
        LoadEditor(to);
    }

    private void Select(CliProfile? profile)
    {
        _switching = true;
        try
        {
            SelectedProfile = profile;
        }
        finally
        {
            _switching = false;
        }
    }

    private void LoadEditor(CliProfile? stored)
    {
        if (Editor is not null)
        {
            Editor.PropertyChanged -= OnEditorChanged;
        }
        _stored = stored;
        Editor = stored?.Clone();
        OnPropertyChanged(nameof(IsSelectedActive));
        OnPropertyChanged(nameof(CanMakeActive));
        if (Editor is not null)
        {
            Editor.PropertyChanged += OnEditorChanged;
        }
        Problem = null;
        foreach (var folder in Folders)
        {
            folder.Load(Editor);
        }
        UpdateEditorState();
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e) => UpdateEditorState();

    private void UpdateEditorState()
    {
        if (Editor is not { } editor || _stored is not { } stored)
        {
            IsDirty = false;
            NameError = null;
            Mo2ProfileError = null;
            SaveBlockedReason = null;
            SourcesCustomized = false;
            SaveCommand.NotifyCanExecuteChanged();
            return;
        }
        IsDirty = !SameValues(editor, stored);
        NameError = CheckName(editor.ProfileName, stored, _settings.Settings.Profiles);
        Mo2ProfileError = CliProfile.IsValidMo2ProfileName(editor.Mo2Profile)
            ? null
            : "Use a folder name without slashes, like G.A.M.M.A.";
        foreach (var folder in Folders)
        {
            folder.Refresh();
        }
        SourcesCustomized = !SameSources(editor, Defaults);
        SaveBlockedReason = !IsDirty ? null
            : IsReadOnly ? "Settings can't be saved until settings.json can be read."
            : NameError is not null || Mo2ProfileError is not null || Folders.Any(f => f.Error is not null)
                ? "Fix the marked fields to save."
            : null;
        SaveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Compares every saved field, including keys this version doesn't know.</summary>
    internal static bool SameValues(CliProfile a, CliProfile b) =>
        JsonSerializer.Serialize(a, CliSettingsCtx.Default.CliProfile)
        == JsonSerializer.Serialize(b, CliSettingsCtx.Default.CliProfile);

    internal static string? CheckName(string? name, CliProfile stored, IEnumerable<CliProfile> profiles)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Give the profile a name.";
        }
        var trimmed = name.Trim();
        return profiles.Any(p => !ReferenceEquals(p, stored) && p.ProfileName == trimmed)
            ? $"Another profile is already called {trimmed}."
            : null;
    }

    private static bool SameSources(CliProfile a, CliProfile b) =>
        a.ModPackMakerUrl == b.ModPackMakerUrl
        && a.ModListUrl == b.ModListUrl
        && a.GammaSetupRepoUrl == b.GammaSetupRepoUrl
        && a.GammaSetupRepoBranch == b.GammaSetupRepoBranch
        && a.StalkerGammaRepoUrl == b.StalkerGammaRepoUrl
        && a.StalkerGammaRepoBranch == b.StalkerGammaRepoBranch
        && a.GammaLargeFilesRepoUrl == b.GammaLargeFilesRepoUrl
        && a.GammaLargeFilesRepoBranch == b.GammaLargeFilesRepoBranch
        && a.TeivazAnomalyGunslingerRepoUrl == b.TeivazAnomalyGunslingerRepoUrl
        && a.TeivazAnomalyGunslingerRepoBranch == b.TeivazAnomalyGunslingerRepoBranch;

    private static readonly CliProfile Defaults = new();

    private bool CanSave() => IsDirty && SaveBlockedReason is null && !IsWorking;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync() => await SaveEditorAsync();

    [RelayCommand]
    private void Revert()
    {
        if (_stored is { } stored && Editor is { } editor)
        {
            editor.CopyFrom(stored);
            foreach (var folder in Folders)
            {
                folder.Load(editor);
            }
            Problem = null;
            UpdateEditorState();
        }
    }

    [RelayCommand]
    private void UseDefaultSources()
    {
        if (Editor is not { } editor)
        {
            return;
        }
        editor.ModPackMakerUrl = Defaults.ModPackMakerUrl;
        editor.ModListUrl = Defaults.ModListUrl;
        editor.GammaSetupRepoUrl = Defaults.GammaSetupRepoUrl;
        editor.GammaSetupRepoBranch = Defaults.GammaSetupRepoBranch;
        editor.StalkerGammaRepoUrl = Defaults.StalkerGammaRepoUrl;
        editor.StalkerGammaRepoBranch = Defaults.StalkerGammaRepoBranch;
        editor.GammaLargeFilesRepoUrl = Defaults.GammaLargeFilesRepoUrl;
        editor.GammaLargeFilesRepoBranch = Defaults.GammaLargeFilesRepoBranch;
        editor.TeivazAnomalyGunslingerRepoUrl = Defaults.TeivazAnomalyGunslingerRepoUrl;
        editor.TeivazAnomalyGunslingerRepoBranch = Defaults.TeivazAnomalyGunslingerRepoBranch;
    }

    private Task<bool> SaveEditorAsync() =>
        _stored is { } stored ? SaveEditorAsync(stored) : Task.FromResult(false);

    private async Task<bool> SaveEditorAsync(CliProfile stored)
    {
        if (Editor is not { } editor || !CanSave())
        {
            return false;
        }
        editor.ProfileName = editor.ProfileName.Trim();
        var before = stored.Clone();
        _settings.ReplaceProfile(stored, editor);
        if (!await TrySaveSettingsAsync(() => _settings.ReplaceProfile(stored, before)))
        {
            return false;
        }
        _log.Append($"Saved profile {stored.ProfileName}");
        return true;
    }

    /// <summary>Saves settings.json; on failure runs <paramref name="undo"/> and shows why.</summary>
    private async Task<bool> TrySaveSettingsAsync(Action undo)
    {
        IsWorking = true;
        try
        {
            await _settings.SaveAsync();
            Problem = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SettingsReadOnlyException)
        {
            undo();
            Problem = DescribeSaveError(e, _settings.SettingsPath);
            _log.Append($"Could not save settings: {e.Message}");
            return false;
        }
        finally
        {
            IsWorking = false;
            UpdateEditorState();
        }
    }

    internal static SettingsProblem DescribeSaveError(Exception e, string settingsPath)
    {
        const string title = "Could not save settings";
        var configDir = ConfigDirText(settingsPath);
        return e switch
        {
            SettingsReadOnlyException => new SettingsProblem(
                title,
                $"{Strings.SettingsReadOnly} If the folder belongs to root, this makes it yours again:",
                ChownCommand(configDir)
            ),
            UnauthorizedAccessException => new SettingsProblem(
                title,
                $"The app isn't allowed to write to {configDir}. If the folder belongs to root, this makes it yours again, then press Save:",
                ChownCommand(configDir)
            ),
            IOException io when io.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase) =>
                new SettingsProblem(title, $"The disk that holds {configDir} is full. Free up some space, then press Save again."),
            _ => new SettingsProblem(title, $"{Sentence(e.Message)} Press Save to try again."),
        };
    }

    private static string ConfigDirText(string settingsPath) =>
        DisplayPath.Tilde(Path.GetDirectoryName(settingsPath) ?? settingsPath);

    private static string ChownCommand(string configDir) => $"sudo chown -R \"$USER\": {configDir}";

    private static string Sentence(string message)
    {
        var text = message.Trim();
        return text.EndsWith('.') ? text : text + ".";
    }

    [RelayCommand]
    private async Task NewProfileAsync()
    {
        if (IsDirty && !await ConfirmLeaveAsync())
        {
            return;
        }
        var root = NextInstallRoot(SettingsService.DefaultInstallRoot, _settings.Settings.Profiles);
        var profile = _settings.CreateDefaultProfile(root, makeActive: false);
        if (!await TrySaveSettingsAsync(() => _settings.Settings.Profiles.Remove(profile)))
        {
            return;
        }
        _log.Append($"Created profile {profile.ProfileName}");
        Profiles.Add(profile);
        Select(profile);
        HasProfiles = true;
        LoadEditor(profile);
    }

    /// <summary>
    /// ~/Games/GAMMA for the first profile, then ~/Games/GAMMA-2 and so on, so a new profile
    /// never shares folders with an existing one.
    /// </summary>
    internal static string NextInstallRoot(string baseRoot, IEnumerable<CliProfile> profiles)
    {
        var used = profiles.SelectMany(p => new[] { p.Anomaly, p.Gamma, p.Cache }).ToList();
        bool InUse(string root) =>
            used.Any(path =>
                string.Equals(path, root, StringComparison.Ordinal)
                || path.StartsWith(root + "/", StringComparison.Ordinal)
            );
        var candidate = baseRoot;
        for (var i = 2; InUse(candidate); i++)
        {
            candidate = $"{baseRoot}-{i}";
        }
        return candidate;
    }

    [RelayCommand]
    private async Task DeleteProfileAsync()
    {
        if (_stored is not { } doomed)
        {
            return;
        }
        var confirmed = await _dialogs.ConfirmAsync(
            $"Delete {doomed.ProfileName}?",
            "Only the profile is removed. Its Anomaly, GAMMA and cache folders stay on disk.",
            "Delete profile",
            danger: true
        );
        if (!confirmed)
        {
            return;
        }
        var index = _settings.Settings.Profiles.IndexOf(doomed);
        var wasActive = doomed.Active;
        _settings.Settings.Profiles.Remove(doomed);
        CliProfile? promoted = null;
        if (wasActive && _settings.Settings.Profiles.FirstOrDefault() is { } next)
        {
            promoted = next;
            _settings.SetActive(next);
        }
        var saved = await TrySaveSettingsAsync(() =>
        {
            _settings.Settings.Profiles.Insert(index, doomed);
            if (wasActive)
            {
                _settings.SetActive(doomed);
            }
        });
        if (!saved)
        {
            return;
        }
        _log.Append(
            promoted is null
                ? $"Deleted profile {doomed.ProfileName}"
                : $"Deleted profile {doomed.ProfileName}; {promoted.ProfileName} is now active"
        );
        // The copy belonged to the deleted profile, so there's nothing left to ask about.
        LoadEditor(null);
        Select(null);
        Reload();
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task MakeActiveAsync(CancellationToken ct)
    {
        if (_stored is not { } target)
        {
            return;
        }
        if (IsDirty)
        {
            var choice = await AskAboutChangesAsync();
            if (choice == UnsavedChoice.Cancel || (choice == UnsavedChoice.Save && !await SaveEditorAsync(target)))
            {
                return;
            }
            if (choice == UnsavedChoice.Discard)
            {
                Revert();
            }
        }
        var previous = _settings.ActiveProfile;
        IsActivating = true;
        IsWorking = true;
        ActivatingText = $"Selecting the MO2 profile {target.Mo2Profile}…";
        Problem = null;
        try
        {
            await _mo2Profiles.SetActiveProfileAsync(target, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or HttpRequestException or ArgumentException or OperationCanceledException)
        {
            Problem = DescribeActivateError(e, target);
            _log.Append($"Could not make {target.ProfileName} active: {e.Message}");
            return;
        }
        finally
        {
            IsActivating = false;
            IsWorking = false;
            ActivatingText = null;
        }
        _settings.SetActive(target);
        var saved = await TrySaveSettingsAsync(() =>
        {
            if (previous is not null)
            {
                _settings.SetActive(previous);
            }
        });
        if (saved)
        {
            _log.Append($"{target.ProfileName} is now the active profile");
        }
        // Only the stored Active flags changed; the copy follows so it doesn't look edited.
        if (Editor is { } editor)
        {
            editor.Active = target.Active;
        }
        OnPropertyChanged(nameof(IsSelectedActive));
        OnPropertyChanged(nameof(CanMakeActive));
    }

    internal static SettingsProblem DescribeActivateError(Exception e, CliProfile target)
    {
        var title = $"Could not make {target.ProfileName} active";
        return e switch
        {
            HttpRequestException or OperationCanceledException => new SettingsProblem(
                title,
                $"The MO2 profile {target.Mo2Profile} has no mod list yet, and the default one couldn't be downloaded. Check your connection and try again."
            ),
            DirectoryNotFoundException => new SettingsProblem(
                title,
                "GAMMA's Mod Organizer has no profiles folder. Repair GAMMA from the Install page, then try again."
            ),
            UnauthorizedAccessException => new SettingsProblem(
                title,
                $"The app isn't allowed to change Mod Organizer's files in {DisplayPath.Tilde(target.Gamma)}. Make sure that folder belongs to you."
            ),
            _ => new SettingsProblem(title, Sentence(e.Message)),
        };
    }

    partial void OnIsWorkingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanMakeActive));
        SaveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private Task CopyFixCommandAsync() => _dialogs.CopyTextAsync(Problem?.Command ?? "");

    [RelayCommand]
    private void DismissProblem() => Problem = null;

    private enum UnsavedChoice
    {
        Save,
        Discard,
        Cancel,
    }

    private async Task<UnsavedChoice> AskAboutChangesAsync()
    {
        var name = _stored?.ProfileName ?? "this profile";
        var canSave = CanSave();
        string[] buttons = canSave ? ["Save", "Discard", "Cancel"] : ["Discard", "Cancel"];
        var answer = await _dialogs.ChooseAsync(
            "Save your changes?",
            canSave
                ? $"You changed {name} without saving."
                : $"You changed {name}, but the changes can't be saved yet. {SaveBlockedReason}",
            buttons,
            defaultIndex: 0
        );
        return answer is { } i && i >= 0 && i < buttons.Length
            ? buttons[i] switch
            {
                "Save" => UnsavedChoice.Save,
                "Discard" => UnsavedChoice.Discard,
                _ => UnsavedChoice.Cancel,
            }
            : UnsavedChoice.Cancel;
    }

    internal async Task BrowseAsync(FolderField field)
    {
        if (Editor is null)
        {
            return;
        }
        var start = Path.IsPathRooted(field.Text) ? field.Text : SettingsService.DefaultInstallRoot;
        if (await _dialogs.PickFolderAsync(field.PickerTitle, start) is { } picked)
        {
            field.Text = picked;
        }
    }

    internal void Reveal(FolderField field)
    {
        var (ok, message) = _dialogs.Reveal(field.Text);
        Problem = ok ? null : new SettingsProblem("Could not open the folder", message);
    }

    internal string? FreeSpaceCaption(string path, bool exists)
    {
        var free = _disk.GetFreeBytes(path);
        if (free is null)
        {
            return exists ? null : "Created when you install";
        }
        var mount = _disk.GetMount(path)?.MountPoint;
        var space = mount is null
            ? $"{DiskInfoService.FormatBytes(free.Value)} free"
            : $"{DiskInfoService.FormatBytes(free.Value)} free on {DisplayPath.Tilde(mount)}";
        return exists ? space : $"Created when you install · {space}";
    }

    internal void OnFolderEdited() => UpdateEditorState();

    private readonly SettingsService _settings;
    private readonly Mo2ProfileService _mo2Profiles;
    private readonly DiskInfoService _disk;
    private readonly LogService _log;
    private readonly IDialogService _dialogs;
    private bool _switching;
    private string? _pendingSection;
}

/// <summary>One folder row of the profile form: the path, its checks and free space, and its buttons.</summary>
public sealed partial class FolderField : ObservableObject
{
    internal FolderField(
        SettingsViewModel owner,
        string label,
        string pickerTitle,
        Func<CliProfile, string> get,
        Action<CliProfile, string> set
    )
    {
        _owner = owner;
        _get = get;
        _set = set;
        Label = label;
        PickerTitle = pickerTitle;
    }

    public string Label { get; }

    public string PickerTitle { get; }

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    public partial string? Caption { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RevealCommand))]
    public partial bool Exists { get; private set; }

    internal void Load(CliProfile? editor)
    {
        _editor = editor;
        _loading = true;
        try
        {
            Text = editor is null ? "" : _get(editor);
        }
        finally
        {
            _loading = false;
        }
        Refresh();
    }

    partial void OnTextChanged(string value)
    {
        if (_loading || _editor is null)
        {
            return;
        }
        _set(_editor, value);
        _owner.OnFolderEdited();
    }

    internal void Refresh()
    {
        var path = Text.Trim();
        Error = path.Length == 0 ? $"Choose a folder for {Label}."
            : !Path.IsPathRooted(path) ? "Use a full path that starts with /. A relative path installs wherever the app was started."
            : null;
        Exists = Error is null && Directory.Exists(path);
        Caption = Error is null ? _owner.FreeSpaceCaption(path, Exists) : null;
    }

    [RelayCommand]
    private Task BrowseAsync() => _owner.BrowseAsync(this);

    [RelayCommand(CanExecute = nameof(Exists))]
    private void Reveal() => _owner.Reveal(this);

    private readonly SettingsViewModel _owner;
    private readonly Func<CliProfile, string> _get;
    private readonly Action<CliProfile, string> _set;
    private CliProfile? _editor;
    private bool _loading;
}

public enum AppUpdateState
{
    NotChecked,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Failed,
}

/// <summary>The Application card: versions, app updates, notifications, diagnostics and the menu entry.</summary>
public sealed partial class ApplicationSettingsViewModel : ObservableObject
{
    internal ApplicationSettingsViewModel(
        GuiSettingsService gui,
        LogService log,
        IDialogService dialogs,
        OperationRunner runner,
        AppUpdateService appUpdate,
        UpdateStatusService updateStatus,
        DesktopIntegrationService desktop,
        SettingsService settings
    )
    {
        _gui = gui;
        _log = log;
        _dialogs = dialogs;
        _runner = runner;
        _appUpdate = appUpdate;
        _updateStatus = updateStatus;
        _desktop = desktop;
        _settings = settings;
        Refresh();
    }

    public string AppTitle { get; } = $"Stalker GAMMA GUI v{AppUpdateService.CurrentVersion}";

    public string EngineText { get; } = $"engine stalker-gamma-cli {EngineInfo.Version}";

    public string ConfigDirText { get; } = DisplayPath.Tilde(AppPaths.ConfigDir);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChecking), nameof(IsDownloading), nameof(CanUpdate), nameof(HasReleasePage), nameof(UpdateFailed))]
    public partial AppUpdateState UpdateState { get; private set; }

    [ObservableProperty]
    public partial string? UpdateText { get; private set; }

    [ObservableProperty]
    public partial double DownloadProgress { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate))]
    public partial bool CanSelfUpdate { get; private set; }

    public bool IsChecking => UpdateState == AppUpdateState.Checking;

    public bool IsDownloading => UpdateState == AppUpdateState.Downloading;

    public bool UpdateFailed => UpdateState == AppUpdateState.Failed;

    public bool CanUpdate => UpdateState == AppUpdateState.Available && CanSelfUpdate;

    public bool HasReleasePage => UpdateState == AppUpdateState.Available;

    public bool CheckUpdatesOnStartup
    {
        get => _gui.Current.CheckUpdatesOnStartup;
        set => SetGuiFlag(_gui.Current.CheckUpdatesOnStartup, value, v => _gui.Current.CheckUpdatesOnStartup = v);
    }

    public bool NotifyOnFinish
    {
        get => _gui.Current.NotifyOnFinish;
        set => SetGuiFlag(_gui.Current.NotifyOnFinish, value, v => _gui.Current.NotifyOnFinish = v);
    }

    /// <summary>What the last tool button on this card did, or why it couldn't.</summary>
    [ObservableProperty]
    public partial string? ActionText { get; private set; }

    [ObservableProperty]
    public partial bool ActionFailed { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ShowsDesktopEntry),
        nameof(DesktopText),
        nameof(DesktopInstalled),
        nameof(DesktopNeedsAdding),
        nameof(DesktopAddText)
    )]
    public partial DesktopEntryState DesktopState { get; private set; }

    public bool ShowsDesktopEntry => DesktopState != DesktopEntryState.Unavailable;

    public bool DesktopInstalled => DesktopState is DesktopEntryState.Installed or DesktopEntryState.Outdated;

    public bool DesktopNeedsAdding => DesktopState is DesktopEntryState.NotInstalled or DesktopEntryState.Outdated;

    public string DesktopAddText =>
        DesktopState == DesktopEntryState.Outdated ? "Update menu entry" : "Add to application menu";

    public string DesktopText =>
        DesktopState switch
        {
            DesktopEntryState.Installed => "The app is in your application menu, under Games.",
            DesktopEntryState.Outdated => "The menu entry opens an AppImage that has moved. Update it to open this one.",
            _ => "Start the app from your desktop's menu instead of looking for the AppImage file.",
        };

    [ObservableProperty]
    public partial string? DesktopError { get; private set; }

    public void Refresh()
    {
        DesktopState = _desktop.State;
        if (UpdateState is AppUpdateState.Checking or AppUpdateState.Downloading or AppUpdateState.Failed)
        {
            return;
        }
        // A release the background check found (the shell's alert links here) can be installed
        // right away, without checking again.
        if (_updateStatus.AppUpdate is { } known)
        {
            if (known != _available)
            {
                ShowAvailable(known);
            }
        }
        else if (UpdateState == AppUpdateState.NotChecked)
        {
            UpdateText = _updateStatus.LastAppCheckUtc is { } last
                ? $"Up to date when last checked, {DateFormat.DateAndTime(last)}."
                : null;
        }
    }

    private void ShowAvailable(AppUpdateInfo release)
    {
        _available = release;
        CanSelfUpdate = release.AssetUrl is not null && AppUpdateService.InstalledAppImagePath is not null;
        UpdateState = AppUpdateState.Available;
        UpdateText = CanSelfUpdate ? $"Version {release.Version} is available."
            : AppUpdateService.InstalledAppImagePath is null
                ? $"Version {release.Version} is available. This copy isn't an AppImage, so update it the way you installed it."
            : $"Version {release.Version} is available. Download it from the release page.";
    }

    [RelayCommand]
    private async Task CheckForUpdateAsync()
    {
        UpdateState = AppUpdateState.Checking;
        UpdateText = "Checking GitHub for a newer version…";
        _available = null;
        CanSelfUpdate = false;
        try
        {
            var result = await _appUpdate.CheckAsync();
            var release = AppUpdateInfo.From(result);
            _updateStatus.ReportAppChecked(release);
            if (release is null)
            {
                UpdateState = AppUpdateState.UpToDate;
                UpdateText = $"You have the latest version, v{result.CurrentVersion}.";
                return;
            }
            ShowAvailable(release);
        }
        catch (Exception e)
            when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            UpdateState = AppUpdateState.Failed;
            UpdateText = e is HttpRequestException or TaskCanceledException
                ? "Could not reach GitHub. Check your connection and try again."
                : "GitHub's answer couldn't be read. Try again later.";
            _log.Append($"App update check failed: {e.Message}");
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task UpdateAndRestartAsync(CancellationToken ct)
    {
        if (_available is not { AssetUrl: { } assetUrl } release)
        {
            return;
        }
        if (_runner.IsBusy)
        {
            UpdateText = Strings.FinishRunningOperation;
            return;
        }
        UpdateState = AppUpdateState.Downloading;
        DownloadProgress = 0;
        UpdateText = $"Downloading v{release.Version}…";
        string updated;
        try
        {
            var progress = new Progress<double>(p =>
            {
                if (UpdateState == AppUpdateState.Downloading)
                {
                    DownloadProgress = p;
                    UpdateText = $"Downloading v{release.Version}… {p:P0}";
                }
            });
            updated = await _appUpdate.DownloadAndInstallAsync(assetUrl, release.AssetSha256, progress, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            UpdateState = AppUpdateState.Available;
            UpdateText = $"Update cancelled. Version {release.Version} is still available.";
            return;
        }
        catch (Exception e)
            when (e is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or TaskCanceledException)
        {
            UpdateState = AppUpdateState.Available;
            UpdateText = e switch
            {
                HttpRequestException or TaskCanceledException => "The download stopped. Check your connection and try again.",
                UnauthorizedAccessException =>
                    "The app isn't allowed to replace its AppImage. Move it to a folder you own, like ~/Applications, and try again.",
                InvalidOperationException =>
                    "The download didn't match the release's checksum, so it wasn't installed. Try again.",
                _ => $"Could not install the update: {e.Message}",
            };
            _log.Append($"App update failed: {e.Message}");
            return;
        }
        // An install may have started during the download; closing now would stop it.
        if (_runner.IsBusy)
        {
            _available = null;
            UpdateState = AppUpdateState.UpToDate;
            UpdateText = $"v{release.Version} is installed. Restart the app once the running task finishes.";
            _log.Append($"App updated to v{release.Version}; it starts next time");
            return;
        }
        _log.Append($"App updated to v{release.Version}, restarting");
        UpdateText = "Restarting…";
        AppRestart.Into(updated);
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        if ((_available?.ReleaseUrl ?? _updateStatus.AppUpdate?.ReleaseUrl) is { } url)
        {
            Report(_dialogs.OpenUrl(url), null);
        }
    }

    [RelayCommand]
    private void OpenConfigFolder() => Report(_dialogs.Reveal(AppPaths.ConfigDir), null);

    [RelayCommand]
    private void OpenLog() =>
        Report(
            _log.LogFilePath is { } path ? _dialogs.Reveal(path) : (false, "This session isn't writing a log file."),
            null
        );

    [RelayCommand]
    private async Task CopyDiagnosticsAsync()
    {
        var gui = _gui.Current;
        var text = DiagnosticsReport.Build(
            new DiagnosticsInput(
                AppUpdateService.CurrentVersion,
                DiagnosticsReport.ReadOsName(),
                AppPaths.ConfigDir,
                AppPaths.SettingsPath,
                AppPaths.GuiSettingsPath,
                _log.LogFilePath,
                _desktop.AppImagePath,
                _settings.ActiveProfile,
                !string.IsNullOrWhiteSpace(gui.StalkerGammaServerUrl),
                !string.IsNullOrWhiteSpace(gui.ModDbCookie),
                await DiagnosticsReport.ReadLogTailAsync(_log.LogFilePath),
                DiagnosticsReport.SecretsOf(gui.ModDbCookie, gui.StalkerGammaServerUrl)
            ),
            DisplayPath.Home
        );
        Report(
            await _dialogs.CopyTextAsync(text) ? (true, "") : (false, "There's no clipboard to copy to."),
            "Copied. Paste it into your bug report."
        );
    }

    [RelayCommand]
    private Task AddToMenuAsync() => ChangeDesktopEntryAsync(_desktop.InstallAsync);

    [RelayCommand]
    private Task RemoveFromMenuAsync() => ChangeDesktopEntryAsync(_desktop.RemoveAsync);

    private async Task ChangeDesktopEntryAsync(Func<CancellationToken, Task> change)
    {
        DesktopError = null;
        try
        {
            await change(CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            DesktopError = $"Could not change the menu entry: {Sentence(e.Message)}";
            _log.Append($"Could not change the application menu entry: {e.Message}");
        }
        DesktopState = _desktop.State;
    }

    private static string Sentence(string message)
    {
        var text = message.Trim();
        return text.EndsWith('.') ? text : text + ".";
    }

    private void Report((bool Ok, string Message) result, string? success)
    {
        ActionFailed = !result.Ok;
        ActionText = result.Ok ? success : result.Message;
    }

    private void SetGuiFlag(bool current, bool value, Action<bool> set, [CallerMemberName] string? name = null)
    {
        if (current == value)
        {
            return;
        }
        set(value);
        OnPropertyChanged(name);
        _ = SaveGuiAsync(() =>
        {
            set(current);
            OnPropertyChanged(name);
        });
    }

    private async Task SaveGuiAsync(Action undo)
    {
        try
        {
            await _gui.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            undo();
            Report((false, $"Could not save the change: {e.Message}"), null);
            _log.Append($"Could not save gui-settings.json: {e.Message}");
        }
    }

    private readonly GuiSettingsService _gui;
    private readonly LogService _log;
    private readonly IDialogService _dialogs;
    private readonly OperationRunner _runner;
    private readonly AppUpdateService _appUpdate;
    private readonly UpdateStatusService _updateStatus;
    private readonly DesktopIntegrationService _desktop;
    private readonly SettingsService _settings;
    private AppUpdateInfo? _available;
}

/// <summary>
/// The Network card: the two ways past ModDB's Cloudflare check. Both live in gui-settings.json
/// and save on their own, so they work before any profile exists.
/// </summary>
public sealed partial class NetworkSettingsViewModel : ObservableObject
{
    public const string ModDbUrl = "https://www.moddb.com";

    internal NetworkSettingsViewModel(GuiSettingsService gui, LogService log, IDialogService dialogs)
        : this(gui, log, dialogs, Environment.GetEnvironmentVariable) { }

    internal NetworkSettingsViewModel(
        GuiSettingsService gui,
        LogService log,
        IDialogService dialogs,
        Func<string, string?> getEnv
    )
    {
        _gui = gui;
        _log = log;
        _dialogs = dialogs;
        _getEnv = getEnv;
        Refresh();
    }

    [ObservableProperty]
    public partial string ServerUrl { get; set; } = "";

    [ObservableProperty]
    public partial string? ServerError { get; private set; }

    [ObservableProperty]
    public partial string? ServerStatus { get; private set; }

    [ObservableProperty]
    public partial bool HasSavedServer { get; private set; }

    [ObservableProperty]
    public partial string Cookie { get; set; } = "";

    [ObservableProperty]
    public partial string UserAgent { get; set; } = "";

    [ObservableProperty]
    public partial bool RevealCookie { get; set; }

    [ObservableProperty]
    public partial string? ClearanceError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClearanceWarnings))]
    public partial IReadOnlyList<string> ClearanceWarnings { get; private set; } = [];

    public bool HasClearanceWarnings => ClearanceWarnings.Count > 0;

    [ObservableProperty]
    public partial string? ClearanceStatus { get; private set; }

    [ObservableProperty]
    public partial bool HasSavedClearance { get; private set; }

    /// <summary>Set when no clearance is saved here but the CLI's environment variables hold one.</summary>
    [ObservableProperty]
    public partial string? EnvironmentNote { get; private set; }

    [ObservableProperty]
    public partial string? LinkError { get; private set; }

    public void Refresh()
    {
        var gui = _gui.Current;
        _loading = true;
        try
        {
            ServerUrl = gui.StalkerGammaServerUrl ?? "";
            Cookie = gui.ModDbCookie ?? "";
            UserAgent = gui.ModDbUserAgent ?? "";
        }
        finally
        {
            _loading = false;
        }
        ServerError = null;
        ClearanceError = null;
        ClearanceWarnings = [];
        UpdateState();
    }

    partial void OnServerUrlChanged(string value)
    {
        if (!_loading)
        {
            ServerError = null;
            UpdateState();
        }
    }

    partial void OnCookieChanged(string value) => OnClearanceEdited();

    partial void OnUserAgentChanged(string value) => OnClearanceEdited();

    private void OnClearanceEdited()
    {
        if (!_loading)
        {
            ClearanceError = null;
            ClearanceWarnings = [];
            UpdateState();
        }
    }

    private void UpdateState()
    {
        var gui = _gui.Current;
        HasSavedServer = !string.IsNullOrWhiteSpace(gui.StalkerGammaServerUrl);
        HasSavedClearance =
            !string.IsNullOrWhiteSpace(gui.ModDbCookie) && !string.IsNullOrWhiteSpace(gui.ModDbUserAgent);
        _serverChanged = Normalize(ServerUrl) != Normalize(gui.StalkerGammaServerUrl);
        _clearanceChanged =
            Normalize(Cookie) != Normalize(gui.ModDbCookie) || Normalize(UserAgent) != Normalize(gui.ModDbUserAgent);
        ServerStatus = HasSavedServer && !_serverChanged ? "Saved. ModDB downloads go through this server." : null;
        ClearanceStatus = !HasSavedClearance || _clearanceChanged ? null
            : HasSavedServer ? "Saved, but not used while the workaround server above is set."
            : "Saved. ModDB downloads use your browser's clearance.";
        EnvironmentNote =
            !HasSavedClearance
            && !string.IsNullOrWhiteSpace(_getEnv(SettingsService.CookieEnvVar))
            && !string.IsNullOrWhiteSpace(_getEnv(SettingsService.UserAgentEnvVar))
                ? $"Using the clearance from {SettingsService.CookieEnvVar} and {SettingsService.UserAgentEnvVar}."
                : null;
        SaveServerCommand.NotifyCanExecuteChanged();
        ClearServerCommand.NotifyCanExecuteChanged();
        SaveClearanceCommand.NotifyCanExecuteChanged();
        ForgetClearanceCommand.NotifyCanExecuteChanged();
    }

    private static string Normalize(string? value) => value?.Trim() ?? "";

    private bool CanSaveServer() => _serverChanged;

    private bool CanClearServer() => HasSavedServer || ServerUrl.Length > 0;

    [RelayCommand(CanExecute = nameof(CanSaveServer))]
    private async Task SaveServerAsync()
    {
        var url = Normalize(ServerUrl);
        if (BrowserClearance.CheckServerUrl(url, HasSavedClearance) is { } error)
        {
            ServerError = error;
            return;
        }
        await SetServerAsync(url.Length == 0 ? null : url);
    }

    [RelayCommand(CanExecute = nameof(CanClearServer))]
    private async Task ClearServerAsync()
    {
        _loading = true;
        ServerUrl = "";
        _loading = false;
        ServerError = null;
        await SetServerAsync(null);
    }

    private async Task SetServerAsync(string? url)
    {
        var gui = _gui.Current;
        var before = gui.StalkerGammaServerUrl;
        if (before == url)
        {
            UpdateState();
            return;
        }
        gui.StalkerGammaServerUrl = url;
        if (await TrySaveAsync(() => gui.StalkerGammaServerUrl = before, e => ServerError = e))
        {
            _log.Append(url is null ? "Cleared the Cloudflare workaround server" : $"ModDB downloads now go through {url}");
        }
        UpdateState();
    }

    private bool CanSaveClearance() => _clearanceChanged;

    private bool CanForgetClearance() => HasSavedClearance || Cookie.Length > 0 || UserAgent.Length > 0;

    [RelayCommand(CanExecute = nameof(CanSaveClearance))]
    private async Task SaveClearanceAsync()
    {
        var check = BrowserClearance.Check(Cookie, UserAgent, _gui.Current.StalkerGammaServerUrl);
        if (!check.IsValid)
        {
            ClearanceError = check.Error;
            ClearanceWarnings = [];
            return;
        }
        var gui = _gui.Current;
        var (cookieBefore, agentBefore) = (gui.ModDbCookie, gui.ModDbUserAgent);
        gui.ModDbCookie = Normalize(Cookie);
        gui.ModDbUserAgent = Normalize(UserAgent);
        var saved = await TrySaveAsync(
            () => (gui.ModDbCookie, gui.ModDbUserAgent) = (cookieBefore, agentBefore),
            e => ClearanceError = e
        );
        if (saved)
        {
            ClearanceWarnings = check.Warnings;
            RevealCookie = false;
            // Never the cookie itself: it lets anyone past Cloudflare as the player.
            _log.Append("Saved the ModDB browser clearance");
        }
        UpdateState();
    }

    [RelayCommand(CanExecute = nameof(CanForgetClearance))]
    private async Task ForgetClearanceAsync()
    {
        var gui = _gui.Current;
        var (cookieBefore, agentBefore) = (gui.ModDbCookie, gui.ModDbUserAgent);
        gui.ModDbCookie = null;
        gui.ModDbUserAgent = null;
        var saved = await TrySaveAsync(
            () => (gui.ModDbCookie, gui.ModDbUserAgent) = (cookieBefore, agentBefore),
            e => ClearanceError = e
        );
        if (saved)
        {
            _loading = true;
            Cookie = "";
            UserAgent = "";
            _loading = false;
            ClearanceError = null;
            ClearanceWarnings = [];
            RevealCookie = false;
            _log.Append("Forgot the ModDB browser clearance");
        }
        UpdateState();
    }

    [RelayCommand]
    private void OpenModDb() => OpenLink(ModDbUrl);

    [RelayCommand]
    private void OpenWiki() => OpenLink(CloudflareChallenge.WikiUrl);

    private void OpenLink(string url)
    {
        var (ok, message) = _dialogs.OpenUrl(url);
        LinkError = ok ? null : message;
    }

    private async Task<bool> TrySaveAsync(Action undo, Action<string> showError)
    {
        try
        {
            await _gui.SaveAsync();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            undo();
            showError($"Could not save {DisplayPath.Tilde(_gui.FilePath)}: {e.Message}");
            _log.Append($"Could not save gui-settings.json: {e.Message}");
            return false;
        }
    }

    private readonly GuiSettingsService _gui;
    private readonly LogService _log;
    private readonly IDialogService _dialogs;
    private readonly Func<string, string?> _getEnv;
    private bool _serverChanged;
    private bool _clearanceChanged;
    private bool _loading;
}
