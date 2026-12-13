using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.UI.ViewModels;

public partial class AuditViewModel
{
    public string SelectedEventDateFormatted =>
        SelectedAuditEvent != null
            ? SelectedAuditEvent.Date.ToString("dd MMM yyyy · HH:mm", CultureInfo.GetCultureInfo("es-ES"))
            : UnavailableLabel;

    public string SelectedEventSubtitleDisplay
    {
        get
        {
            if (SelectedAuditEvent == null)
                return string.Empty;

            if (!string.IsNullOrWhiteSpace(SelectedAuditEvent.CriticalReasonLabel))
                return $"{SelectedAuditEvent.Category} · {SelectedAuditEvent.CriticalReasonLabel}";

            return SelectedAuditEvent.Category;
        }
    }

    public string SelectedEventActorRoleDisplay
    {
        get
        {
            if (SelectedAuditEvent?.ActorGuid is not Guid guid || guid == Guid.Empty)
                return UnavailableLabel;

            var summary = _allScopeSummaries.FirstOrDefault(s => s.UserGuid == guid);
            return summary != null && !string.IsNullOrWhiteSpace(summary.RoleLabel)
                ? summary.RoleLabel
                : UnavailableLabel;
        }
    }

    public string SelectedEventShortGuidDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.FullActorGuid)
            ? $"{SelectedAuditEvent.ShortActorGuid}..."
            : UnavailableLabel;

    public string SelectedEventEffectiveCurrency =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.CurrencyCode)
            ? SelectedAuditEvent.CurrencyCode!
            : CurrencyCode;

    public string SelectedEventCurrencyDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.CurrencyCode)
            ? SelectedAuditEvent.CurrencyCode!
            : (SelectedAuditEvent?.MonetaryAmount.HasValue == true ? CurrencyCode : UnavailableLabel);

    public string SelectedEventAmountFormatted =>
        SelectedAuditEvent?.MonetaryAmount is decimal amount
            ? CurrencyFormatter.Format(amount, SelectedEventEffectiveCurrency, includeCodePrefix: true)
            : UnavailableLabel;

    public string SelectedEventPaymentMethodDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.PaymentMethodLabel)
            ? SelectedAuditEvent.PaymentMethodLabel!
            : UnavailableLabel;

    public string SelectedEventReceiptDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.ReceiptReference)
            ? SelectedAuditEvent.ReceiptReference!
            : UnavailableLabel;

    public string SelectedEventTransactionIdDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.TransactionId)
            ? SelectedAuditEvent.TransactionId!
            : UnavailableLabel;

    public string SelectedEventSubjectLabel =>
        string.Equals(SelectedAuditEvent?.Category, "Cartera", StringComparison.OrdinalIgnoreCase)
            ? "Cliente asociado"
            : "Producto asociado";

    public string SelectedEventSkuLabel =>
        string.Equals(SelectedAuditEvent?.Category, "Cartera", StringComparison.OrdinalIgnoreCase)
            ? "ID de crédito"
            : "SKU";

    public string SelectedEventFullGuidDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.FullActorGuid)
            ? SelectedAuditEvent.FullActorGuid
            : UnavailableLabel;

    public string SelectedEventReferenceDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.Reference)
            ? SelectedAuditEvent.Reference
            : UnavailableLabel;

    public string SelectedEventSkuDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.ProductSku)
            ? SelectedAuditEvent.ProductSku
            : UnavailableLabel;

    public bool SelectedEventHasSeparateCustomer =>
        SelectedAuditEvent != null
        && !string.Equals(SelectedAuditEvent.Category, "Cartera", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(SelectedAuditEvent.CustomerName);

    public string SelectedEventCustomerDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.CustomerName)
            ? SelectedAuditEvent.CustomerName!
            : UnavailableLabel;

    public string SelectedEventObservationsDisplay
    {
        get
        {
            if (SelectedAuditEvent == null)
                return UnavailableLabel;

            if (!string.IsNullOrWhiteSpace(SelectedAuditEvent.RawNotes))
                return SelectedAuditEvent.RawNotes!;

            if (!SelectedAuditEvent.HasBalanceTransition
                && !SelectedAuditEvent.HasStatusTransition
                && string.IsNullOrWhiteSpace(SelectedAuditEvent.PaymentMethodLabel)
                && !string.IsNullOrWhiteSpace(SelectedAuditEvent.Notes))
            {
                return SelectedAuditEvent.Notes;
            }

            return "Sin observaciones registradas.";
        }
    }

    public bool SelectedEventHasBalanceComparison => SelectedAuditEvent?.HasBalanceTransition == true;

    public string SelectedEventPreviousBalanceFormatted =>
        SelectedAuditEvent?.PreviousBalance is decimal prev
            ? CurrencyFormatter.Format(prev, SelectedEventEffectiveCurrency, includeCodePrefix: true)
            : UnavailableLabel;

    public string SelectedEventNewBalanceFormatted =>
        SelectedAuditEvent?.NewBalance is decimal next
            ? CurrencyFormatter.Format(next, SelectedEventEffectiveCurrency, includeCodePrefix: true)
            : UnavailableLabel;

    public bool SelectedEventHasStatusComparison => SelectedAuditEvent?.HasStatusTransition == true;

    public bool SelectedEventHasStockComparison => SelectedAuditEvent?.HasStockTransition == true;

    public bool SelectedEventHasDiffTable => SelectedEventDiffRows.Count > 0;

    public string SelectedEventPreviousStockDisplay =>
        SelectedAuditEvent?.PreviousStock is int prev ? $"{prev} u." : UnavailableLabel;

    public string SelectedEventNewStockDisplay =>
        SelectedAuditEvent?.NewStock is int next ? $"{next} u." : UnavailableLabel;

    public bool SelectedEventHasAnyComparison =>
        SelectedEventHasBalanceComparison || SelectedEventHasStatusComparison || SelectedEventHasStockComparison;

    public bool SelectedEventHasCopyableGuid => !string.IsNullOrWhiteSpace(SelectedAuditEvent?.FullActorGuid);
    public bool SelectedEventHasCopyableReference => !string.IsNullOrWhiteSpace(SelectedAuditEvent?.Reference);
    public bool SelectedEventHasCopyableReceipt => !string.IsNullOrWhiteSpace(SelectedAuditEvent?.ReceiptReference);
    public bool SelectedEventHasCopyableSku => !string.IsNullOrWhiteSpace(SelectedAuditEvent?.ProductSku);
    public bool SelectedEventCanFilterByEmployee => SelectedAuditEvent?.ActorGuid is Guid g && g != Guid.Empty;
    public bool CanPrintSelectedReceipt => _selectedSettlementReceipt != null && _printerService != null;

    [RelayCommand]
    public void CloseDetailDrawer() => SelectedAuditEvent = null;

    /// <summary>
    /// Copies the canonical GUID of the given employee summary row to the clipboard.
    /// </summary>
    [RelayCommand]
    public void CopyEmployeeGuid(EmployeeAuditSummaryDto? summary)
    {
        if (summary == null || string.IsNullOrWhiteSpace(summary.FullGuidText))
            return;

        TryCopyToClipboard(summary.FullGuidText, $"GUID de «{summary.DisplayName}» copiado ({summary.ShortGuid}).");
    }

    [RelayCommand]
    public void CopySelectedEventGuid()
    {
        if (SelectedAuditEvent == null || string.IsNullOrWhiteSpace(SelectedAuditEvent.FullActorGuid))
            return;

        TryCopyToClipboard(SelectedAuditEvent.FullActorGuid, $"GUID de «{SelectedAuditEvent.ActorName}» copiado ({SelectedAuditEvent.ShortActorGuid}).");
    }

    [RelayCommand]
    public void CopySelectedEventReference()
    {
        if (SelectedAuditEvent == null || string.IsNullOrWhiteSpace(SelectedAuditEvent.Reference))
            return;

        TryCopyToClipboard(SelectedAuditEvent.Reference, $"Referencia {SelectedAuditEvent.Reference} copiada al portapapeles.");
    }

    [RelayCommand]
    public void CopySelectedEventReceipt()
    {
        if (SelectedAuditEvent == null || string.IsNullOrWhiteSpace(SelectedAuditEvent.ReceiptReference))
            return;

        TryCopyToClipboard(SelectedAuditEvent.ReceiptReference, $"Comprobante {SelectedAuditEvent.ReceiptReference} copiado al portapapeles.");
    }

    [RelayCommand]
    public void CopySelectedEventSku()
    {
        if (SelectedAuditEvent == null || string.IsNullOrWhiteSpace(SelectedAuditEvent.ProductSku))
            return;

        TryCopyToClipboard(SelectedAuditEvent.ProductSku, $"Identificador {SelectedAuditEvent.ProductSku} copiado al portapapeles.");
    }

    /// <summary>
    /// Prints the 80 mm settlement receipt for the selected store credit settlement event when authorized and available.
    /// </summary>
    [RelayCommand]
    public void PrintSelectedEventReceipt()
    {
        if (_selectedSettlementReceipt == null || _printerService == null)
            return;

        try
        {
            var settings = _settingsService?.GetSettings();
            var printed = _printerService.PrintStoreCreditSettlementReceipt(
                _selectedSettlementReceipt,
                settings?.BusinessName,
                SelectedEventEffectiveCurrency);

            if (printed)
                SetSuccessStatus($"Comprobante {_selectedSettlementReceipt.ReceiptCode} enviado a impresión 80 mm.");
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir el comprobante: {ex.Message}");
        }
    }

    partial void OnSelectedAuditEventChanged(EmployeeAuditEventDto? value)
    {
        _selectedSettlementReceipt = null;
        SelectedEventDiffRows.Clear();

        if (value != null)
        {
            if (value.HasStockTransition)
            {
                SelectedEventDiffRows.Add(new AuditFieldDiffRow(
                    "Stock",
                    $"{value.PreviousStock} u.",
                    $"{value.NewStock} u."));
            }

            if (!value.HasBalanceTransition && value.HasStatusTransition)
            {
                SelectedEventDiffRows.Add(new AuditFieldDiffRow(
                    "Estado",
                    value.PreviousStatus!,
                    value.NewStatus!,
                    IsNeutral: string.Equals(value.PreviousStatus, value.NewStatus, StringComparison.OrdinalIgnoreCase)));
            }

            if (string.Equals(value.EventType, "Settlement", StringComparison.OrdinalIgnoreCase)
                && value.StoreCreditAccountId is int creditId
                && _storeCreditService != null)
            {
                try
                {
                    _selectedSettlementReceipt = _storeCreditService.GetSettlementReceipt(creditId);
                }
                catch (InvalidOperationException)
                {
                    _selectedSettlementReceipt = null;
                }
            }
        }

        OnPropertyChanged(nameof(SelectedEventHasDiffTable));
        OnPropertyChanged(nameof(CanPrintSelectedReceipt));
    }

    private void TryCopyToClipboard(string text, string successMessage)
    {
        try
        {
            _dialogService.CopyTextToClipboard(text);
            SetSuccessStatus(successMessage);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            SetErrorStatus(ex.Message);
        }
    }
}
