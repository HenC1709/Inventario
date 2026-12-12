namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Lifecycle states for a managed shipment/dispatch order.
/// </summary>
public enum DispatchStatus
{
    /// <summary>Created with stock reserved; awaiting owner verification before printing ticket.</summary>
    PendingReview = 0,

    /// <summary>Approved by the administrator (payment verified or COD confirmed); ticket printing enabled.</summary>
    Approved = 1,

    /// <summary>Handed off for delivery.</summary>
    Dispatched = 2,

    /// <summary>Halted before dispatch (for example, fake payment proof); reserved stock restored.</summary>
    Stopped = 3,

    /// <summary>Returned by customer after approval/dispatch; stock restored.</summary>
    Returned = 4
}
