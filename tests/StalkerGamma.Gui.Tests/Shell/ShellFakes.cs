using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Shell;

/// <summary>Records what the shell asks and answers with <see cref="Answer"/>.</summary>
internal sealed class FakeDialogs : IDialogService
{
    public bool Answer { get; set; }

    public List<(string Title, string Message, string Confirm, bool Danger)> Confirms { get; } = [];

    public List<string> Copied { get; } = [];

    public List<string?> Revealed { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false, string cancelText = "Cancel")
    {
        Confirms.Add((title, message, confirmText, danger));
        return Task.FromResult(Answer);
    }

    public Task<bool?> ConfirmWithOptionAsync(
        string title,
        string message,
        string confirmText,
        string optionText,
        string? optionHint = null,
        bool danger = false
    )
    {
        Confirms.Add((title, message, confirmText, danger));
        return Task.FromResult<bool?>(Answer ? false : null);
    }

    public Task<int?> ChooseAsync(string title, string message, IReadOnlyList<string> buttons, int defaultIndex) =>
        Task.FromResult<int?>(null);

    public Task<string?> PickFolderAsync(string title, string? startAt) => Task.FromResult<string?>(null);

    public Task<string?> PickFileAsync(string title, string? startAt, params string[] extensions) =>
        Task.FromResult<string?>(null);

    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startAt, params string[] extensions) =>
        Task.FromResult<string?>(null);

    public (bool Ok, string Message) Reveal(string? path)
    {
        Revealed.Add(path);
        return (true, "");
    }

    public (bool Ok, string Message) OpenUrl(string url) => (true, "");

    public Task<bool> CopyTextAsync(string text)
    {
        Copied.Add(text);
        return Task.FromResult(true);
    }
}

/// <summary>A real runner, log and settings in a temp folder.</summary>
internal sealed class ShellHarness : IDisposable
{
    private sealed class ReadyUtilities : IUtilitiesReady
    {
        public (bool IsReady, string Reason) Check() => (true, "");
    }

    public ShellHarness()
    {
        Log = new LogService(_dir.Join("gui.log"));
        GuiSettings = new GuiSettingsService(Log, _dir.Join("gui-settings.json"));
        var settings = new SettingsService(new StalkerGammaSettings(), GuiSettings, Log, _dir.Join("settings.json"), _ => null);
        Runner = new OperationRunner(
            new ServiceCollection().BuildServiceProvider(),
            settings,
            Log,
            new ReadyUtilities(),
            new GammaProgress()
        );
    }

    public LogService Log { get; }

    public GuiSettingsService GuiSettings { get; }

    public OperationRunner Runner { get; }

    public FakeDialogs Dialogs { get; } = new();

    /// <summary>Starts a run that lasts until it's cancelled.</summary>
    public Task<OperationResult> StartEndlessRun(OperationKind kind, string name = "Install") =>
        Runner.RunAsync(name, (_, ct) => Task.Delay(Timeout.Infinite, ct), kind, usesEngine: false);

    public void Dispose() => _dir.Dispose();

    private readonly TempDir _dir = new();
}
