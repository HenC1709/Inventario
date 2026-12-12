using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Code-behind for the dedicated admin-only Audit workspace handling Escape dismissal
/// and responsive side-by-side vs overlay drawer placement.
/// </summary>
public partial class AuditView : UserControl
{
    private const double SideBySideDrawerBreakpoint = 1040d;
    private AuditViewModel? _subscribedViewModel;

    /// <summary>
    /// Initializes a new instance of <see cref="AuditView"/>.
    /// </summary>
    public AuditView()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of <see cref="AuditView"/> with optional pre-merged host resources.
    /// </summary>
    public AuditView(ResourceDictionary? hostResources)
    {
        if (hostResources != null)
            Resources.MergedDictionaries.Add(hostResources);

        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/StockFlow;component/Views/Audit/AuditSharedResources.xaml", UriKind.Absolute)
        });

        InitializeComponent();
        DataContextChanged += AuditView_DataContextChanged;
        Loaded += (_, _) =>
        {
            AttachViewModel(DataContext as AuditViewModel);
            UpdateResponsiveDrawerLayout(ActualWidth);
        };
        Unloaded += (_, _) => DetachViewModel();
    }

    private void AuditView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        AttachViewModel(e.NewValue as AuditViewModel);
        UpdateResponsiveDrawerLayout(ActualWidth);
    }

    private void AttachViewModel(AuditViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel))
            return;

        DetachViewModel();
        if (viewModel != null)
        {
            _subscribedViewModel = viewModel;
            _subscribedViewModel.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void DetachViewModel()
    {
        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _subscribedViewModel = null;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AuditViewModel.IsDetailDrawerOpen))
        {
            UpdateResponsiveDrawerLayout(ActualWidth);
            if (_subscribedViewModel?.IsDetailDrawerOpen == true && IsLoaded)
                AnimationHelper.PlayDirectionalTransition(DetailDrawerHost, offsetX: 14, offsetY: 0, fromOpacity: 0.35, durationMs: 110);
        }
    }

    private void AuditView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not AuditViewModel vm)
            return;

        if (vm.IsExportMenuOpen)
        {
            vm.IsExportMenuOpen = false;
            e.Handled = true;
            return;
        }

        if (vm.IsDetailDrawerOpen)
        {
            vm.CloseDetailDrawerCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void AuditView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveDrawerLayout(e.NewSize.Width);
    }

    private void DrawerScrim_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is AuditViewModel vm && vm.IsDetailDrawerOpen)
            vm.CloseDetailDrawerCommand.Execute(null);
    }

    private void UpdateResponsiveDrawerLayout(double width)
    {
        if (width <= 0)
            return;

        var compact = width < SideBySideDrawerBreakpoint;
        if (compact)
        {
            Grid.SetColumn(MainTableHost, 0);
            Grid.SetColumnSpan(MainTableHost, 2);

            Grid.SetColumn(DetailDrawerHost, 0);
            Grid.SetColumnSpan(DetailDrawerHost, 2);
            DetailDrawerHost.HorizontalAlignment = HorizontalAlignment.Right;
            DetailDrawerHost.Width = Math.Min(360d, Math.Max(300d, width - 32d));
            DetailDrawerHost.Margin = new Thickness(0);

            DrawerScrim.Visibility = DataContext is AuditViewModel vm && vm.IsDetailDrawerOpen
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else
        {
            Grid.SetColumn(MainTableHost, 0);
            Grid.SetColumnSpan(MainTableHost, 1);

            Grid.SetColumn(DetailDrawerHost, 1);
            Grid.SetColumnSpan(DetailDrawerHost, 1);
            DetailDrawerHost.HorizontalAlignment = HorizontalAlignment.Stretch;
            DetailDrawerHost.Width = 372d;
            DetailDrawerHost.Margin = new Thickness(12, 0, 0, 0);

            DrawerScrim.Visibility = Visibility.Collapsed;
        }
    }
}
