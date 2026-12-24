using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// Abstraction for displaying modal forms, confirmation dialogs, and file save prompts from ViewModels.
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// Opens the modal product form and returns whether the user saved changes.
    /// </summary>
    bool ShowProductForm(ProductFormViewModel viewModel);

    /// <summary>
    /// Opens the modal market combo assembly form and returns whether a combo was created.
    /// </summary>
    bool ShowMarketComboForm(MarketComboFormViewModel viewModel) => false;

    /// <summary>
    /// Opens the modal supplier form and returns whether the user saved changes.
    /// </summary>
    bool ShowSupplierForm(SupplierFormViewModel viewModel);

    /// <summary>
    /// Opens the modal movement registration form and returns whether the user registered a movement.
    /// </summary>
    bool ShowMovementForm(MovementFormViewModel viewModel);

    /// <summary>
    /// Displays a styled confirmation dialog and returns whether the user accepted.
    /// </summary>
    bool Confirm(string message, string title);

    /// <summary>
    /// Displays the dispatch refund confirmation dialog and returns the selected effective refund payment method,
    /// or null when the user cancels.
    /// </summary>
    PaymentMethodType? ShowDispatchRefundDialog(
        string dispatchReference,
        string formattedAmount,
        IReadOnlyList<PaymentMethodOption> refundMethods,
        PaymentMethodType defaultMethod) => null;

    /// <summary>
    /// Opens a save-file dialog and returns the selected file path, or null if cancelled.
    /// </summary>
    string? ShowSaveFileDialog(string defaultFileName, string filter);

    /// <summary>
    /// Opens an open-file dialog and returns the selected existing file path, or null if cancelled.
    /// </summary>
    string? ShowOpenFileDialog(string filter) => null;

    /// <summary>
    /// Opens a local file using the default OS viewer when it exists on disk.
    /// </summary>
    void OpenLocalFile(string filePath) { }

    /// <summary>
    /// Opens the quick stock adjustment modal and returns whether the adjustment was saved.
    /// </summary>
    bool ShowStockAdjustmentForm(StockAdjustmentFormViewModel viewModel) => false;

    /// <summary>
    /// Opens the shipping/dispatch ticket modal and returns whether the dispatch was registered.
    /// </summary>
    bool ShowDispatchTicketForm(DispatchTicketFormViewModel viewModel) => false;

    /// <summary>
    /// Opens the standalone customer registration modal window and returns whether a new customer was registered.
    /// </summary>
    bool ShowCustomerForm(CustomerFormViewModel viewModel) => false;

    /// <summary>
    /// Opens the authorized credit sale modal window and returns whether the credit sale was confirmed.
    /// </summary>
    bool ShowCreditSaleForm(CreditSaleFormViewModel viewModel) => false;

    /// <summary>
    /// Opens the manual store credit modal window and returns whether the credit was created.
    /// </summary>
    bool ShowManualStoreCreditForm(ManualStoreCreditFormViewModel viewModel) => false;

    /// <summary>
    /// Opens the shift cash closure modal window and returns whether the closure was confirmed and saved.
    /// </summary>
    bool ShowCashClosureForm(CashClosureFormViewModel viewModel) => false;

    /// <summary>
    /// Copies text (such as an employee GUID) to the system clipboard.
    /// </summary>
    void CopyTextToClipboard(string text) { }

    /// <summary>
    /// Opens the QR code preview and custom-generator modal dialog.
    /// </summary>
    void ShowQrCodePreview(QrCodePreviewViewModel viewModel) { }

    /// <summary>
    /// Opens the QR code scanner and verification modal dialog.
    /// </summary>
    void ShowQrScanner(QrScannerViewModel viewModel) { }

    /// <summary>
    /// Opens the Code 128 / EAN-13 barcode shelf-label preview and export modal dialog.
    /// </summary>
    void ShowBarcodeLabel(BarcodeLabelViewModel viewModel) { }

    /// <summary>
    /// Opens the E6.4 barcode scanner modal for fast lookup, sales registration, and quick stock adjustments.
    /// </summary>
    void ShowBarcodeScanner(BarcodeScannerViewModel viewModel) { }

    /// <summary>
    /// Opens a safe external HTTP or HTTPS URL using the default system browser.
    /// </summary>
    void OpenExternalUrl(string url) { }
}
