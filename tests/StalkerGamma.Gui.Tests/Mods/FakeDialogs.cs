using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Mods;

/// <summary>Answers dialogs with canned replies and records what was asked.</summary>
internal sealed class FakeDialogs : IDialogService
{
    public bool ConfirmResult { get; set; } = true;

    public int? ChooseResult { get; set; }

    public List<string> Asked { get; } = [];

    public Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText,
        bool danger = false,
        string cancelText = "Cancel"
    )
    {
        Asked.Add(title);
        return Task.FromResult(ConfirmResult);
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
        Asked.Add(title);
        return Task.FromResult<bool?>(ConfirmResult ? false : null);
    }

    public Task<int?> ChooseAsync(string title, string message, IReadOnlyList<string> buttons, int defaultIndex)
    {
        Asked.Add(title);
        return Task.FromResult(ChooseResult);
    }

    public Task<string?> PickFolderAsync(string title, string? startAt) => Task.FromResult<string?>(null);

    public Task<string?> PickFileAsync(string title, string? startAt, params string[] extensions) =>
        Task.FromResult<string?>(null);

    public Task<string?> PickSaveFileAsync(
        string title,
        string suggestedName,
        string? startAt,
        params string[] extensions
    ) => Task.FromResult<string?>(null);

    public (bool Ok, string Message) Reveal(string? path) => (true, "");

    public (bool Ok, string Message) OpenUrl(string url) => (true, "");

    public Task<bool> CopyTextAsync(string text) => Task.FromResult(true);
}
