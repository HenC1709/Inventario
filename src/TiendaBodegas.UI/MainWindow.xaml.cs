using System.ComponentModel;
using System.Windows;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI;

/// <summary>
/// Main application shell hosting sidebar navigation and the active section view.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    /// <summary>
    /// Initializes a new instance of <see cref="MainWindow"/> with its bound <see cref="MainViewModel"/>.
    /// </summary>
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        SourceInitialized += OnSourceInitialized;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    protected override void OnClosed(EventArgs e)
    {
        SourceInitialized -= OnSourceInitialized;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        DataContext = null;
        base.OnClosed(e);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ThemeService.ApplyWindowTitleBarTheme(this, _viewModel.IsDarkTheme);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentViewModel))
        {
            AnimationHelper.PlayTransition(SectionContentHost, fromOpacity: 0.45, offsetY: 5, durationMs: 115);
            AnimationHelper.PlayPulse(SectionBreadcrumbBadge, fromScale: 0.96, durationMs: 110);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsDarkTheme))
        {
            if (DataContext is MainViewModel vm)
                ThemeService.ApplyWindowTitleBarTheme(this, vm.IsDarkTheme);

            AnimationHelper.PlayMicroSwap(ThemeToggleIcon, fromAngle: -90, durationMs: 130);
            AnimationHelper.PlayTransition(SectionContentHost, fromOpacity: 0.88, offsetY: 0, durationMs: 85);
        }
    }
}
