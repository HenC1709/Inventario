using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Represents an individual installment collected toward a <see cref="StoreCreditAccount"/>.
/// </summary>
public class StoreCreditPayment
{
    public int Id { get; private set; }
    public int StoreCreditAccountId { get; private set; }
    public DateTime Date { get; private set; }
    public decimal Amount { get; private set; }
    public PaymentMethodType PaymentMethod { get; private set; }
    public string ReferenceCode { get; private set; } = string.Empty;
    public string Notes { get; private set; } = string.Empty;
    public Guid? ReceivedByGuid { get; private set; }
    public string ReceivedByName { get; private set; } = "Sistema";
    public string CurrencyCode { get; private set; } = string.Empty;
    public StoreCreditPaymentKind EntryKind { get; private set; } = StoreCreditPaymentKind.Installment;
    public string OperationId { get; private set; } = string.Empty;
    public int? ReversedPaymentId { get; private set; }
    public string ReceiptCode { get; private set; } = string.Empty;
    public decimal TenderedAmount { get; private set; }
    public decimal ExcessAmount { get; private set; }
    public OverpaymentHandlingMode OverpaymentMode { get; private set; } = OverpaymentHandlingMode.Reject;
    public int? SourceStoreCreditAccountId { get; private set; }
    public bool IsCreditBalanceTransfer => SourceStoreCreditAccountId.HasValue;

    /// <summary>Parameterless constructor for serialization and hydration.</summary>
    public StoreCreditPayment() { }

    /// <summary>Initializes a new installment payment record.</summary>
    public StoreCreditPayment(
        int storeCreditAccountId,
        decimal amount,
        PaymentMethodType paymentMethod,
        string referenceCode = "",
        string notes = "",
        Guid? receivedByGuid = null,
        string receivedByName = "Sistema",
        DateTime? date = null,
        string currencyCode = "",
        StoreCreditPaymentKind entryKind = StoreCreditPaymentKind.Installment,
        string operationId = "",
        string receiptCode = "",
        decimal? tenderedAmount = null,
        decimal excessAmount = 0m,
        OverpaymentHandlingMode overpaymentMode = OverpaymentHandlingMode.Reject,
        int? sourceStoreCreditAccountId = null)
    {
        if (storeCreditAccountId <= 0)
            throw new ArgumentOutOfRangeException(nameof(storeCreditAccountId), "La cuenta de crédito no es válida.");

        if (sourceStoreCreditAccountId.HasValue)
        {
            if (sourceStoreCreditAccountId.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(sourceStoreCreditAccountId), "La cuenta origen del saldo a favor no es válida.");
            if (sourceStoreCreditAccountId.Value == storeCreditAccountId)
                throw new ArgumentException("La cuenta origen del saldo a favor debe ser distinta de la cuenta destino.", nameof(sourceStoreCreditAccountId));
        }

        if (amount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(amount), "El monto del abono debe ser mayor a cero.");

        if (paymentMethod == PaymentMethodType.StoreCredit)
            throw new ArgumentException("No se puede abonar un crédito propio con otro crédito propio.", nameof(paymentMethod));

        if (!PaymentMethodCatalog.IsInstallmentMethod(paymentMethod))
            throw new ArgumentException("El medio de pago seleccionado no es válido para abonos de cartera.", nameof(paymentMethod));

        StoreCreditAccountId = storeCreditAccountId;
        Date = date ?? DateTime.Now;
        Amount = amount;
        PaymentMethod = paymentMethod;
        ReferenceCode = (referenceCode ?? string.Empty).Trim();
        Notes = (notes ?? string.Empty).Trim();
        ReceivedByGuid = receivedByGuid.HasValue && receivedByGuid.Value != Guid.Empty ? receivedByGuid : null;
        ReceivedByName = string.IsNullOrWhiteSpace(receivedByName) ? "Sistema" : receivedByName.Trim();
        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant();
        EntryKind = entryKind is StoreCreditPaymentKind.Installment or StoreCreditPaymentKind.Settlement
            ? entryKind
            : StoreCreditPaymentKind.Installment;
        OperationId = (operationId ?? string.Empty).Trim();
        ReceiptCode = (receiptCode ?? string.Empty).Trim();
        TenderedAmount = tenderedAmount.HasValue && tenderedAmount.Value > 0m ? tenderedAmount.Value : amount;
        ExcessAmount = Math.Max(0m, excessAmount);
        OverpaymentMode = Enum.IsDefined(overpaymentMode) ? overpaymentMode : OverpaymentHandlingMode.Reject;
        SourceStoreCreditAccountId = sourceStoreCreditAccountId;
    }

    /// <summary>Creates a signed negative refund/credit-note ledger entry offsetting prior installments.</summary>
    public static StoreCreditPayment CreateRefund(
        int storeCreditAccountId,
        decimal refundAmount,
        PaymentMethodType paymentMethod = PaymentMethodType.Cash,
        string referenceCode = "",
        string notes = "",
        Guid? receivedByGuid = null,
        string receivedByName = "Sistema",
        DateTime? date = null,
        string currencyCode = "",
        string operationId = "")
    {
        if (storeCreditAccountId <= 0)
            throw new ArgumentOutOfRangeException(nameof(storeCreditAccountId), "La cuenta de crédito no es válida.");

        if (refundAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(refundAmount), "El monto del reembolso debe ser mayor a cero.");

        if (paymentMethod == PaymentMethodType.StoreCredit)
            throw new ArgumentException("El medio del reembolso no puede ser Crédito propio.", nameof(paymentMethod));

        if (!PaymentMethodCatalog.IsInstallmentMethod(paymentMethod))
            throw new ArgumentException("El medio de devolución seleccionado no es válido para cartera.", nameof(paymentMethod));

        return new StoreCreditPayment
        {
            StoreCreditAccountId = storeCreditAccountId,
            Date = date ?? DateTime.Now,
            Amount = -refundAmount,
            PaymentMethod = paymentMethod,
            ReferenceCode = (referenceCode ?? string.Empty).Trim(),
            Notes = (notes ?? string.Empty).Trim(),
            ReceivedByGuid = receivedByGuid.HasValue && receivedByGuid.Value != Guid.Empty ? receivedByGuid : null,
            ReceivedByName = string.IsNullOrWhiteSpace(receivedByName) ? "Sistema" : receivedByName.Trim(),
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant(),
            EntryKind = StoreCreditPaymentKind.Refund,
            OperationId = (operationId ?? string.Empty).Trim(),
            TenderedAmount = refundAmount
        };
    }

    /// <summary>Creates a compensating negative ledger entry reversing a specific prior installment or settlement.</summary>
    public static StoreCreditPayment CreateReversal(
        StoreCreditPayment originalPayment,
        string reason,
        Guid? receivedByGuid = null,
        string receivedByName = "Sistema",
        DateTime? date = null,
        string operationId = "")
    {
        ArgumentNullException.ThrowIfNull(originalPayment);

        if (originalPayment.Id <= 0)
            throw new ArgumentOutOfRangeException(nameof(originalPayment), "El abono original debe existir en la base de datos.");

        if (originalPayment.Amount <= 0m || originalPayment.EntryKind is StoreCreditPaymentKind.Reversal or StoreCreditPaymentKind.Refund)
            throw new InvalidOperationException("Solo se pueden revertir abonos positivos originales.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Indique el motivo de la reversión.", nameof(reason));

        return new StoreCreditPayment
        {
            StoreCreditAccountId = originalPayment.StoreCreditAccountId,
            Date = date ?? DateTime.Now,
            Amount = -originalPayment.Amount,
            PaymentMethod = originalPayment.PaymentMethod,
            ReferenceCode = $"REV-{originalPayment.Id:0000}",
            Notes = $"Reversión de abono #{originalPayment.Id:0000}: {reason.Trim()}",
            ReceivedByGuid = receivedByGuid.HasValue && receivedByGuid.Value != Guid.Empty ? receivedByGuid : null,
            ReceivedByName = string.IsNullOrWhiteSpace(receivedByName) ? "Sistema" : receivedByName.Trim(),
            CurrencyCode = originalPayment.CurrencyCode,
            EntryKind = StoreCreditPaymentKind.Reversal,
            OperationId = (operationId ?? string.Empty).Trim(),
            ReversedPaymentId = originalPayment.Id,
            TenderedAmount = originalPayment.Amount,
            SourceStoreCreditAccountId = originalPayment.SourceStoreCreditAccountId
        };
    }

    /// <summary>Hydrates a persisted installment record.</summary>
    public static StoreCreditPayment Hydrate(
        int id,
        int storeCreditAccountId,
        DateTime date,
        decimal amount,
        PaymentMethodType paymentMethod,
        string referenceCode,
        string notes,
        Guid? receivedByGuid,
        string receivedByName,
        string currencyCode = "",
        StoreCreditPaymentKind? entryKind = null,
        string operationId = "",
        int? reversedPaymentId = null,
        string receiptCode = "",
        decimal? tenderedAmount = null,
        decimal excessAmount = 0m,
        OverpaymentHandlingMode overpaymentMode = OverpaymentHandlingMode.Reject,
        int? sourceStoreCreditAccountId = null)
    {
        var resolvedKind = entryKind ?? (amount < 0m ? StoreCreditPaymentKind.Refund : StoreCreditPaymentKind.Installment);
        return new StoreCreditPayment
        {
            Id = id,
            StoreCreditAccountId = storeCreditAccountId,
            Date = date,
            Amount = amount,
            PaymentMethod = paymentMethod,
            ReferenceCode = referenceCode,
            Notes = notes,
            ReceivedByGuid = receivedByGuid.HasValue && receivedByGuid.Value != Guid.Empty ? receivedByGuid : null,
            ReceivedByName = string.IsNullOrWhiteSpace(receivedByName) ? "Sistema" : receivedByName.Trim(),
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant(),
            EntryKind = Enum.IsDefined(resolvedKind) ? resolvedKind : StoreCreditPaymentKind.Installment,
            OperationId = operationId ?? string.Empty,
            ReversedPaymentId = reversedPaymentId,
            ReceiptCode = receiptCode ?? string.Empty,
            TenderedAmount = tenderedAmount.HasValue && tenderedAmount.Value > 0m ? tenderedAmount.Value : Math.Abs(amount),
            ExcessAmount = Math.Max(0m, excessAmount),
            OverpaymentMode = Enum.IsDefined(overpaymentMode) ? overpaymentMode : OverpaymentHandlingMode.Reject,
            SourceStoreCreditAccountId = sourceStoreCreditAccountId.HasValue && sourceStoreCreditAccountId.Value > 0
                ? sourceStoreCreditAccountId
                : null
        };
    }

    /// <summary>Re-denominates payment, tendered, and excess amounts when the store changes its operating currency.</summary>
    public void ConvertCurrency(decimal exchangeRate, string targetCurrencyCode, int decimalPlaces = 2)
    {
        if (exchangeRate <= 0m)
            throw new ArgumentOutOfRangeException(nameof(exchangeRate), "La tasa de cambio debe ser mayor a cero.");

        if (decimalPlaces is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(decimalPlaces), "Los decimales deben estar entre 0 y 4.");

        var minPositive = decimalPlaces == 0 ? 1m : (decimal)Math.Pow(10, -decimalPlaces);
        var sign = Math.Sign(Amount);
        var absAmount = Math.Abs(Amount);
        var convertedAmount = Math.Round(absAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
        var normalizedAbsAmount = absAmount > 0m && convertedAmount == 0m ? minPositive : convertedAmount;
        Amount = sign * normalizedAbsAmount;

        if (ExcessAmount > 0m)
        {
            var convertedExcess = Math.Round(ExcessAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            ExcessAmount = convertedExcess == 0m ? minPositive : convertedExcess;
        }

        if (Amount > 0m && ExcessAmount > 0m)
        {
            TenderedAmount = Amount + ExcessAmount;
        }
        else if (TenderedAmount > 0m && TenderedAmount != absAmount)
        {
            var convertedTendered = Math.Round(TenderedAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            TenderedAmount = convertedTendered == 0m ? minPositive : convertedTendered;
        }
        else
        {
            TenderedAmount = normalizedAbsAmount;
        }

        if (!string.IsNullOrWhiteSpace(targetCurrencyCode))
            CurrencyCode = targetCurrencyCode.Trim().ToUpperInvariant();
    }

    /// <summary>Assigns the persisted identifier after insertion.</summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }
}
