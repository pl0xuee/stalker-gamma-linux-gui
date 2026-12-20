using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace StalkerGamma.Gui.Services;

/// <summary>One button in a <see cref="ConfirmDialog"/>.</summary>
/// <param name="Classes">Button style classes, e.g. "accent" or "danger".</param>
public sealed record DialogButton(string Label, string? Classes = null);

/// <summary>
/// Small modal dialog drawn with the Zone tokens: a title, a message and a row of buttons.
/// Used through <see cref="IDialogService"/>.
/// </summary>
public static class ConfirmDialog
{
    /// <summary>
    /// Shows the dialog over <paramref name="owner"/> and returns the index of the button pressed,
    /// or null when it was closed another way. Escape closes it; Enter presses
    /// <paramref name="defaultIndex"/>.
    /// </summary>
    public static async Task<int?> ShowAsync(
        Window owner,
        string title,
        string message,
        IReadOnlyList<DialogButton> buttons,
        int defaultIndex
    )
    {
        var dialog = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        if (owner.TryFindResource("Brush.Card", owner.ActualThemeVariant, out var card) && card is IBrush brush)
        {
            dialog.Background = brush;
        }

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        for (var i = 0; i < buttons.Count; i++)
        {
            var index = i;
            var button = new Button { Content = buttons[i].Label, IsDefault = i == defaultIndex };
            if (!string.IsNullOrEmpty(buttons[i].Classes))
            {
                button.Classes.AddRange(buttons[i].Classes!.Split(' ', System.StringSplitOptions.RemoveEmptyEntries));
            }
            button.Click += (_, _) => dialog.Close(index);
            row.Children.Add(button);
        }
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dialog.Close(null);
                e.Handled = true;
            }
        };

        var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
        heading.Classes.Add("title");
        var body = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        body.Classes.Add("body");
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 16,
            Children = { heading, body, row },
        };
        dialog.Opened += (_, _) =>
        {
            if (defaultIndex >= 0 && defaultIndex < row.Children.Count)
            {
                row.Children[defaultIndex].Focus();
            }
        };

        return await dialog.ShowDialog<int?>(owner);
    }
}
