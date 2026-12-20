using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views;

public partial class MainWindow : Window
{
    public static readonly IValueConverter AlertSeverityToCallout = new FuncValueConverter<AlertSeverity, CalloutSeverity>(
        severity =>
            severity switch
            {
                AlertSeverity.Danger => CalloutSeverity.Danger,
                AlertSeverity.Warning => CalloutSeverity.Warning,
                AlertSeverity.Success => CalloutSeverity.Success,
                _ => CalloutSeverity.Info,
            }
    );

    public MainWindow()
    {
        InitializeComponent();
        // Tail the log pane: without this it stays pinned to the first line while a 40GB
        // install scrolls thousands of entries past. Skipped when the pane is closed (nothing
        // to scroll) or when the user turned Follow off to read back through it.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm)
            {
                return;
            }
            vm.LogLines.CollectionChanged += (_, e) =>
            {
                if (
                    e.Action != NotifyCollectionChangedAction.Add
                    || !vm.LogPaneOpen
                    || !vm.FollowLog
                    || LogList.ItemCount == 0
                )
                {
                    return;
                }
                LogList.ScrollIntoView(LogList.ItemCount - 1);
            };
        };
    }
}