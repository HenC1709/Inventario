using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// WPF implementation of <see cref="IDialogService"/> using styled modal windows and native file dialogs.
/// </summary>
public class DialogService : IDialogService
{
    /// <summary>
    /// Opens <see cref="ProductFormWindow"/> modally over the main window.
    /// </summary>
    public bool ShowProductForm(ProductFormViewModel viewModel)
    {
        var window = new ProductFormWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Opens <see cref="MarketComboFormWindow"/> modally over the main window.
    /// </summary>
    public bool ShowMarketComboForm(MarketComboFormViewModel viewModel)
    {
        var window = new MarketComboFormWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Opens <see cref="SupplierFormWindow"/> modally over the main window.
    /// </summary>
    public bool ShowSupplierForm(SupplierFormViewModel viewModel)
    {
        var window = new SupplierFormWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Opens <see cref="MovementFormWindow"/> modally over the main window.
    /// </summary>
    public bool ShowMovementForm(MovementFormViewModel viewModel)
    {
        var window = new MovementFormWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Displays the styled <see cref="ConfirmDialogWindow"/> and returns true when the user confirms.
    /// </summary>
    public bool Confirm(string message, string title)
    {
        var window = new ConfirmDialogWindow(title, message)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Displays <see cref="DispatchRefundDialogWindow"/> and returns the chosen effective refund payment method,
    /// or null when cancelled.
    /// </summary>
    public PaymentMethodType? ShowDispatchRefundDialog(
        string dispatchReference,
        string formattedAmount,
        IReadOnlyList<PaymentMethodOption> refundMethods,
        PaymentMethodType defaultMethod)
    {
        var window = new DispatchRefundDialogWindow(dispatchReference, formattedAmount, refundMethods, defaultMethod)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true ? window.SelectedRefundPaymentMethod : null;
    }

    /// <summary>
    /// Displays a <see cref="SaveFileDialog"/> and returns the chosen path, or null when cancelled.
    /// </summary>
    public string? ShowSaveFileDialog(string defaultFileName, string filter)
    {
        var dialog = new SaveFileDialog
        {
            FileName = defaultFileName,
            Filter = filter,
            AddExtension = true
        };

        return dialog.ShowDialog(System.Windows.Application.Current?.MainWindow) == true
            ? dialog.FileName
            : null;
    }

    /// <summary>
    /// Displays an <see cref="OpenFileDialog"/> and returns the chosen existing file path, or null when cancelled.
    /// </summary>
    public string? ShowOpenFileDialog(string filter)
    {
        var dialog = new OpenFileDialog
        {
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false
        };

        return dialog.ShowDialog(System.Windows.Application.Current?.MainWindow) == true
            ? dialog.FileName
            : null;
    }

    /// <summary>
    /// Opens a validated local proof image inside the internal WPF preview window, or opens an allowed
    /// non-executable document (PDF, CSV, XLSX, TXT, JSON) with the operating-system viewer.
    /// Rejects UNC/remote paths, executables, scripts, and spoofed proof files.
    /// </summary>
    public void OpenLocalFile(string filePath)
    {
        if (!ProofFileValidator.TryValidateSafeLocalViewerFile(filePath, out var normalizedPath, out var error))
            throw new InvalidOperationException(error);

        if (ProofFileValidator.IsProofImageExtension(normalizedPath))
        {
            var preview = new ImagePreviewWindow(normalizedPath)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };
            preview.ShowDialog();
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = normalizedPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException(
                "No se encontró una aplicación compatible en este equipo para abrir el archivo.",
                ex);
        }
    }

    /// <summary>
    /// Opens <see cref="StockAdjustmentWindow"/> modally over the main window.
    /// </summary>
    public bool ShowStockAdjustmentForm(StockAdjustmentFormViewModel viewModel)
    {
        var window = new StockAdjustmentWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Opens <see cref="DispatchTicketWindow"/> modally over the main window.
    /// </summary>
    public bool ShowDispatchTicketForm(DispatchTicketFormViewModel viewModel)
    {
        var window = new DispatchTicketWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Opens <see cref="CustomerFormWindow"/> modally over the main window.
    /// </summary>
    public bool ShowCustomerForm(CustomerFormViewModel viewModel)
    {
        var window = new CustomerFormWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Opens <see cref="CreditSaleWindow"/> modally over the main window.
    /// </summary>
    public bool ShowCreditSaleForm(CreditSaleFormViewModel viewModel)
    {
        var window = new CreditSaleWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Opens <see cref="ManualStoreCreditWindow"/> modally over the main window.
    /// </summary>
    public bool ShowManualStoreCreditForm(ManualStoreCreditFormViewModel viewModel)
    {
        var window = new ManualStoreCreditWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Opens <see cref="CashClosureWindow"/> modally over the main window.
    /// </summary>
    public bool ShowCashClosureForm(CashClosureFormViewModel viewModel)
    {
        var window = new CashClosureWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Copies the supplied text to the Windows clipboard, retrying briefly when another process locks it.
    /// </summary>
    public void CopyTextToClipboard(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        SetClipboardTextWithRetry(text, System.Windows.Clipboard.SetText);
    }

    /// <summary>
    /// Attempts to write text using the supplied clipboard setter, retrying transient <see cref="COMException"/> locks.
    /// </summary>
    public static void SetClipboardTextWithRetry(
        string text,
        Action<string> setter,
        int maxAttempts = 5,
        int retryDelayMs = 25)
    {
        ArgumentNullException.ThrowIfNull(setter);
        var attempts = Math.Max(1, maxAttempts);
        COMException? lastError = null;

        for (var i = 0; i < attempts; i++)
        {
            try
            {
                setter(text);
                return;
            }
            catch (COMException ex)
            {
                lastError = ex;
                if (i + 1 < attempts && retryDelayMs > 0)
                    Thread.Sleep(retryDelayMs);
            }
        }

        throw new InvalidOperationException(
            "No se pudo copiar al portapapeles porque otra aplicación lo está usando. Intente nuevamente.",
            lastError);
    }

    /// <summary>
    /// Opens <see cref="QrCodePreviewWindow"/> modally over the main window.
    /// </summary>
    public void ShowQrCodePreview(QrCodePreviewViewModel viewModel)
    {
        var window = new QrCodePreviewWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        window.ShowDialog();
    }

    /// <summary>
    /// Opens <see cref="QrScannerWindow"/> modally over the main window.
    /// </summary>
    public void ShowQrScanner(QrScannerViewModel viewModel)
    {
        var window = new QrScannerWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        window.ShowDialog();
    }

    /// <summary>
    /// Opens <see cref="BarcodeLabelWindow"/> modally over the main window.
    /// </summary>
    public void ShowBarcodeLabel(BarcodeLabelViewModel viewModel)
    {
        var window = new BarcodeLabelWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        window.ShowDialog();
    }

    /// <summary>
    /// Opens <see cref="BarcodeScannerWindow"/> modally over the main window.
    /// </summary>
    public void ShowBarcodeScanner(BarcodeScannerViewModel viewModel)
    {
        var window = new BarcodeScannerWindow(viewModel)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        window.ShowDialog();
    }

    /// <summary>
    /// Opens an external HTTP or HTTPS URL in the user's default browser.
    /// </summary>
    public void OpenExternalUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return;

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException(
                "No se pudo abrir el enlace en el navegador predeterminado de este equipo.",
                ex);
        }
    }
}
