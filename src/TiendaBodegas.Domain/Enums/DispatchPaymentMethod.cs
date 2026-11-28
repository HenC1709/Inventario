namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Payment collection modality selected for a shipment/dispatch order.
/// </summary>
public enum DispatchPaymentMethod
{
    /// <summary>Cash collected upon delivery (contra entrega).</summary>
    CashOnDelivery = 0,

    /// <summary>Prepaid transfer or deposit requiring verification prior to approval.</summary>
    Prepaid = 1
}
