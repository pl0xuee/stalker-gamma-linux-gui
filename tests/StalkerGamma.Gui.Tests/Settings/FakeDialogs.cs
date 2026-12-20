using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Settings;

/// <summary>Answers dialogs from a script and records what the view model asked for.</summary>
internal sealed class FakeDialogs : IDialogService
{
    /// <summary>Button indexes to answer <see cref="ChooseAsync"/> with, in order; null closes it.</summary>
    public Queue<int?> Choices { get; } = new();

    public bool ConfirmAnswer { get; set; } = true;

    public List<string> Asked { get; } = [];

    public List<string> Opened { get; } = [];

    public List<string> Copied { get; } = [];

    public string? PickedFolder { get; set; }

    public bool HasClipboard { get; set; } = true;

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false, string cancelText = "Cancel")
    {
        Asked.Add($"{title} {message}");
        return Task.FromResult(ConfirmAnswer);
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
        Asked.Add($"{title} {message} [{optionText}]");
        return Task.FromResult<bool?>(ConfirmAnswer ? false : null);
    }

    public Task<int?> ChooseAsync(string title, string message, IReadOnlyList<string> buttons, int defaultIndex)
    {
        Asked.Add($"{title} {message} [{string.Join("|", buttons)}]");
        return Task.FromResult(Choices.Count > 0 ? Choices.Dequeue() : null);
    }

    public Task<string?> PickFolderAsync(string title, string? startAt) => Task.FromResult(PickedFolder);

    public Task<string?> PickFileAsync(string title, string? startAt, params string[] extensions) =>
        Task.FromResult<string?>(null);

    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startAt, params string[] extensions) =>
        Task.FromResult<string?>(null);

    public (bool Ok, string Message) Reveal(string? path)
    {
        Opened.Add(path ?? "");
        return Directory.Exists(path) || File.Exists(path) ? (true, "") : (false, $"{path} does not exist yet.");
    }

    public (bool Ok, string Message) OpenUrl(string url)
    {
        Opened.Add(url);
        return (true, "");
    }

    public Task<bool> CopyTextAsync(string text)
    {
        if (HasClipboard)
        {
            Copied.Add(text);
        }
        return Task.FromResult(HasClipboard);
    }
}
