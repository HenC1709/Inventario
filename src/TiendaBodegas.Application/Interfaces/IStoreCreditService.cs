using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for managing internal store credit accounts, customer installments,
/// settlement receipts, reversals, and financial audit history.
/// </summary>
public interface IStoreCreditService
{
    /// <summary>Creates a standalone store credit account (for example, migrating an existing customer balance).</summary>
    StoreCreditAccountDto CreateManualCredit(CreateStoreCreditRequest request);

    /// <summary>Registers a partial or full installment against an open store credit account.</summary>
    StoreCreditPaymentDto RegisterPayment(RegisterStoreCreditPaymentRequest request);

    /// <summary>
    /// Reverses a previously recorded payment using a compensating ledger entry, recalculating the balance
    /// and reactivating a settled credit if pending debt reappears (administrator only).
    /// </summary>
    StoreCreditPaymentDto ReversePayment(ReverseStoreCreditPaymentRequest request);

    /// <summary>Cancels an open store credit account with an audit reason (administrator only).</summary>
    StoreCreditAccountDto CancelCredit(int accountId, string reason);

    /// <summary>Refunds an authorized customer credit balance (saldo a favor) back to the customer with full audit trail.</summary>
    StoreCreditAccountDto RefundCustomerCreditBalance(RefundCustomerCreditBalanceRequest request);

    /// <summary>Applies an authorized customer credit balance (saldo a favor) atomically toward an active open credit.</summary>
    StoreCreditPaymentDto ApplyCustomerCreditBalanceToCredit(ApplyCustomerCreditBalanceRequest request);

    /// <summary>Returns store credit accounts matching optional status, overdue, active, partial, and search filters.</summary>
    IReadOnlyList<StoreCreditAccountDto> GetAccounts(StoreCreditFilter? filter = null);

    /// <summary>Returns the chronological installment and compensating history for a specific credit account.</summary>
    IReadOnlyList<StoreCreditPaymentDto> GetPayments(int accountId);

    /// <summary>
    /// Builds the definitive settlement receipt for a liquidated credit without creating any new financial movement.
    /// Returns <c>null</c> if the account does not exist or is not liquidated.
    /// </summary>
    StoreCreditSettlementReceiptDto? GetSettlementReceipt(int accountId);

    /// <summary>Returns persisted financial audit entries for a specific store credit account.</summary>
    IReadOnlyList<StoreCreditAuditEntryDto> GetAuditHistory(int accountId);

    /// <summary>Computes live portfolio KPIs separating active receivables from historical granted and recovered totals.</summary>
    StoreCreditSummaryDto GetSummary();

    /// <summary>Returns the count of currently open store credit accounts for sidebar badges.</summary>
    int GetOpenCount();
}
