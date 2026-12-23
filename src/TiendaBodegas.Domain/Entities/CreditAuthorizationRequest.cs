using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Employee- or owner-submitted request asking the business owner to authorize a customer's credit line
/// or approve a credit limit increase.
/// </summary>
public class CreditAuthorizationRequest
{
    public int Id { get; private set; }
    public int CustomerId { get; private set; }
    public CreditRequestKind RequestKind { get; private set; }
    public CreditRequestStatus Status { get; private set; } = CreditRequestStatus.Pending;
    public decimal RequestedLimit { get; private set; }
    public decimal? ApprovedLimit { get; private set; }
    public string CurrencyCode { get; private set; } = "COP";
    public string Justification { get; private set; } = string.Empty;
    public Guid RequestedByGuid { get; private set; }
    public string RequestedByName { get; private set; } = string.Empty;
    public DateTime RequestedAtUtc { get; private set; } = DateTime.UtcNow;
    public Guid? ReviewedByGuid { get; private set; }
    public string ReviewedByName { get; private set; } = string.Empty;
    public DateTime? ReviewedAtUtc { get; private set; }
    public string ReviewNotes { get; private set; } = string.Empty;

    /// <summary>Parameterless constructor for hydration.</summary>
    public CreditAuthorizationRequest() { }

    /// <summary>Creates a new pending authorization or limit-increase request.</summary>
    public CreditAuthorizationRequest(
        int customerId,
        CreditRequestKind requestKind,
        decimal requestedLimit,
        string currencyCode,
        string justification,
        Guid requestedByGuid,
        string requestedByName,
        DateTime? requestedAtUtc = null)
    {
        if (customerId <= 0)
            throw new ArgumentOutOfRangeException(nameof(customerId), "El identificador del cliente debe ser positivo.");

        if (requestedLimit <= 0m)
            throw new ArgumentOutOfRangeException(nameof(requestedLimit), "El cupo solicitado debe ser mayor a cero.");

        if (requestedByGuid == Guid.Empty)
            throw new ArgumentException("El identificador GUID del solicitante es obligatorio.", nameof(requestedByGuid));

        var normalizedCurrency = string.IsNullOrWhiteSpace(currencyCode) ? "COP" : currencyCode.Trim().ToUpperInvariant();
        CustomerId = customerId;
        RequestKind = requestKind;
        Status = CreditRequestStatus.Pending;
        RequestedLimit = PaymentMethodCatalog.NormalizeMonetaryAmount(requestedLimit, normalizedCurrency);
        CurrencyCode = normalizedCurrency;
        Justification = (justification ?? string.Empty).Trim();
        RequestedByGuid = requestedByGuid;
        RequestedByName = string.IsNullOrWhiteSpace(requestedByName) ? "Usuario" : requestedByName.Trim();
        RequestedAtUtc = requestedAtUtc ?? DateTime.UtcNow;
    }

    /// <summary>Marks this pending request as approved by the owner with the final approved limit.</summary>
    public void Approve(decimal approvedLimit, Guid ownerGuid, string ownerName, string reviewNotes, DateTime utcNow)
    {
        EnsurePending();
        if (approvedLimit <= 0m)
            throw new ArgumentOutOfRangeException(nameof(approvedLimit), "El cupo aprobado debe ser mayor a cero.");

        Status = CreditRequestStatus.Approved;
        ApprovedLimit = PaymentMethodCatalog.NormalizeMonetaryAmount(approvedLimit, CurrencyCode);
        ReviewedByGuid = ownerGuid;
        ReviewedByName = ownerName.Trim();
        ReviewedAtUtc = utcNow;
        ReviewNotes = (reviewNotes ?? string.Empty).Trim();
    }

    /// <summary>Marks this pending request as rejected by the owner with a required reason.</summary>
    public void Reject(string reason, Guid ownerGuid, string ownerName, DateTime utcNow)
    {
        EnsurePending();
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Indique el motivo del rechazo de la solicitud.", nameof(reason));

        Status = CreditRequestStatus.Rejected;
        ReviewedByGuid = ownerGuid;
        ReviewedByName = ownerName.Trim();
        ReviewedAtUtc = utcNow;
        ReviewNotes = reason.Trim();
    }

    /// <summary>Hydrates a persisted credit authorization request.</summary>
    public static CreditAuthorizationRequest Hydrate(
        int id,
        int customerId,
        CreditRequestKind requestKind,
        CreditRequestStatus status,
        decimal requestedLimit,
        decimal? approvedLimit,
        string currencyCode,
        string justification,
        Guid requestedByGuid,
        string requestedByName,
        DateTime requestedAtUtc,
        Guid? reviewedByGuid,
        string reviewedByName,
        DateTime? reviewedAtUtc,
        string reviewNotes)
    {
        return new CreditAuthorizationRequest
        {
            Id = id,
            CustomerId = customerId,
            RequestKind = requestKind,
            Status = status,
            RequestedLimit = requestedLimit,
            ApprovedLimit = approvedLimit,
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? "COP" : currencyCode.Trim().ToUpperInvariant(),
            Justification = justification ?? string.Empty,
            RequestedByGuid = requestedByGuid,
            RequestedByName = requestedByName ?? string.Empty,
            RequestedAtUtc = requestedAtUtc,
            ReviewedByGuid = reviewedByGuid.HasValue && reviewedByGuid.Value != Guid.Empty ? reviewedByGuid : null,
            ReviewedByName = reviewedByName ?? string.Empty,
            ReviewedAtUtc = reviewedAtUtc,
            ReviewNotes = reviewNotes ?? string.Empty
        };
    }

    /// <summary>Assigns the persistence identifier once.</summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }

    private void EnsurePending()
    {
        if (Status != CreditRequestStatus.Pending)
            throw new InvalidOperationException("Esta solicitud ya fue resuelta anteriormente.");
    }
}
