using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.ViewModels;

public partial class SetupStep(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial string Status { get; set; } = "•";

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    public void Reset() => (Status, Detail) = ("•", "");

    public void Apply(StepState state, string detail) =>
        (Status, Detail) = (
            state switch
            {
                StepState.Running => "⏳",
                StepState.Ok => "✅",
                _ => "❌",
            },
            detail
        );
}

public partial class SteamSetupViewModel : ViewModelBase, IPageViewModel
{
    public ObservableCollection<SetupStep> Steps { get; } =
    [
        .. SteamIntegrationService.StepNames.Select(n => new SetupStep(n)),
    ];

    public ObservableCollection<CompatTool> CompatTools { get; } = [];

    [ObservableProperty]
    public partial CompatTool? SelectedTool { get; set; }

    [ObservableProperty]
    public partial string PreflightText { get; set; } =
        "Checking Steam, Proton, protontricks and the MO2 install…";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunSetup))]
    public partial bool PreflightOk { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunSetup))]
    public partial bool ConfirmRestart { get; set; }

    [ObservableProperty]
    public partial string AppName { get; set; } = Services.Steam.SteamIntegrationService.DefaultAppName;

    /// <summary>Bound by the view to grey out actions while an operation runs.</summary>
    public OperationRunner Runner => _runner;

    /// <summary>
    /// Requirements must pass and the restart must be acknowledged before the button lights up —
    /// clicking a permanently-enabled button only to be told "tick the box" is a dead end.
    /// </summary>
    public bool CanRunSetup => PreflightOk && ConfirmRestart && !_runner.IsBusy;

    public SteamSetupViewModel(
        SettingsService settings,
        OperationRunner runner,
        SteamPreflightService preflight,
        SteamIntegrationService steamIntegration
    )
    {
        _settings = settings;
        _runner = runner;
        _preflight = preflight;
        _steamIntegration = steamIntegration;
        // An install (or a failed one-click Steam phase) changes what the requirements check
        // would say, so re-check next time the page is shown instead of showing a stale result.
        runner.Completed += (_, _) => _preflightRan = false;
        runner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OperationRunner.IsBusy))
            {
                OnPropertyChanged(nameof(CanRunSetup));
            }
        };
    }

    public Task OnNavigatedToAsync(string? section) => EnsurePreflightAsync();

    /// <summary>Runs the requirement check the first time the page is shown, so it never opens blank.</summary>
    public async Task EnsurePreflightAsync()
    {
        if (_preflightRan || _runner.IsBusy)
        {
            return;
        }
        await PreflightAsync();
    }

    [RelayCommand]
    public async Task PreflightAsync()
    {
        _preflightRan = true;
        try
        {
            await RunPreflightAsync();
        }
        catch (Exception e)
        {
            PreflightOk = false;
            PreflightText = $"Preflight failed: {e.Message}";
        }
    }

    private async Task RunPreflightAsync()
    {
        var pf = await _preflight.CheckAsync(_settings.ActiveProfile, CancellationToken.None);
        _lastPreflight = pf;

        var previousTool = SelectedTool;
        CompatTools.Clear();
        foreach (var tool in pf.Tools)
        {
            CompatTools.Add(tool);
        }
        // A rescan must not silently override the user's explicit Proton choice.
        SelectedTool =
            CompatTools.FirstOrDefault(t => t.InternalName == previousTool?.InternalName)
            ?? CompatTools.FirstOrDefault();

        PreflightOk = pf.Ok;
        PreflightText = string.Join("\n", pf.Problems.Concat(pf.Infos));
        foreach (var step in Steps)
        {
            step.Reset();
        }
    }

    [RelayCommand]
    private async Task RunSetupAsync()
    {
        await PreflightAsync();
        if (!PreflightOk || _lastPreflight is not { Steam: not null } pf || SelectedTool is null)
        {
            return;
        }
        if (!ConfirmRestart)
        {
            PreflightText = "Tick the confirmation checkbox first — Steam will be closed and restarted.";
            return;
        }
        var ctx = _preflight.ToContext(pf, SelectedTool, AppName, _settings.ActiveProfile!);

        var result = await _runner.RunAsync(
            "Steam setup",
            (_, ct) =>
                _steamIntegration.RunAsync(
                    ctx,
                    (i, state, detail) => Dispatcher.UIThread.Post(() => Steps[i].Apply(state, detail)),
                    ct
                ),
            OperationKind.Steam,
            usesEngine: false
        );
        if (result.Outcome == OperationOutcome.Succeeded)
        {
            PreflightText =
                $"Done. '{AppName}' is in your Steam library with {ctx.Tool.DisplayName}. Launch it from Steam to start Mod Organizer 2.";
        }
    }

    private bool _preflightRan;
    private SteamPreflight? _lastPreflight;
    private readonly SettingsService _settings;
    private readonly OperationRunner _runner;
    private readonly SteamPreflightService _preflight;
    private readonly SteamIntegrationService _steamIntegration;
}
