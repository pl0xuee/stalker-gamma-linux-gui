using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace StalkerGamma.Gui.Services;

/// <summary>One button in a <see cref="ConfirmDialog"/>.</summary>
/// <param name="Classes">Button style classes, e.g. "accent" or "danger".</param>
public sealed record DialogButton(string Label, string? Classes = null);

/// <summary>
/// Small modal dialog: a title, a message and a row of buttons on a raised card, with the window
/// dimmed behind it. It draws inside the main window rather than as a second window, so it looks
/// the same under every window manager (gamescope included) and keyboard focus can't miss it.
/// Used through <see cref="IDialogService"/>.
/// </summary>
public static class ConfirmDialog
{
    /// <summary>Name of the full-window panel in MainWindow that hosts dialogs.</summary>
    public const string LayerName = "DialogLayer";

    private static readonly TimeSpan FadeIn = TimeSpan.FromMilliseconds(120);

    /// <summary>
    /// Shows the dialog over <paramref name="owner"/> and returns the index of the button pressed,
    /// or null when it was dismissed. Escape and a click on the dimmed area dismiss it; Enter presses
    /// the focused button, which starts as <paramref name="defaultIndex"/>. <paramref name="extra"/>,
    /// such as a checkbox, goes between the message and the buttons.
    /// </summary>
    public static Task<int?> ShowAsync(
        Window owner,
        string title,
        string message,
        IReadOnlyList<DialogButton> buttons,
        int defaultIndex,
        Control? extra = null
    )
    {
        if (owner.FindControl<Panel>(LayerName) is not { } layer)
        {
            return Task.FromResult<int?>(null);
        }

        var done = new TaskCompletionSource<int?>();
        var previousFocus = owner.FocusManager?.GetFocusedElement();
        Grid? root = null;

        void Close(int? result)
        {
            if (done.Task.IsCompleted || root is null)
            {
                return;
            }
            layer.Children.Remove(root);
            layer.IsVisible = layer.Children.Count > 0;
            if (!layer.IsVisible && previousFocus is InputElement back && TopLevel.GetTopLevel(back) is not null)
            {
                back.Focus();
            }
            done.TrySetResult(result);
        }

        // Wraps so three long labels stay inside the card instead of running past its edge.
        var row = new WrapPanel
        {
            ItemSpacing = 8,
            LineSpacing = 8,
            ItemsAlignment = WrapPanelItemsAlignment.End,
        };
        for (var i = 0; i < buttons.Count; i++)
        {
            var index = i;
            var button = new Button { Content = buttons[i].Label };
            if (!string.IsNullOrEmpty(buttons[i].Classes))
            {
                button.Classes.AddRange(buttons[i].Classes!.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            }
            button.Click += (_, _) => Close(index);
            row.Children.Add(button);
        }

        var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
        heading.Classes.Add("title");
        var body = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        body.Classes.Add("body");

        var content = new StackPanel { Spacing = 16, Children = { heading, body } };
        if (extra is not null)
        {
            content.Children.Add(extra);
        }
        content.Children.Add(row);
        var card = new Border { Child = content };
        card.Classes.Add("dialog");
        // Tab stays inside the dialog; the page behind is not reachable until it closes.
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        AutomationProperties.SetName(card, title);

        var scrim = new Border();
        scrim.Classes.Add("scrim");
        scrim.PointerPressed += (_, e) =>
        {
            Close(null);
            e.Handled = true;
        };

        root = new Grid
        {
            Opacity = 0,
            Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = FadeIn }],
            Children = { scrim, card },
        };
        root.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close(null);
                e.Handled = true;
            }
            else if (e.Key is Key.Enter or Key.Return && !e.Handled)
            {
                Close(defaultIndex >= 0 && defaultIndex < buttons.Count ? defaultIndex : null);
                e.Handled = true;
            }
        };

        layer.Children.Add(root);
        layer.IsVisible = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                root.Opacity = 1;
                var target = defaultIndex >= 0 && defaultIndex < row.Children.Count ? row.Children[defaultIndex] : null;
                (target ?? row.Children[^1]).Focus(NavigationMethod.Tab);
            },
            DispatcherPriority.Loaded
        );
        return done.Task;
    }
}
