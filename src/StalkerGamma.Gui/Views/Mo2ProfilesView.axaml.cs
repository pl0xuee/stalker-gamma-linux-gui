using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Views;

public partial class Mo2ProfilesView : UserControl
{
    public Mo2ProfilesView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelChanged;
        }
        _vm = DataContext as Mo2ProfilesViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelChanged;
        }
        base.OnDataContextChanged(e);
    }

    /// <summary>Opening the "new profile" row puts the cursor in its name box, name selected.</summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Mo2ProfilesViewModel.IsDuplicating) && _vm is { IsDuplicating: true })
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    NewNameBox.Focus();
                    NewNameBox.SelectAll();
                },
                DispatcherPriority.Loaded
            );
        }
    }

    private Mo2ProfilesViewModel? _vm;
}
