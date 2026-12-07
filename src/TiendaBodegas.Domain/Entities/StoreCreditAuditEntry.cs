using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Immutable financial audit record capturing state and balance transitions on a <see cref="StoreCreditAccount"/>.
/// </summary>
public sealed class StoreCreditAuditEntry
{
    public int Id { get; private set; }
    public string TransactionId { get; private set; } = string.Empty;
    public int StoreCreditAccountId { get; private set; }
    public int? PaymentId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public DateTime OccurredAt { get; private set; }
    public Guid? ActorGuid { get; private set; }
    public string ActorName { get; private set; } = "Sistema";
    public decimal PreviousBalance { get; private set; }
    public decimal NewBalance { get; private set; }
    public decimal Amount { get; private set; }
    public PaymentMethodType? PaymentMethod { get; private set; }
    public StoreCreditStatus PreviousStatus { get; private set; }
    public StoreCreditStatus NewStatus { get; private set; }
    public string ReceiptReference { get; private set; } = string.Empty;
    public string Notes { get; private set; } = string.Empty;
    public string CurrencyCode { get; private set; } = string.Empty;

    public StoreCreditAuditEntry() { }

    public StoreCreditAuditEntry(
        string transactionId,
        int storeCreditAccountId,
        int? paymentId,
        string eventType,
        DateTime occurredAt,
        Guid? actorGuid,
        string actorName,
        decimal previousBalance,
        decimal newBalance,
        decimal amount,
        PaymentMethodType? paymentMethod,
        StoreCreditStatus previousStatus,
        StoreCreditStatus newStatus,
        string receiptReference = "",
        string notes = "",
        string currencyCode = "")
    {
        if (string.IsNullOrWhiteSpace(transactionId))
            throw new ArgumentException("El identificador de transacción es obligatorio.", nameof(transactionId));

        if (storeCreditAccountId <= 0)
            throw new ArgumentOutOfRangeException(nameof(storeCreditAccountId), "La cuenta de crédito no es válida.");

        if (string.IsNullOrWhiteSpace(eventType))
            throw new ArgumentException("El tipo de evento de auditoría es obligatorio.", nameof(eventType));

        TransactionId = transactionId.Trim();
        StoreCreditAccountId = storeCreditAccountId;
        PaymentId = paymentId.HasValue && paymentId.Value > 0 ? paymentId : null;
        EventType = eventType.Trim();
        OccurredAt = occurredAt;
        ActorGuid = actorGuid.HasValue && actorGuid.Value != Guid.Empty ? actorGuid : null;
        ActorName = string.IsNullOrWhiteSpace(actorName) ? "Sistema" : actorName.Trim();
        PreviousBalance = previousBalance;
        NewBalance = newBalance;
        Amount = amount;
        PaymentMethod = paymentMethod;
        PreviousStatus = previousStatus;
        NewStatus = newStatus;
        ReceiptReference = (receiptReference ?? string.Empty).Trim();
        Notes = (notes ?? string.Empty).Trim();
        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant();
    }

    public static StoreCreditAuditEntry Hydrate(
        int id,
        string transactionId,
        int storeCreditAccountId,
        int? paymentId,
        string eventType,
        DateTime occurredAt,
        Guid? actorGuid,
        string actorName,
        decimal previousBalance,
        decimal newBalance,
        decimal amount,
        PaymentMethodType? paymentMethod,
        StoreCreditStatus previousStatus,
        StoreCreditStatus newStatus,
        string receiptReference,
        string notes,
        string currencyCode = "")
    {
        return new StoreCreditAuditEntry
        {
            Id = id,
            TransactionId = transactionId,
            StoreCreditAccountId = storeCreditAccountId,
            PaymentId = paymentId,
            EventType = eventType,
            OccurredAt = occurredAt,
            ActorGuid = actorGuid.HasValue && actorGuid.Value != Guid.Empty ? actorGuid : null,
            ActorName = string.IsNullOrWhiteSpace(actorName) ? "Sistema" : actorName.Trim(),
            PreviousBalance = previousBalance,
            NewBalance = newBalance,
            Amount = amount,
            PaymentMethod = paymentMethod,
            PreviousStatus = previousStatus,
            NewStatus = newStatus,
            ReceiptReference = receiptReference,
            Notes = notes,
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant()
        };
    }

    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }
}
