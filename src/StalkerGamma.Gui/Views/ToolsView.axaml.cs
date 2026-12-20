using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views;

public partial class ToolsView : UserControl
{
    public ToolsView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Subscribe(DataContext as ToolsViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Subscribe(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null)
        {
            Subscribe(DataContext as ToolsViewModel);
        }
    }

    private void Subscribe(ToolsViewModel? viewModel)
    {
        if (ReferenceEquals(viewModel, _viewModel))
        {
            return;
        }
        if (_viewModel is { } old)
        {
            old.SectionRequested -= OnSectionRequested;
            old.Context.DetailsRequested -= OnDetailsRequested;
            old.Context.PropertyChanged -= OnContextChanged;
        }
        _viewModel = viewModel;
        if (viewModel is not null)
        {
            viewModel.SectionRequested += OnSectionRequested;
            viewModel.Context.DetailsRequested += OnDetailsRequested;
            viewModel.Context.PropertyChanged += OnContextChanged;
        }
    }

    private void OnSectionRequested(string section)
    {
        if (CardFor(section) is { } card)
        {
            // After layout, so a card that was hidden behind the empty state has a size.
            Dispatcher.UIThread.Post(() => ScrollTo(card), DispatcherPriority.Loaded);
        }
    }

    private void OnDetailsRequested()
    {
        if (TopLevel.GetTopLevel(this)?.DataContext is MainViewModel shell)
        {
            shell.LogPaneOpen = true;
        }
    }

    /// <summary>
    /// Progress shows at the top of the page, so a tool started further down scrolls up to it,
    /// and back down to the tool's result when it finishes.
    /// </summary>
    private void OnContextChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ToolsContext.IsRunning) || _viewModel is not { } viewModel)
        {
            return;
        }
        if (viewModel.Context.IsRunning)
        {
            Dispatcher.UIThread.Post(() => Scroller.Offset = default, DispatcherPriority.Loaded);
        }
        else if (viewModel.Context.ActiveSection is { } section && CardFor(section) is { } card)
        {
            Dispatcher.UIThread.Post(() => ScrollTo(card, onlyIfHidden: true), DispatcherPriority.Loaded);
        }
    }

    /// <param name="onlyIfHidden">Leave the page where it is when the card's top is already on screen.</param>
    private void ScrollTo(Control card, bool onlyIfHidden = false)
    {
        if (card.TranslatePoint(default, Scroller.Content as Visual ?? Scroller) is not { } top)
        {
            return;
        }
        var visible = top.Y >= Scroller.Offset.Y && top.Y < Scroller.Offset.Y + Scroller.Viewport.Height - 120;
        if (!onlyIfHidden || !visible)
        {
            Scroller.Offset = new Vector(Scroller.Offset.X, Math.Max(0, top.Y - 16));
        }
    }

    private Control? CardFor(string section) =>
        section switch
        {
            ToolsViewModel.VerifySection => VerifyCard,
            ToolsViewModel.BackupsSection => BackupsCard,
            ToolsViewModel.DiskSection => DiskCard,
            ToolsViewModel.ArchiveSection => ArchiveCard,
            ToolsViewModel.FixesSection => FixesCard,
            _ => null,
        };

    private ToolsViewModel? _viewModel;
}
