using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for managing shipment creation, distance/time fee estimation,
/// owner verification/approval, ticket gating, halts (fake receipts), and customer returns.
/// </summary>
public interface IDispatchService
{
    /// <summary>
    /// Computes the suggested shipping fee from owner-configured settings using distance (km) and estimated minutes.
    /// </summary>
    decimal CalculateShippingFee(decimal distanceKm, int estimatedMinutes);

    /// <summary>
    /// Creates a new dispatch order in <c>PendingReview</c> status and reserves/deducts its stock immediately.
    /// </summary>
    DispatchOrderDto CreatePendingDispatch(CreateDispatchRequest request);

    /// <summary>
    /// Approves a pending dispatch (administrator only), enabling 80 mm shipping ticket printing.
    /// </summary>
    DispatchOrderDto ApproveDispatch(int dispatchId, string reviewNotes = "");

    /// <summary>
    /// Marks an approved dispatch as handed off for delivery (administrator only).
    /// </summary>
    DispatchOrderDto MarkDispatched(int dispatchId, string reviewNotes = "");

    /// <summary>
    /// Explicitly confirms effective monetary collection for a dispatch under the authenticated employee's identity.
    /// </summary>
    DispatchOrderDto RegisterDispatchCollection(
        int dispatchId,
        PaymentMethodType? effectivePaymentMethod = null,
        DateTime? collectedAt = null) =>
        throw new NotSupportedException("El registro de cobros de envío no está soportado por esta implementación.");

    /// <summary>
    /// Explicitly confirms an effective full monetary refund for a stopped or returned dispatch that was previously collected.
    /// </summary>
    DispatchOrderDto RegisterDispatchRefund(
        int dispatchId,
        PaymentMethodType refundPaymentMethod,
        DateTime? refundedAt = null) =>
        throw new NotSupportedException("El registro de reembolsos de envío no está soportado por esta implementación.");

    /// <summary>
    /// Stops a pending or approved dispatch (for example, fake payment proof) and automatically restores reserved stock.
    /// </summary>
    DispatchOrderDto StopDispatch(int dispatchId, string reason);

    /// <summary>
    /// Marks an approved or dispatched order as returned by the customer and automatically restores stock.
    /// </summary>
    DispatchOrderDto ReturnDispatch(int dispatchId, string reason);

    /// <summary>
    /// Retrieves managed dispatch orders matching optional filter criteria, ordered newest first.
    /// </summary>
    IEnumerable<DispatchOrderDto> GetDispatches(DispatchFilter? filter = null);

    /// <summary>
    /// Gets the count of dispatch orders currently awaiting owner verification.
    /// </summary>
    int GetPendingCount();

    /// <summary>
    /// Builds an 80 mm printable <see cref="DispatchTicketDto"/> for an approved or dispatched order.
    /// </summary>
    DispatchTicketDto BuildTicketDto(int dispatchId);
}
