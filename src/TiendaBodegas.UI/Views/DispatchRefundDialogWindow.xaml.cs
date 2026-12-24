using System.Windows;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Minimal modal confirmation dialog for recording an effective monetary refund on a stopped or returned dispatch.
/// </summary>
public partial class DispatchRefundDialogWindow : Window
{
    /// <summary>Gets the effective payment method selected to return money to the customer.</summary>
    public PaymentMethodType SelectedRefundPaymentMethod { get; private set; }

    /// <summary>
    /// Initializes a new instance of <see cref="DispatchRefundDialogWindow"/>.
    /// </summary>
    public DispatchRefundDialogWindow(
        string dispatchReference,
        string formattedAmount,
        IReadOnlyList<PaymentMethodOption> refundMethods,
        PaymentMethodType defaultMethod)
    {
        InitializeComponent();

        ReferenceText.Text = dispatchReference;
        AmountText.Text = formattedAmount;
        RefundMethodComboBox.ItemsSource = refundMethods;

        var initial = refundMethods.Any(m => m.Method == defaultMethod)
            ? defaultMethod
            : (refundMethods.Count > 0 ? refundMethods[0].Method : PaymentMethodType.Cash);

        SelectedRefundPaymentMethod = initial;
        RefundMethodComboBox.SelectedValue = initial;
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (RefundMethodComboBox.SelectedValue is PaymentMethodType selected)
            SelectedRefundPaymentMethod = selected;

        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
