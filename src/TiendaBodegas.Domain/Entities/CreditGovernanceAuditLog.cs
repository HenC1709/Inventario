namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Append-only governance and security audit entry for customer credit lines, authorization requests,
/// financing rate changes, authorized credit sales, and blocked unauthorized attempts.
/// </summary>
public class CreditGovernanceAuditLog
{
    public int Id { get; private set; }
    public Guid EventGuid { get; private set; } = Guid.NewGuid();
    public DateTime OccurredAtUtc { get; private set; } = DateTime.UtcNow;
    public string EventType { get; private set; } = string.Empty;
    public int? CustomerId { get; private set; }
    public int? CreditLineId { get; private set; }
    public int? RequestId { get; private set; }
    public int? StoreCreditAccountId { get; private set; }
    public Guid? ActorGuid { get; private set; }
    public string ActorName { get; private set; } = "Sistema";
    public string ActorRole { get; private set; } = string.Empty;
    public string PreviousValueJson { get; private set; } = string.Empty;
    public string NewValueJson { get; private set; } = string.Empty;
    public string CurrencyCode { get; private set; } = string.Empty;
    public string Notes { get; private set; } = string.Empty;

    public CreditGovernanceAuditLog() { }

    public CreditGovernanceAuditLog(
        string eventType,
        Guid? actorGuid,
        string actorName,
        string actorRole,
        int? customerId = null,
        int? creditLineId = null,
        int? requestId = null,
        int? storeCreditAccountId = null,
        string previousValueJson = "",
        string newValueJson = "",
        string currencyCode = "",
        string notes = "",
        DateTime? occurredAtUtc = null,
        Guid? eventGuid = null)
    {
        if (string.IsNullOrWhiteSpace(eventType))
            throw new ArgumentException("El tipo de evento de auditoría crediticia es obligatorio.", nameof(eventType));

        EventGuid = eventGuid.HasValue && eventGuid.Value != Guid.Empty ? eventGuid.Value : Guid.NewGuid();
        OccurredAtUtc = occurredAtUtc ?? DateTime.UtcNow;
        EventType = eventType.Trim();
        CustomerId = customerId;
        CreditLineId = creditLineId;
        RequestId = requestId;
        StoreCreditAccountId = storeCreditAccountId;
        ActorGuid = actorGuid.HasValue && actorGuid.Value != Guid.Empty ? actorGuid : null;
        ActorName = string.IsNullOrWhiteSpace(actorName) ? "Sistema" : actorName.Trim();
        ActorRole = (actorRole ?? string.Empty).Trim();
        PreviousValueJson = previousValueJson ?? string.Empty;
        NewValueJson = newValueJson ?? string.Empty;
        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant();
        Notes = (notes ?? string.Empty).Trim();
    }

    public static CreditGovernanceAuditLog Hydrate(
        int id,
        Guid eventGuid,
        DateTime occurredAtUtc,
        string eventType,
        int? customerId,
        int? creditLineId,
        int? requestId,
        int? storeCreditAccountId,
        Guid? actorGuid,
        string actorName,
        string actorRole,
        string previousValueJson,
        string newValueJson,
        string currencyCode,
        string notes) => new()
    {
        Id = id,
        EventGuid = eventGuid,
        OccurredAtUtc = occurredAtUtc,
        EventType = eventType,
        CustomerId = customerId,
        CreditLineId = creditLineId,
        RequestId = requestId,
        StoreCreditAccountId = storeCreditAccountId,
        ActorGuid = actorGuid.HasValue && actorGuid.Value != Guid.Empty ? actorGuid : null,
        ActorName = string.IsNullOrWhiteSpace(actorName) ? "Sistema" : actorName.Trim(),
        ActorRole = actorRole ?? string.Empty,
        PreviousValueJson = previousValueJson ?? string.Empty,
        NewValueJson = newValueJson ?? string.Empty,
        CurrencyCode = currencyCode ?? string.Empty,
        Notes = notes ?? string.Empty
    };

    public void AssignId(int id)
    {
        if (id > 0 && Id == 0)
            Id = id;
    }
}
