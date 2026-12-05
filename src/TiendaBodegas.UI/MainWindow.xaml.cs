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
            AnimationHelper.PlayTransition(SectionContentHost, fromOpacity: 0.0, offsetY: 18, durationMs: 280);
            AnimationHelper.PlayPulse(SectionBreadcrumbBadge, fromScale: 0.88, durationMs: 260);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsDarkTheme))
        {
            AnimationHelper.PlayMicroSwap(ThemeToggleIcon, fromAngle: -160, durationMs: 320);
            AnimationHelper.PlayTransition(SectionContentHost, fromOpacity: 0.72, offsetY: 8, durationMs: 220);
        }
    }
}
