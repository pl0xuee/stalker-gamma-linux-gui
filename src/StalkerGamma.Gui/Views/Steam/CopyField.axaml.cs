using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace StalkerGamma.Gui.Views.Steam;

/// <summary>A value to paste somewhere else (a command, a path) in a mono well with a copy button.</summary>
public partial class CopyField : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<CopyField, string?>(
        nameof(Label)
    );

    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<CopyField, string?>(
        nameof(Value)
    );

    private static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(1.5);

    public CopyField()
    {
        InitializeComponent();
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(Value) || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }
        try
        {
            await clipboard.SetValueAsync(DataFormat.Text, Value);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            // No clipboard owner (a bare X session): leave the button as it was.
            return;
        }
        CopyIcon.Data = (Geometry)this.FindResource("Icon.Check")!;
        CopyIcon.Classes.Add("success");
        ToolTip.SetTip(CopyButton, "Copied");
        DispatcherTimer.RunOnce(
            () =>
            {
                CopyIcon.Data = (Geometry)this.FindResource("Icon.Copy")!;
                CopyIcon.Classes.Remove("success");
                ToolTip.SetTip(CopyButton, "Copy");
            },
            CopiedFor
        );
    }
}
