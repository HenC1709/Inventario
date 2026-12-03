namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Lifecycle status for an internal store credit receivable account.
/// </summary>
public enum StoreCreditStatus
{
    /// <summary>Account still has a positive balance owed by the customer.</summary>
    Open = 0,

    /// <summary>Account has been paid in full.</summary>
    Paid = 1,

    /// <summary>Account was voided (for example, cancelled sale or stopped/returned shipment).</summary>
    Cancelled = 2
}
