using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for persisting and querying <see cref="ProductModification"/> audit entries.
/// </summary>
public interface IProductModificationRepository
{
    /// <summary>
    /// Retrieves all persisted product modifications ordered from newest to oldest.
    /// </summary>
    IEnumerable<ProductModification> GetAll();

    /// <summary>
    /// Retrieves all persisted modifications associated with a specific product identifier.
    /// </summary>
    IEnumerable<ProductModification> GetByProductId(int productId);

    /// <summary>
    /// Persists a new product modification record and assigns its generated identifier.
    /// </summary>
    void Add(ProductModification modification);
}
