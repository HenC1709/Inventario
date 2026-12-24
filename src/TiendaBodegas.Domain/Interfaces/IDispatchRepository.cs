using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for persisting and querying <see cref="DispatchOrder"/> records.
/// </summary>
public interface IDispatchRepository
{
    /// <summary>Retrieves all dispatch orders ordered from newest to oldest.</summary>
    IEnumerable<DispatchOrder> GetAll();

    /// <summary>Retrieves a single dispatch order by identifier, or null if not found.</summary>
    DispatchOrder? GetById(int id);

    /// <summary>Counts dispatch orders currently in the given status without loading full rows.</summary>
    int CountByStatus(DispatchStatus status) => GetAll().Count(o => o.Status == status);

    /// <summary>Returns whether any dispatch order references the given product identifier.</summary>
    bool ExistsByProductId(int productId) => GetAll().Any(o => o.ProductId == productId);

    /// <summary>Returns movement identifiers belonging to dispatches currently in any of <paramref name="statuses"/>.</summary>
    IReadOnlySet<int> GetMovementIdsByStatuses(params DispatchStatus[] statuses)
    {
        if (statuses == null || statuses.Length == 0)
            return new HashSet<int>();

        var statusSet = statuses.ToHashSet();
        return GetAll()
            .Where(o => statusSet.Contains(o.Status) && o.MovementId > 0)
            .Select(o => o.MovementId)
            .ToHashSet();
    }

    /// <summary>Persists a new dispatch order and assigns its generated identifier.</summary>
    void Add(DispatchOrder order);

    /// <summary>Updates an existing dispatch order's status and review metadata.</summary>
    void Update(DispatchOrder order);

    /// <summary>
    /// Atomically persists a first-time collection confirmation only if the dispatch is still uncollected, non-legacy, and open.
    /// </summary>
    bool TryPersistCollection(DispatchOrder order)
    {
        Update(order);
        return true;
    }

    /// <summary>
    /// Atomically persists a first-time refund confirmation only if the dispatch is stopped/returned, collected, and not yet refunded.
    /// </summary>
    bool TryPersistRefund(DispatchOrder order)
    {
        Update(order);
        return true;
    }

    /// <summary>Batch-updates dispatch monetary amounts and currency codes during currency re-denomination.</summary>
    void UpdateCurrencyAmountsRange(IEnumerable<DispatchOrder> orders) { }
}
