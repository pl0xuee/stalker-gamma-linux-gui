using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.SectionRequested -= OnSectionRequested;
        }
        _viewModel = DataContext as SettingsViewModel;
        if (_viewModel is not null)
        {
            _viewModel.SectionRequested += OnSectionRequested;
        }
        base.OnDataContextChanged(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_viewModel?.TakePendingSection() is { } section)
        {
            ScrollToSoon(section);
        }
    }

    private void OnSectionRequested(string section)
    {
        if (TopLevel.GetTopLevel(this) is not null)
        {
            _viewModel?.TakePendingSection();
            ScrollToSoon(section);
        }
    }

    // After layout, so the cards have their final positions.
    private void ScrollToSoon(string section) =>
        Dispatcher.UIThread.Post(() => ScrollTo(section), DispatcherPriority.Loaded);

    private void ScrollTo(string section)
    {
        Control? card = section switch
        {
            SettingsViewModel.ApplicationSection => ApplicationCard,
            SettingsViewModel.NetworkSection => NetworkCard,
            _ => null,
        };
        var top = card?.TranslatePoint(new Point(0, 0), Cards)?.Y ?? 0;
        Scroller.Offset = new Vector(0, top);
    }

    private SettingsViewModel? _viewModel;
}
