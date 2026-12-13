using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views;

namespace TiendaBodegas.UI;

/// <summary>
/// Main application shell hosting sidebar navigation and the active section view.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private AuditView? _cachedAuditView;
    private ReportsView? _cachedReportsView;
    private int _transitionSequence;

    /// <summary>
    /// Initializes a new instance of <see cref="MainWindow"/> with its bound <see cref="MainViewModel"/>.
    /// </summary>
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        SyncSectionContent(animate: false);
        SourceInitialized += OnSourceInitialized;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    protected override void OnClosed(EventArgs e)
    {
        _transitionSequence++;
        SourceInitialized -= OnSourceInitialized;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        SectionContentHost.Content = null;
        if (_cachedAuditView != null)
        {
            _cachedAuditView.DataContext = null;
            _cachedAuditView = null;
        }

        if (_cachedReportsView != null)
        {
            _cachedReportsView.DataContext = null;
            _cachedReportsView = null;
        }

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
            SyncSectionContent(animate: true);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsDarkTheme))
        {
            if (DataContext is MainViewModel vm)
                ThemeService.ApplyWindowTitleBarTheme(this, vm.IsDarkTheme);

            AnimationHelper.PlayMicroSwap(ThemeToggleIcon, fromAngle: -90, durationMs: 120);
            AnimationHelper.PlayTransition(SectionContentHost, fromOpacity: 0.90, offsetY: 0, durationMs: 75);
        }
    }

    private void SyncSectionContent(bool animate)
    {
        var current = _viewModel.CurrentViewModel;
        SectionContentHost.Content = ResolveSectionContent(current);

        if (!animate)
            return;

        var seq = ++_transitionSequence;
        if (!AnimationHelper.ShouldReduceMotion)
            SectionContentHost.Opacity = 0.84;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (seq != _transitionSequence)
                return;

            AnimationHelper.PlayTransition(SectionContentHost, fromOpacity: 0.84, offsetY: 4, durationMs: 85);
            AnimationHelper.PlayPulse(SectionBreadcrumbBadge, fromScale: 0.96, durationMs: 95);
        });
    }

    private object? ResolveSectionContent(object? currentViewModel)
    {
        if (currentViewModel is AuditViewModel auditVm)
        {
            _cachedAuditView ??= new AuditView();
            _cachedAuditView.DataContext = auditVm;
            return _cachedAuditView;
        }

        if (currentViewModel is ReportsViewModel reportsVm)
        {
            _cachedReportsView ??= new ReportsView();
            _cachedReportsView.DataContext = reportsVm;
            return _cachedReportsView;
        }

        return currentViewModel;
    }
}
