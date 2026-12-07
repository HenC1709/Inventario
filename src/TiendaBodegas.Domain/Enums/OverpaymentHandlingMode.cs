namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Explicit policy applied when a customer tenders more than the remaining balance of a store credit.
/// </summary>
public enum OverpaymentHandlingMode
{
    /// <summary>Reject payments exceeding the remaining balance (default safeguard).</summary>
    Reject = 0,

    /// <summary>Apply only the pending balance to settle the credit and record the excess as change returned.</summary>
    ReturnChange = 1,

    /// <summary>Apply the pending balance to settle the credit and explicitly credit the excess to the customer's balance.</summary>
    CreditBalance = 2
}
