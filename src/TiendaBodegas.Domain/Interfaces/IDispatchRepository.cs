using TiendaBodegas.Domain.Entities;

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

    /// <summary>Persists a new dispatch order and assigns its generated identifier.</summary>
    void Add(DispatchOrder order);

    /// <summary>Updates an existing dispatch order's status and review metadata.</summary>
    void Update(DispatchOrder order);
}
