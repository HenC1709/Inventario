using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Optional filter for querying managed dispatch orders in the Envíos workspace.
/// </summary>
public sealed record DispatchFilter(
    DispatchStatus? Status = null,
    DispatchPaymentMethod? PaymentMethod = null,
    string? SearchTerm = null,
    bool StoppedOrReturnedOnly = false,
    Guid? CreatedByGuid = null);
