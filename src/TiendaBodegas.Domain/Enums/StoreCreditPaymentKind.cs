namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Categorizes a ledger entry recorded against a store credit account.
/// </summary>
public enum StoreCreditPaymentKind
{
    /// <summary>Partial installment reducing the pending balance.</summary>
    Installment = 0,

    /// <summary>Final payment bringing the pending balance to zero and settling the credit.</summary>
    Settlement = 1,

    /// <summary>Compensating negative entry reversing a prior installment or settlement.</summary>
    Reversal = 2,

    /// <summary>Negative refund/credit-note entry generated when a linked dispatch is stopped or returned.</summary>
    Refund = 3
}
