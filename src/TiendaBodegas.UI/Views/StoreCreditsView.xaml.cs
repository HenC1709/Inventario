using System.Windows;
using System.Windows.Controls;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Interaction logic for <see cref="StoreCreditsView"/>.
/// </summary>
public partial class StoreCreditsView : UserControl
{
    private StoreCreditsViewModel? _boundViewModel;

    /// <summary>Initializes the StoreCreditsView component.</summary>
    public StoreCreditsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Unloaded += OnUnloaded;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_boundViewModel != null)
            _boundViewModel.PaymentConfirmedVisualRequested -= OnPaymentConfirmedVisualRequested;

        _boundViewModel = e.NewValue as StoreCreditsViewModel;
        if (_boundViewModel != null)
            _boundViewModel.PaymentConfirmedVisualRequested += OnPaymentConfirmedVisualRequested;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_boundViewModel != null)
            _boundViewModel.PaymentConfirmedVisualRequested -= OnPaymentConfirmedVisualRequested;
    }

    private void OnPaymentConfirmedVisualRequested()
    {
        if (PaymentConfirmationCard != null)
            AnimationHelper.PlayBannerReveal(PaymentConfirmationCard, durationMs: 200);
    }
}
