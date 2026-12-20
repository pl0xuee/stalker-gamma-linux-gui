using System.Collections.Generic;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Dialogs, pickers, the clipboard and the desktop's file manager and browser, for view models.
/// Tests substitute a fake; the app uses <see cref="AvaloniaDialogService"/>.
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// Asks a yes/no question. True only when <paramref name="confirmText"/> is pressed. With
    /// <paramref name="danger"/>, the confirm button is styled as destructive.
    /// </summary>
    Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText,
        bool danger = false,
        string cancelText = "Cancel"
    );

    /// <summary>
    /// <see cref="ConfirmAsync"/> with a checkbox under the message for an extra choice, which
    /// starts unticked. Null when cancelled; otherwise whether the box was ticked.
    /// </summary>
    Task<bool?> ConfirmWithOptionAsync(
        string title,
        string message,
        string confirmText,
        string optionText,
        string? optionHint = null,
        bool danger = false
    );

    /// <summary>Index of the button pressed, or null when the dialog was closed without one.</summary>
    Task<int?> ChooseAsync(string title, string message, IReadOnlyList<string> buttons, int defaultIndex);

    Task<string?> PickFolderAsync(string title, string? startAt);

    Task<string?> PickFileAsync(string title, string? startAt, params string[] extensions);

    Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startAt, params string[] extensions);

    /// <summary>Opens a folder (or a file's folder) in the file manager; a reason when it can't.</summary>
    (bool Ok, string Message) Reveal(string? path);

    /// <summary>Opens a web page in the default browser; a reason when it can't.</summary>
    (bool Ok, string Message) OpenUrl(string url);

    /// <summary>False when there's no clipboard to copy to.</summary>
    Task<bool> CopyTextAsync(string text);
}
