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
        string currencyCode = "")
    {
        if (storeCreditAccountId <= 0)
            throw new ArgumentOutOfRangeException(nameof(storeCreditAccountId), "La cuenta de crédito no es válida.");

        if (amount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(amount), "El monto del abono debe ser mayor a cero.");

        if (paymentMethod == PaymentMethodType.StoreCredit)
            throw new ArgumentException("No se puede abonar un crédito propio con otro crédito propio.", nameof(paymentMethod));

        StoreCreditAccountId = storeCreditAccountId;
        Date = date ?? DateTime.Now;
        Amount = amount;
        PaymentMethod = paymentMethod;
        ReferenceCode = (referenceCode ?? string.Empty).Trim();
        Notes = (notes ?? string.Empty).Trim();
        ReceivedByGuid = receivedByGuid.HasValue && receivedByGuid.Value != Guid.Empty ? receivedByGuid : null;
        ReceivedByName = string.IsNullOrWhiteSpace(receivedByName) ? "Sistema" : receivedByName.Trim();
        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant();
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
        string currencyCode = "")
    {
        if (storeCreditAccountId <= 0)
            throw new ArgumentOutOfRangeException(nameof(storeCreditAccountId), "La cuenta de crédito no es válida.");

        if (refundAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(refundAmount), "El monto del reembolso debe ser mayor a cero.");

        if (paymentMethod == PaymentMethodType.StoreCredit)
            throw new ArgumentException("El medio del reembolso no puede ser Crédito propio.", nameof(paymentMethod));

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
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant()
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
        string currencyCode = "")
    {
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
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant()
        };
    }

    /// <summary>Re-denominates the payment amount when the store changes its operating currency.</summary>
    public void ConvertCurrency(decimal exchangeRate, string targetCurrencyCode, int decimalPlaces = 2)
    {
        if (exchangeRate <= 0m)
            throw new ArgumentOutOfRangeException(nameof(exchangeRate), "La tasa de cambio debe ser mayor a cero.");

        if (decimalPlaces is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(decimalPlaces), "Los decimales deben estar entre 0 y 4.");

        var minPositive = decimalPlaces == 0 ? 1m : (decimal)Math.Pow(10, -decimalPlaces);
        var sign = Math.Sign(Amount);
        var absAmount = Math.Abs(Amount);
        var converted = Math.Round(absAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
        Amount = absAmount > 0m && converted == 0m ? sign * minPositive : sign * converted;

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
