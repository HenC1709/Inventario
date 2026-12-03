using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for managing internal store credit accounts and collecting customer installments.
/// </summary>
public interface IStoreCreditService
{
    /// <summary>Creates a standalone store credit account (for example, migrating an existing customer balance).</summary>
    StoreCreditAccountDto CreateManualCredit(CreateStoreCreditRequest request);

    /// <summary>Registers a partial or full installment against an open store credit account.</summary>
    StoreCreditPaymentDto RegisterPayment(RegisterStoreCreditPaymentRequest request);

    /// <summary>Cancels an open store credit account with an audit reason (administrator only).</summary>
    StoreCreditAccountDto CancelCredit(int accountId, string reason);

    /// <summary>Returns store credit accounts matching optional status, overdue, and search filters.</summary>
    IReadOnlyList<StoreCreditAccountDto> GetAccounts(StoreCreditFilter? filter = null);

    /// <summary>Returns the chronological installment history for a specific credit account.</summary>
    IReadOnlyList<StoreCreditPaymentDto> GetPayments(int accountId);

    /// <summary>Computes live portfolio KPIs (open balance, overdue count, total collected).</summary>
    StoreCreditSummaryDto GetSummary();

    /// <summary>Returns the count of currently open store credit accounts for sidebar badges.</summary>
    int GetOpenCount();
}
