using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;

namespace StalkerGamma.Gui.Services;

public sealed class AvaloniaDialogService(LogService log) : IDialogService
{
    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText,
        bool danger = false,
        string cancelText = "Cancel"
    )
    {
        if (PathPicker.MainWindow() is not { } owner)
        {
            return false;
        }
        var picked = await ConfirmDialog.ShowAsync(
            owner,
            title,
            message,
            [new DialogButton(cancelText), new DialogButton(confirmText, danger ? "danger" : "accent")],
            // Enter shouldn't delete anything.
            defaultIndex: danger ? 0 : 1
        );
        return picked == 1;
    }

    public async Task<bool?> ConfirmWithOptionAsync(
        string title,
        string message,
        string confirmText,
        string optionText,
        string? optionHint = null,
        bool danger = false
    )
    {
        if (PathPicker.MainWindow() is not { } owner)
        {
            return null;
        }
        var label = new TextBlock { Text = optionText, TextWrapping = TextWrapping.Wrap };
        label.Classes.Add("small");
        var text = new StackPanel { Spacing = 1, Children = { label } };
        if (!string.IsNullOrEmpty(optionHint))
        {
            var hint = new TextBlock { Text = optionHint, TextWrapping = TextWrapping.Wrap };
            hint.Classes.AddRange(["caption", "muted"]);
            text.Children.Add(hint);
        }
        var option = new CheckBox { Content = text };
        var picked = await ConfirmDialog.ShowAsync(
            owner,
            title,
            message,
            [new DialogButton("Cancel"), new DialogButton(confirmText, danger ? "danger" : "accent")],
            defaultIndex: danger ? 0 : 1,
            option
        );
        return picked == 1 ? option.IsChecked == true : null;
    }

    public Task<int?> ChooseAsync(string title, string message, IReadOnlyList<string> buttons, int defaultIndex)
    {
        if (PathPicker.MainWindow() is not { } owner)
        {
            return Task.FromResult<int?>(null);
        }
        return ConfirmDialog.ShowAsync(
            owner,
            title,
            message,
            [.. buttons.Select((label, i) => new DialogButton(label, i == defaultIndex ? "accent" : null))],
            defaultIndex
        );
    }

    public Task<string?> PickFolderAsync(string title, string? startAt) =>
        PathPicker.PickFolderAsync(title, startAt);

    public Task<string?> PickFileAsync(string title, string? startAt, params string[] extensions) =>
        PathPicker.PickFileAsync(title, startAt, extensions);

    public Task<string?> PickSaveFileAsync(
        string title,
        string suggestedName,
        string? startAt,
        params string[] extensions
    ) => PathPicker.PickSaveFileAsync(title, suggestedName, startAt, extensions);

    public (bool Ok, string Message) Reveal(string? path) => PathPicker.Reveal(path);

    public (bool Ok, string Message) OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
        {
            return (false, $"Not a web address: {url}");
        }
        try
        {
            // Not waited on: xdg-open hands the address to the browser and the browser outlives it.
            var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            psi.ArgumentList.Add(uri.AbsoluteUri);
            using var process = Process.Start(psi);
            return (true, uri.AbsoluteUri);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.Append($"Could not open {uri.AbsoluteUri}: {e.Message}");
            return (false, $"Could not open a browser. The address is {uri.AbsoluteUri}");
        }
    }

    public async Task<bool> CopyTextAsync(string text)
    {
        if (PathPicker.MainWindow()?.Clipboard is not { } clipboard)
        {
            return false;
        }
        await clipboard.SetValueAsync(DataFormat.Text, text);
        return true;
    }
}
