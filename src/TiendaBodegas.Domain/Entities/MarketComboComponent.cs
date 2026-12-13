namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Persisted component line belonging to a pre-assembled market combo product.
/// </summary>
public class MarketComboComponent
{
    public int Id { get; private set; }
    public int ComboProductId { get; private set; }
    public int ComponentProductId { get; private set; }
    public int QuantityPerCombo { get; private set; }

    public MarketComboComponent(int comboProductId, int componentProductId, int quantityPerCombo)
    {
        if (comboProductId <= 0)
            throw new ArgumentOutOfRangeException(nameof(comboProductId), "El identificador del combo debe ser positivo.");

        if (componentProductId <= 0)
            throw new ArgumentOutOfRangeException(nameof(componentProductId), "El identificador del componente debe ser positivo.");

        if (comboProductId == componentProductId)
            throw new ArgumentException("Un combo no puede incluirse a sí mismo como componente.", nameof(componentProductId));

        if (quantityPerCombo <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantityPerCombo), "La cantidad por combo debe ser mayor a cero.");

        ComboProductId = comboProductId;
        ComponentProductId = componentProductId;
        QuantityPerCombo = quantityPerCombo;
    }

    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "El identificador del componente de combo debe ser positivo.");

        Id = id;
    }
}
