using System.ComponentModel;
using System.Windows;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI;

/// <summary>
/// Main application shell hosting sidebar navigation and the active section view.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// Initializes a new instance of <see cref="MainWindow"/> with its bound <see cref="MainViewModel"/>.
    /// </summary>
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentViewModel))
        {
            AnimationHelper.PlayTransition(SectionContentHost, fromOpacity: 0.0, offsetY: 10, durationMs: 220);
            AnimationHelper.PlayPulse(SectionBreadcrumbBadge, fromScale: 0.93, durationMs: 200);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsDarkTheme))
        {
            AnimationHelper.PlayMicroSwap(ThemeToggleIcon, fromAngle: -140, durationMs: 240);
            AnimationHelper.PlayTransition(SectionContentHost, fromOpacity: 0.82, offsetY: 5, durationMs: 180);
        }
    }
}
