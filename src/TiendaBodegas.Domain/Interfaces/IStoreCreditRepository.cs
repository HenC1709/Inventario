using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for persisting internal store credit accounts and customer installments.
/// </summary>
public interface IStoreCreditRepository
{
    /// <summary>Returns all store credit accounts ordered from newest to oldest.</summary>
    IEnumerable<StoreCreditAccount> GetAllAccounts();

    /// <summary>Finds a store credit account by its identifier.</summary>
    StoreCreditAccount? GetAccountById(int id);

    /// <summary>Finds a store credit account linked to a specific dispatch order, if any.</summary>
    StoreCreditAccount? GetAccountByDispatchId(int dispatchId);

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

    /// <summary>Batch-updates credit accounts and installment payments during currency re-denomination.</summary>
    void UpdateCurrencyAmountsRange(IEnumerable<StoreCreditAccount> accounts, IEnumerable<StoreCreditPayment> payments) { }
}
