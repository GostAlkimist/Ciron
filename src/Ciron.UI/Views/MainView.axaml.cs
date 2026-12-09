using Avalonia;
using Avalonia.Controls;
using System.ComponentModel;
using Avalonia.Interactivity;
using Avalonia.Media;
using Ciron.UI.ViewModels;

namespace Ciron.UI.Views;

public partial class MainView : UserControl
{
    private TopLevel? _topLevel;

    private MainViewModel? _viewModel;

    public MainView()
    {
        InitializeComponent();
    }

    // Purely visual wiring: Ciron's text size and high contrast (RF-PER-04) are applied to the
    // bar and the panels only; the page surface is never scaled.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            ApplyLook(_viewModel);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is MainViewModel viewModel
            && (string.IsNullOrEmpty(e.PropertyName)
                || e.PropertyName is nameof(MainViewModel.InterfaceScale) or nameof(MainViewModel.HighContrast)))
        {
            ApplyLook(viewModel);
        }
    }

    private void ApplyLook(MainViewModel viewModel)
    {
        var scale = viewModel.InterfaceScale;
        var transform = Math.Abs(scale - 1.0) < 0.001 ? null : new ScaleTransform(scale, scale);
        ToolbarScale.LayoutTransform = transform;
        OverlayScale.LayoutTransform = transform;
        Classes.Set("highContrast", viewModel.HighContrast);
    }

    // Purely visual wiring: the Android back button/gesture goes back in the page (RF-NAV-02).
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null)
        {
            _topLevel.BackRequested += OnBackRequested;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is not null)
        {
            _topLevel.BackRequested -= OnBackRequested;
            _topLevel = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && viewModel.HandleBack())
        {
            e.Handled = true;
        }
    }
}
