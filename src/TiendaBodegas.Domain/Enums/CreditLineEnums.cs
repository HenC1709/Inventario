namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Authorization lifecycle state of a customer's store credit line.
/// </summary>
public enum CreditLineStatus
{
    /// <summary>Customer has no active credit line authorized yet.</summary>
    NotAuthorized = 0,

    /// <summary>Credit line is authorized by the owner and usable up to the approved limit.</summary>
    Active = 1,

    /// <summary>Credit line is suspended by the owner; new credit sales are blocked immediately.</summary>
    Suspended = 2,

    /// <summary>Latest initial authorization request was rejected by the owner.</summary>
    Rejected = 3
}

/// <summary>
/// Type of credit authorization request submitted for owner review.
/// </summary>
public enum CreditRequestKind
{
    /// <summary>First-time credit line authorization for a customer.</summary>
    InitialAuthorization = 0,

    /// <summary>Request to increase an existing active credit line limit.</summary>
    LimitIncrease = 1
}

/// <summary>
/// Resolution status of a credit authorization or limit-increase request.
/// </summary>
public enum CreditRequestStatus
{
    /// <summary>Awaiting owner decision.</summary>
    Pending = 0,

    /// <summary>Approved by the owner.</summary>
    Approved = 1,

    /// <summary>Rejected by the owner.</summary>
    Rejected = 2,

    /// <summary>Cancelled before owner review.</summary>
    Cancelled = 3
}
