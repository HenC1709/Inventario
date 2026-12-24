using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Owner-governed credit line linked 1:1 to a <see cref="Customer"/>, supporting immediate reductions/suspensions
/// and next-business-day scheduled limit increases.
/// </summary>
public class CustomerCreditLine
{
    public int Id { get; private set; }
    public int CustomerId { get; private set; }
    public CreditLineStatus Status { get; private set; } = CreditLineStatus.NotAuthorized;
    public decimal ApprovedLimit { get; private set; }
    public string CurrencyCode { get; private set; } = "COP";
    public DateTime? ApprovedAtUtc { get; private set; }
    public Guid? OwnerGuid { get; private set; }
    public string OwnerName { get; private set; } = string.Empty;

    public decimal? ScheduledLimit { get; private set; }
    public DateTime? ScheduledEffectiveDate { get; private set; }
    public Guid? ScheduledByGuid { get; private set; }
    public string ScheduledByName { get; private set; } = string.Empty;
    public DateTime? ScheduledRequestedAtUtc { get; private set; }

    public DateTime? SuspendedAtUtc { get; private set; }
    public string SuspensionReason { get; private set; } = string.Empty;
    public int Version { get; private set; } = 1;
    public int ExpectedVersion { get; private set; } = 1;
    public DateTime UpdatedAtUtc { get; private set; } = DateTime.UtcNow;

    /// <summary>Gets whether a limit increase is scheduled for a future business calendar day.</summary>
    public bool HasScheduledIncrease => ScheduledLimit.HasValue && ScheduledEffectiveDate.HasValue;

    /// <summary>Parameterless constructor for hydration.</summary>
    public CustomerCreditLine() { }

    /// <summary>Creates an initial unapproved credit line container for a customer.</summary>
    public CustomerCreditLine(int customerId, string currencyCode, DateTime? utcNow = null)
    {
        if (customerId <= 0)
            throw new ArgumentOutOfRangeException(nameof(customerId), "El identificador del cliente debe ser positivo.");

        CustomerId = customerId;
        Status = CreditLineStatus.NotAuthorized;
        ApprovedLimit = 0m;
        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? "COP" : currencyCode.Trim().ToUpperInvariant();
        UpdatedAtUtc = utcNow ?? DateTime.UtcNow;
    }

    /// <summary>Authorizes an initial credit line immediately upon owner approval.</summary>
    public void ApproveInitial(decimal limit, string currencyCode, Guid ownerGuid, string ownerName, DateTime utcNow)
    {
        ValidateOwnerIdentity(ownerGuid, ownerName);
        if (limit <= 0m)
            throw new ArgumentOutOfRangeException(nameof(limit), "El cupo autorizado debe ser mayor a cero.");

        if (Status == CreditLineStatus.Active)
            throw new InvalidOperationException("El cliente ya cuenta con una línea de crédito activa.");

        var normalizedCurrency = string.IsNullOrWhiteSpace(currencyCode) ? CurrencyCode : currencyCode.Trim().ToUpperInvariant();
        ApprovedLimit = PaymentMethodCatalog.NormalizeMonetaryAmount(limit, normalizedCurrency);
        CurrencyCode = normalizedCurrency;
        Status = CreditLineStatus.Active;
        ApprovedAtUtc = utcNow;
        OwnerGuid = ownerGuid;
        OwnerName = ownerName.Trim();
        SuspendedAtUtc = null;
        SuspensionReason = string.Empty;
        ClearScheduledIncrease();
        UpdatedAtUtc = utcNow;
        Version++;
    }

    /// <summary>Schedules a credit limit increase to take effect on the next business calendar day.</summary>
    public void ScheduleIncrease(
        decimal newLimit,
        DateTime effectiveBusinessDate,
        Guid ownerGuid,
        string ownerName,
        DateTime utcNow)
    {
        ValidateOwnerIdentity(ownerGuid, ownerName);
        if (Status != CreditLineStatus.Active)
            throw new InvalidOperationException("Solo se puede programar un aumento sobre una línea de crédito activa.");

        var normalized = PaymentMethodCatalog.NormalizeMonetaryAmount(newLimit, CurrencyCode);
        if (normalized <= ApprovedLimit)
            throw new ArgumentOutOfRangeException(nameof(newLimit), "El nuevo cupo debe ser mayor al cupo vigente actual.");

        ScheduledLimit = normalized;
        ScheduledEffectiveDate = DateTime.SpecifyKind(effectiveBusinessDate.Date, DateTimeKind.Unspecified);
        ScheduledByGuid = ownerGuid;
        ScheduledByName = ownerName.Trim();
        ScheduledRequestedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        Version++;
    }

    /// <summary>
    /// Promotes a due scheduled limit increase when <paramref name="todayBusinessDate"/> reaches or passes
    /// <see cref="ScheduledEffectiveDate"/>. Returns whether an increase was applied.
    /// </summary>
    public bool TryApplyScheduledIncrease(DateTime todayBusinessDate, DateTime utcNow, out decimal previousLimit, out decimal newLimit)
    {
        previousLimit = ApprovedLimit;
        newLimit = ApprovedLimit;

        if (Status != CreditLineStatus.Active || !ScheduledLimit.HasValue || !ScheduledEffectiveDate.HasValue)
            return false;

        if (todayBusinessDate.Date < ScheduledEffectiveDate.Value.Date)
            return false;

        previousLimit = ApprovedLimit;
        ApprovedLimit = ScheduledLimit.Value;
        newLimit = ApprovedLimit;
        OwnerGuid = ScheduledByGuid ?? OwnerGuid;
        if (!string.IsNullOrWhiteSpace(ScheduledByName))
            OwnerName = ScheduledByName;
        ClearScheduledIncrease();
        UpdatedAtUtc = utcNow;
        Version++;
        return true;
    }

    /// <summary>Immediately reduces the authorized limit without modifying existing open obligations.</summary>
    public decimal ReduceLimitImmediate(decimal newLimit, Guid ownerGuid, string ownerName, DateTime utcNow)
    {
        ValidateOwnerIdentity(ownerGuid, ownerName);
        if (Status is not (CreditLineStatus.Active or CreditLineStatus.Suspended))
            throw new InvalidOperationException("El cliente no tiene una línea de crédito autorizada para reducir.");

        var normalized = PaymentMethodCatalog.NormalizeMonetaryAmount(newLimit, CurrencyCode);
        if (normalized < 0m)
            throw new ArgumentOutOfRangeException(nameof(newLimit), "El nuevo cupo no puede ser negativo.");

        if (normalized >= ApprovedLimit)
            throw new ArgumentOutOfRangeException(nameof(newLimit), "Para reducir el cupo, el nuevo valor debe ser menor al cupo vigente.");

        var previous = ApprovedLimit;
        ApprovedLimit = normalized;
        OwnerGuid = ownerGuid;
        OwnerName = ownerName.Trim();
        ClearScheduledIncrease();
        UpdatedAtUtc = utcNow;
        Version++;
        return previous;
    }

    /// <summary>Immediately suspends the credit line so no new credit sales can be authorized.</summary>
    public void Suspend(string reason, Guid ownerGuid, string ownerName, DateTime utcNow)
    {
        ValidateOwnerIdentity(ownerGuid, ownerName);
        if (Status != CreditLineStatus.Active)
            throw new InvalidOperationException("Solo se puede suspender una línea de crédito activa.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Indique el motivo de la suspensión de la línea de crédito.", nameof(reason));

        Status = CreditLineStatus.Suspended;
        SuspendedAtUtc = utcNow;
        SuspensionReason = reason.Trim();
        OwnerGuid = ownerGuid;
        OwnerName = ownerName.Trim();
        ClearScheduledIncrease();
        UpdatedAtUtc = utcNow;
        Version++;
    }

    /// <summary>Reactivates a previously suspended credit line.</summary>
    public void Reactivate(Guid ownerGuid, string ownerName, DateTime utcNow)
    {
        ValidateOwnerIdentity(ownerGuid, ownerName);
        if (Status != CreditLineStatus.Suspended)
            throw new InvalidOperationException("Solo se puede reactivar una línea de crédito suspendida.");

        Status = CreditLineStatus.Active;
        SuspendedAtUtc = null;
        SuspensionReason = string.Empty;
        OwnerGuid = ownerGuid;
        OwnerName = ownerName.Trim();
        UpdatedAtUtc = utcNow;
        Version++;
    }

    /// <summary>Marks an unapproved line as rejected when an initial authorization request is declined.</summary>
    public void MarkRejected(Guid ownerGuid, string ownerName, DateTime utcNow)
    {
        ValidateOwnerIdentity(ownerGuid, ownerName);
        if (Status == CreditLineStatus.Active)
            return;

        Status = CreditLineStatus.Rejected;
        OwnerGuid = ownerGuid;
        OwnerName = ownerName.Trim();
        UpdatedAtUtc = utcNow;
        Version++;
    }

    /// <summary>Hydrates a persisted credit line snapshot.</summary>
    public static CustomerCreditLine Hydrate(
        int id,
        int customerId,
        CreditLineStatus status,
        decimal approvedLimit,
        string currencyCode,
        DateTime? approvedAtUtc,
        Guid? ownerGuid,
        string ownerName,
        decimal? scheduledLimit,
        DateTime? scheduledEffectiveDate,
        Guid? scheduledByGuid,
        string scheduledByName,
        DateTime? scheduledRequestedAtUtc,
        DateTime? suspendedAtUtc,
        string suspensionReason,
        int version,
        DateTime updatedAtUtc)
    {
        var normalizedVersion = Math.Max(1, version);
        return new CustomerCreditLine
        {
            Id = id,
            CustomerId = customerId,
            Status = status,
            ApprovedLimit = approvedLimit,
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? "COP" : currencyCode.Trim().ToUpperInvariant(),
            ApprovedAtUtc = approvedAtUtc,
            OwnerGuid = ownerGuid.HasValue && ownerGuid.Value != Guid.Empty ? ownerGuid : null,
            OwnerName = ownerName ?? string.Empty,
            ScheduledLimit = scheduledLimit,
            ScheduledEffectiveDate = scheduledEffectiveDate,
            ScheduledByGuid = scheduledByGuid.HasValue && scheduledByGuid.Value != Guid.Empty ? scheduledByGuid : null,
            ScheduledByName = scheduledByName ?? string.Empty,
            ScheduledRequestedAtUtc = scheduledRequestedAtUtc,
            SuspendedAtUtc = suspendedAtUtc,
            SuspensionReason = suspensionReason ?? string.Empty,
            Version = normalizedVersion,
            ExpectedVersion = normalizedVersion,
            UpdatedAtUtc = updatedAtUtc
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

    /// <summary>
    /// Re-denominates active/scheduled credit limits and currency code when the store changes operating currency.
    /// </summary>
    public void ConvertCurrency(decimal exchangeRate, string targetCurrencyCode, int decimalPlaces = 2)
    {
        if (exchangeRate <= 0m)
            throw new ArgumentOutOfRangeException(nameof(exchangeRate), "La tasa de cambio debe ser mayor a cero.");

        if (decimalPlaces is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(decimalPlaces), "Los decimales deben estar entre 0 y 4.");

        var minPositive = decimalPlaces == 0 ? 1m : (decimal)Math.Pow(10, -decimalPlaces);

        if (ApprovedLimit > 0m)
        {
            var convertedApproved = Math.Round(ApprovedLimit * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            ApprovedLimit = convertedApproved == 0m ? minPositive : convertedApproved;
        }

        if (ScheduledLimit.HasValue && ScheduledLimit.Value > 0m)
        {
            var convertedScheduled = Math.Round(ScheduledLimit.Value * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            var normalizedScheduled = convertedScheduled == 0m ? minPositive : convertedScheduled;
            ScheduledLimit = normalizedScheduled <= ApprovedLimit
                ? ApprovedLimit + minPositive
                : normalizedScheduled;
        }

        if (!string.IsNullOrWhiteSpace(targetCurrencyCode))
            CurrencyCode = targetCurrencyCode.Trim().ToUpperInvariant();
    }

    /// <summary>Synchronizes the optimistic concurrency token after successful persistence.</summary>
    public void SyncPersistedVersion() => ExpectedVersion = Version;

    private void ClearScheduledIncrease()
    {
        ScheduledLimit = null;
        ScheduledEffectiveDate = null;
        ScheduledByGuid = null;
        ScheduledByName = string.Empty;
        ScheduledRequestedAtUtc = null;
    }

    private static void ValidateOwnerIdentity(Guid ownerGuid, string ownerName)
    {
        if (ownerGuid == Guid.Empty)
            throw new ArgumentException("El identificador GUID del propietario es obligatorio.", nameof(ownerGuid));

        if (string.IsNullOrWhiteSpace(ownerName))
            throw new ArgumentException("El nombre del propietario es obligatorio.", nameof(ownerName));
    }
}
