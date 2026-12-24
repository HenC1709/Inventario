using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for persisting customers, owner-governed credit lines, authorization requests,
/// credit sale catalog items, and append-only credit governance audit logs.
/// </summary>
public interface ICustomerCreditRepository
{
    IEnumerable<Customer> GetAllCustomers();
    Customer? GetCustomerById(int id);
    Customer? GetCustomerByCanonicalDocument(string canonicalDocument);
    void AddCustomer(Customer customer);
    void UpdateCustomer(Customer customer);

    IEnumerable<CustomerCreditLine> GetAllCreditLines();
    CustomerCreditLine? GetCreditLineByCustomerId(int customerId);
    CustomerCreditLine? GetCreditLineById(int id);
    void AddCreditLine(CustomerCreditLine line);
    void UpdateCreditLine(CustomerCreditLine line);

    IEnumerable<CreditAuthorizationRequest> GetRequests(CreditRequestStatus? status = null, int? customerId = null);
    CreditAuthorizationRequest? GetRequestById(int id);
    CreditAuthorizationRequest? GetPendingRequestByCustomerId(int customerId);
    void AddRequest(CreditAuthorizationRequest request);
    void UpdateRequest(CreditAuthorizationRequest request);

    void AddSaleItems(IEnumerable<StoreCreditSaleItem> items);
    IReadOnlyList<StoreCreditSaleItem> GetSaleItemsByAccountId(int storeCreditAccountId);
    IReadOnlyList<StoreCreditSaleItem> GetAllSaleItems() => Array.Empty<StoreCreditSaleItem>();

    void AddGovernanceAuditLog(CreditGovernanceAuditLog log);
    IReadOnlyList<CreditGovernanceAuditLog> GetGovernanceAuditLogs(int? customerId = null, DateTime? fromUtc = null, DateTime? toUtc = null);

    /// <summary>Batch-updates credit lines, pending authorization requests, and credit sale items during currency re-denomination.</summary>
    void UpdateCurrencyAmountsRange(
        IEnumerable<CustomerCreditLine> creditLines,
        IEnumerable<CreditAuthorizationRequest> pendingRequests,
        IEnumerable<StoreCreditSaleItem> saleItems) { }
}
