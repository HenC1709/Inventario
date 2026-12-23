using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for persisting internal store credit accounts and customer installments.
/// </summary>
public interface IStoreCreditRepository
{
    /// <summary>Returns all store credit accounts ordered from newest to oldest.</summary>
    IEnumerable<StoreCreditAccount> GetAllAccounts();

    /// <summary>Counts store credit accounts currently in the given status without loading full rows.</summary>
    int CountAccountsByStatus(StoreCreditStatus status) => GetAllAccounts().Count(a => a.Status == status);

    /// <summary>Finds a store credit account by its identifier.</summary>
    StoreCreditAccount? GetAccountById(int id);

    /// <summary>Finds a store credit account linked to a specific dispatch order, if any.</summary>
    StoreCreditAccount? GetAccountByDispatchId(int dispatchId);

    /// <summary>Finds an existing store credit account by its unique idempotency operation identifier.</summary>
    StoreCreditAccount? GetAccountByOperationId(string operationId) =>
        string.IsNullOrWhiteSpace(operationId)
            ? null
            : GetAllAccounts().FirstOrDefault(a => string.Equals(a.OperationId, operationId.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns all open store credit accounts belonging to the specified customer identity or canonical document.</summary>
    IReadOnlyList<StoreCreditAccount> GetOpenAccountsByCustomer(int customerId, string canonicalDocument) =>
        GetAllAccounts()
            .Where(a => a.Status == StoreCreditStatus.Open
                && ((customerId > 0 && a.CustomerId == customerId)
                    || (!string.IsNullOrWhiteSpace(canonicalDocument)
                        && string.Equals(a.CustomerDocument, canonicalDocument, StringComparison.OrdinalIgnoreCase))))
            .ToList();

    /// <summary>Returns whether any store credit account references the specified stock movement identifier.</summary>
    bool ExistsAccountByMovementId(int movementId) =>
        GetAllAccounts().Any(a => a.MovementId == movementId);

    /// <summary>Persists a new store credit account and assigns its generated identifier.</summary>
    void AddAccount(StoreCreditAccount account);

    /// <summary>Updates the paid amount, status, notes, and timestamp of an existing credit account.</summary>
    void UpdateAccount(StoreCreditAccount account);

    /// <summary>Returns all installments registered for a given credit account.</summary>
    IEnumerable<StoreCreditPayment> GetPaymentsByAccountId(int accountId);

    /// <summary>Returns all installments across every store credit account.</summary>
    IEnumerable<StoreCreditPayment> GetAllPayments();

    /// <summary>Persists a new installment payment and assigns its generated identifier.</summary>
    void AddPayment(StoreCreditPayment payment);

    /// <summary>Finds a single installment or compensating entry by identifier.</summary>
    StoreCreditPayment? GetPaymentById(int paymentId) =>
        GetAllPayments().FirstOrDefault(p => p.Id == paymentId);

    /// <summary>Finds an existing payment matching the supplied idempotency operation identifier.</summary>
    StoreCreditPayment? GetPaymentByOperationId(string operationId) =>
        string.IsNullOrWhiteSpace(operationId)
            ? null
            : GetAllPayments().FirstOrDefault(p => string.Equals(p.OperationId, operationId.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns whether a compensating reversal has already been recorded for the given payment.</summary>
    bool HasReversalForPayment(int paymentId) =>
        GetAllPayments().Any(p => p.ReversedPaymentId == paymentId);

    /// <summary>Appends an immutable financial audit entry for a store credit operation.</summary>
    void AddAuditEntry(StoreCreditAuditEntry entry) { }

    /// <summary>Returns all financial audit entries for a specific store credit account.</summary>
    IEnumerable<StoreCreditAuditEntry> GetAuditEntriesByAccountId(int accountId) =>
        Array.Empty<StoreCreditAuditEntry>();

    /// <summary>Returns all persisted store credit audit entries ordered newest first.</summary>
    IEnumerable<StoreCreditAuditEntry> GetAllAuditEntries() =>
        Array.Empty<StoreCreditAuditEntry>();

    /// <summary>Finds an existing audit entry by its unique transaction identifier for idempotency checks.</summary>
    StoreCreditAuditEntry? GetAuditEntryByTransactionId(string transactionId) =>
        string.IsNullOrWhiteSpace(transactionId)
            ? null
            : GetAllAuditEntries().FirstOrDefault(e => string.Equals(e.TransactionId, transactionId.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Links a deducted exit movement to the manual store credit account that created it.</summary>
    void AddStockMovementLink(int storeCreditAccountId, int exitMovementId, int productId, int quantity) { }

    /// <summary>Returns all deducted stock movement links associated with a store credit account.</summary>
    IReadOnlyList<StoreCreditStockMovementLink> GetStockMovementLinksByAccountId(int storeCreditAccountId) =>
        Array.Empty<StoreCreditStockMovementLink>();

    /// <summary>Returns all exit movement identifiers associated with cancelled store credit accounts.</summary>
    IReadOnlySet<int> GetCancelledSaleMovementIds()
    {
        var excluded = new HashSet<int>();
        foreach (var account in GetAllAccounts())
        {
            if (account.Status != StoreCreditStatus.Cancelled)
                continue;

            if (account.MovementId.HasValue && account.MovementId.Value > 0)
                excluded.Add(account.MovementId.Value);

            foreach (var link in GetStockMovementLinksByAccountId(account.Id))
            {
                if (link.ExitMovementId > 0)
                    excluded.Add(link.ExitMovementId);
            }
        }

        return excluded;
    }

    /// <summary>Marks a stock movement link as restored with its compensating entry movement identifier.</summary>
    bool TryMarkStockMovementRestored(int linkId, int restoredMovementId, DateTime restoredAt) => false;

    /// <summary>Batch-updates credit accounts and installment payments during currency re-denomination.</summary>
    void UpdateCurrencyAmountsRange(IEnumerable<StoreCreditAccount> accounts, IEnumerable<StoreCreditPayment> payments) { }
}
