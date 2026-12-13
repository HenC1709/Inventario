using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for persisting and querying market combo component recipes.
/// </summary>
public interface IMarketComboRepository
{
    /// <summary>Returns all component lines registered for the specified combo product.</summary>
    IReadOnlyList<MarketComboComponent> GetByComboProductId(int comboProductId);

    /// <summary>Returns all combo product identifiers that have persisted component recipes.</summary>
    IReadOnlySet<int> GetAllComboProductIds();

    /// <summary>Returns whether the given product identifier is a registered market combo.</summary>
    bool IsComboProduct(int productId);

    /// <summary>Returns whether the given product identifier is referenced as a component of any combo.</summary>
    bool IsComponentOfAnyCombo(int productId);

    /// <summary>Atomically replaces all component lines for the specified combo product.</summary>
    void ReplaceComponents(int comboProductId, IEnumerable<MarketComboComponent> components);
}
