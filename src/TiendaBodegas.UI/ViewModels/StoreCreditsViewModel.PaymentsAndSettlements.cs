using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

public partial class StoreCreditsViewModel
{
    // Reference input is shown only for non-cash methods (Transfer / Card), never for Cash.
    public bool ShowPaymentReference => SelectedInstallmentMethod != PaymentMethodType.Cash;

    public string PaymentReferenceLabel => SelectedInstallmentMethod == PaymentMethodType.Transfer
        ? "Comprobante / Referencia (Nequi, Bancolombia, Daviplata)"
        : "Nro. de voucher / aprobación (opcional)";

    public string PaymentReferencePlaceholder => SelectedInstallmentMethod == PaymentMethodType.Transfer
        ? "Ej. Nequi #8841 · Bre-B · Daviplata"
        : "Ej. Voucher datáfono #4520";

    public bool ShowCreditBalanceRefundReference => SelectedCreditBalanceRefundMethod != PaymentMethodType.Cash;

    public string CreditBalanceRefundReferencePlaceholder => SelectedCreditBalanceRefundMethod == PaymentMethodType.Transfer
        ? "Ej. Nequi #8841 · Cuenta destino"
        : "Ej. Voucher reverso #4520";

    public bool CanReceivePayment => SelectedAccount is { IsOpen: true };
    public bool IsSelectedSettled => SelectedAccount is { IsSettled: true };
    public bool CanCancelSelected => CanCancelCredits && SelectedAccount is { IsOpen: true };
    public bool CanReversePayments => CanCancelCredits;
    public bool CanPrintSelectedReceipt => SelectedSettlementReceipt != null;
    public bool HasLastSettlementReceipt => LastSettlementReceipt != null;
    public bool HasRecentPaymentConfirmation => RecentPaymentConfirmation != null;
    public bool HasSelectedCustomerCreditBalance => SelectedAccount is { HasCustomerCreditBalance: true };

    public string LastSettlementBannerText => LastSettlementReceipt == null
        ? string.Empty
        : $"Crédito {LastSettlementReceipt.CreditFolio} ({LastSettlementReceipt.CustomerName}) liquidado el {LastSettlementReceipt.SettledAtShort}. Comprobante {LastSettlementReceipt.ReceiptCode} listo para imprimir.";

    /// <summary>Fills the installment amount box with the selected account's exact remaining balance.</summary>
    [RelayCommand]
    public void FillFullRemainingBalance()
    {
        if (SelectedAccount is not { IsOpen: true })
            return;

        PaymentAmountText = MonetaryInputParser.FormatEditableAmount(SelectedAccount.RemainingBalance, CurrencyCode);
    }

    /// <summary>Records an installment or final settlement against the currently selected store credit account.</summary>
    [RelayCommand]
    public void RegisterPayment()
    {
        if (SelectedAccount is not { IsOpen: true })
            return;

        ClearStatus();
        if (!MonetaryInputParser.TryParsePositive(PaymentAmountText, CurrencyCode, out var amount))
        {
            SetErrorStatus("Ingrese un monto de abono válido mayor a 0.");
            return;
        }

        try
        {
            var targetId = SelectedAccount.Id;
            var targetFolio = SelectedAccount.FolioCode;
            var customerName = SelectedAccount.CustomerName;
            var resolvedReference = ShowPaymentReference ? PaymentReferenceText : string.Empty;

            var payment = _storeCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                StoreCreditAccountId: targetId,
                Amount: amount,
                PaymentMethod: SelectedInstallmentMethod,
                ReferenceCode: resolvedReference,
                Notes: PaymentNotesText,
                OverpaymentHandling: SelectedOverpaymentMode));

            PaymentAmountText = string.Empty;
            PaymentReferenceText = string.Empty;
            PaymentNotesText = string.Empty;
            SelectedOverpaymentMode = OverpaymentHandlingMode.Reject;

            if (payment.IsSettlement)
                LastSettlementReceipt = _storeCreditService.GetSettlementReceipt(targetId);

            LoadData();
            if (!payment.IsSettlement)
                SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;

            var updatedAccount = _storeCreditService.GetAccounts().FirstOrDefault(a => a.Id == targetId);
            var formattedAmount = CurrencyFormatter.Format(payment.Amount, CurrencyCode);
            var formattedNewBalance = CurrencyFormatter.Format(updatedAccount?.RemainingBalance ?? 0m, CurrencyCode);

            RecentPaymentConfirmation = new RecentPaymentConfirmationDto(
                CreditId: targetId,
                CreditFolio: targetFolio,
                CustomerName: customerName,
                AmountFormatted: formattedAmount,
                PaymentMethodLabel: PaymentMethodCatalog.GetLabel(payment.PaymentMethod),
                NewBalanceFormatted: formattedNewBalance,
                TimestampShort: payment.DateShort,
                IsSettlement: payment.IsSettlement,
                ReceiptCode: payment.ReceiptCode);

            CreditsChanged?.Invoke();
            PaymentConfirmedVisualRequested?.Invoke();

            if (payment.IsSettlement)
            {
                SetSuccessStatus($"Crédito {targetFolio} liquidado con pago final de {formattedAmount} ({customerName}). Pasó al historial de Liquidados.");
            }
            else
            {
                SetSuccessStatus($"Pago de {formattedAmount} registrado en {targetFolio}. Nuevo saldo pendiente: {formattedNewBalance}.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Refunds the full authorized customer credit balance (saldo a favor) on the selected account.</summary>
    [RelayCommand]
    public void RefundSelectedCreditBalance()
    {
        if (SelectedAccount is not { HasCustomerCreditBalance: true })
            return;

        ClearStatus();
        var targetId = SelectedAccount.Id;
        var amount = SelectedAccount.CustomerCreditBalance;
        var formatted = CurrencyFormatter.Format(amount, CurrencyCode);
        var methodLabel = PaymentMethodCatalog.GetLabel(SelectedCreditBalanceRefundMethod);

        if (!_dialogService.Confirm(
            $"Se devolverá el saldo a favor de {formatted} a {SelectedAccount.CustomerName} por {methodLabel} y quedará registrado en auditoría.",
            "¿Devolver saldo a favor?"))
        {
            return;
        }

        try
        {
            var reference = ShowCreditBalanceRefundReference ? CreditBalanceRefundReferenceText : string.Empty;
            _storeCreditService.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
                StoreCreditAccountId: targetId,
                Amount: amount,
                PaymentMethod: SelectedCreditBalanceRefundMethod,
                ReferenceCode: reference));

            CreditBalanceRefundReferenceText = string.Empty;
            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Saldo a favor de {formatted} devuelto al cliente por {methodLabel}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Applies the selected account's customer credit balance atomically toward another open credit.</summary>
    [RelayCommand]
    public void ApplySelectedCreditBalanceToTarget()
    {
        if (SelectedAccount is not { HasCustomerCreditBalance: true } || SelectedTargetCreditForBalance == null)
            return;

        ClearStatus();
        var sourceId = SelectedAccount.Id;
        var target = SelectedTargetCreditForBalance;
        var amountToApply = Math.Min(SelectedAccount.CustomerCreditBalance, target.RemainingBalance);
        var formatted = CurrencyFormatter.Format(amountToApply, CurrencyCode);

        if (!_dialogService.Confirm(
            $"Se aplicarán {formatted} del saldo a favor de {SelectedAccount.FolioCode} al crédito activo {target.FolioCode} ({target.CustomerName}).",
            "¿Aplicar saldo a favor?"))
        {
            return;
        }

        try
        {
            var payment = _storeCreditService.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
                SourceAccountId: sourceId,
                TargetAccountId: target.Id,
                Amount: amountToApply));

            if (payment.IsSettlement)
                LastSettlementReceipt = _storeCreditService.GetSettlementReceipt(target.Id);

            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == sourceId) ?? SelectedAccount;
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Se aplicaron {formatted} de saldo a favor al crédito {target.FolioCode}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Reverses a prior installment via a compensating entry, recalculating balances and reactivating if needed.</summary>
    [RelayCommand]
    public void ReversePayment(StoreCreditPaymentDto? payment)
    {
        if (payment == null || !payment.CanReverse || SelectedAccount == null || !CanReversePayments)
            return;

        ClearStatus();
        var reason = ReversalReasonText.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            SetErrorStatus("Indique el motivo de reversión antes de revertir un abono.");
            return;
        }

        var formattedAmount = CurrencyFormatter.Format(payment.Amount, CurrencyCode);
        if (!_dialogService.Confirm(
            $"Se generará un movimiento compensatorio por -{formattedAmount} sobre {SelectedAccount.FolioCode}. Si el crédito estaba liquidado, se reactivará en cartera activa.",
            "¿Revertir abono registrado?"))
        {
            return;
        }

        try
        {
            var targetId = SelectedAccount.Id;
            var wasSettled = SelectedAccount.IsSettled;
            _storeCreditService.ReversePayment(new ReverseStoreCreditPaymentRequest(
                targetId,
                payment.Id,
                reason));

            ReversalReasonText = string.Empty;
            if (LastSettlementReceipt?.CreditId == targetId)
                LastSettlementReceipt = null;
            if (RecentPaymentConfirmation?.CreditId == targetId)
                RecentPaymentConfirmation = null;

            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
            CreditsChanged?.Invoke();

            SetSuccessStatus(wasSettled
                ? $"Abono #{payment.Id:0000} revertido. El crédito fue reactivado en Cartera activa con el saldo recalculado."
                : $"Abono #{payment.Id:0000} revertido mediante movimiento compensatorio.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    [RelayCommand]
    public void PrintSelectedSettlementReceipt() => PrintReceiptInternal(SelectedSettlementReceipt);

    [RelayCommand]
    public void PrintLastSettlementReceipt() => PrintReceiptInternal(LastSettlementReceipt);

    [RelayCommand]
    public void InspectLastSettledCredit()
    {
        if (LastSettlementReceipt == null)
            return;

        var targetId = LastSettlementReceipt.CreditId;
        ShowSettledHistory();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
    }

    [RelayCommand]
    public void DismissLastSettlementBanner() => LastSettlementReceipt = null;

    [RelayCommand]
    public void DismissRecentPaymentConfirmation() => RecentPaymentConfirmation = null;

    /// <summary>Voids the currently selected open credit account after administrator confirmation.</summary>
    [RelayCommand]
    public void CancelSelectedCredit()
    {
        if (SelectedAccount is not { IsOpen: true })
            return;

        ClearStatus();
        var reason = CancelReasonText.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            SetErrorStatus("Indique el motivo antes de anular el crédito propio.");
            return;
        }

        if (!_dialogService.Confirm(
            $"Se anulará el crédito {SelectedAccount.FolioCode} de {SelectedAccount.CustomerName} con saldo pendiente de {SelectedRemainingFormatted}.",
            "¿Anular crédito propio?"))
        {
            return;
        }

        try
        {
            var targetId = SelectedAccount.Id;
            var updated = _storeCreditService.CancelCredit(targetId, reason);
            CancelReasonText = string.Empty;
            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Crédito {updated.FolioCode} anulado correctamente.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    partial void OnSelectedInstallmentMethodChanged(PaymentMethodType value)
    {
        if (value == PaymentMethodType.Cash)
            PaymentReferenceText = string.Empty;
    }

    partial void OnSelectedCreditBalanceRefundMethodChanged(PaymentMethodType value)
    {
        if (value == PaymentMethodType.Cash)
            CreditBalanceRefundReferenceText = string.Empty;
    }

    private void PrintReceiptInternal(StoreCreditSettlementReceiptDto? receipt)
    {
        if (receipt == null)
            return;

        ClearStatus();
        if (_printerService == null)
        {
            SetErrorStatus("El servicio de impresión 80 mm no está disponible en esta sesión.");
            return;
        }

        try
        {
            var printed = _printerService.PrintStoreCreditSettlementReceipt(receipt, currencyCode: CurrencyCode);
            if (printed)
                SetSuccessStatus($"Comprobante de liquidación {receipt.ReceiptCode} enviado a impresión 80 mm.");
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir el comprobante de liquidación: {ex.Message}");
        }
    }
}
