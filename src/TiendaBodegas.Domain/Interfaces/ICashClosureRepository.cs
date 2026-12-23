using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for persisting and querying employee shift <see cref="CashClosure"/> records.
/// </summary>
public interface ICashClosureRepository
{
    /// <summary>Retrieves persisted cash closures ordered from newest to oldest, optionally filtered by employee and close date.</summary>
    IEnumerable<CashClosure> GetAll(Guid? employeeGuid = null, DateTime? fromDate = null, DateTime? toDate = null);

    /// <summary>Retrieves a single cash closure by identifier, or null if not found.</summary>
    CashClosure? GetById(int id);

    /// <summary>Retrieves the most recent cash closure recorded for the specified employee GUID, or null if none exist.</summary>
    CashClosure? GetLatestByEmployee(Guid employeeGuid);

    /// <summary>Returns whether any existing closure for <paramref name="employeeGuid"/> overlaps the inclusive period.</summary>
    bool HasOverlappingPeriod(Guid employeeGuid, DateTime periodStart, DateTime periodEnd);

    /// <summary>Persists a new cash closure snapshot and assigns its generated identifier.</summary>
    void Add(CashClosure closure);
}
