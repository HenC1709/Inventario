using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog for registering a pending product dispatch with reactive COD/Prepaid fields.
/// </summary>
public partial class DispatchTicketWindow : Window
{
    /// <summary>
    /// Initializes a new instance of <see cref="DispatchTicketWindow"/> bound to the supplied ViewModel.
    /// </summary>
    public DispatchTicketWindow(DispatchTicketFormViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += result =>
        {
            DialogResult = result;
            Close();
        };
        viewModel.PaymentModeChanged += isCashOnDelivery =>
        {
            AnimationHelper.PlayDirectionalTransition(
                DynamicPaymentPanel,
                offsetX: isCashOnDelivery ? -12 : 12,
                offsetY: 0,
                fromOpacity: 0.25,
                durationMs: 170);
        };
        viewModel.ValidationFailed += () => AnimationHelper.PlayErrorShake(ModalCard);
        Loaded += (_, _) =>
        {
            RecipientTextBox.Focus();
        };
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }
}
