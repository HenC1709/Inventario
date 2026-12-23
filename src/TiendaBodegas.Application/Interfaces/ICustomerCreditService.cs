using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Authoritative application service governing customer credit identities, owner-only credit lines,
/// authorization requests, next-day scheduled limit increases, owner financing settings,
/// and transactional catalog-priced credit sales.
/// </summary>
public interface ICustomerCreditService
{
    /// <summary>Looks up a customer credit profile by document type and number, applying due scheduled limit increases.</summary>
    CustomerCreditProfileDto? LookupCustomerByDocument(CustomerDocumentType documentType, string documentNumber);

    /// <summary>Looks up a customer credit profile by canonical document string (e.g. <c>CC 1020304050</c>).</summary>
    CustomerCreditProfileDto? LookupCustomerByCanonicalDocument(string canonicalDocument);

    /// <summary>Lists all registered customers with their current credit line utilization and delinquency status.</summary>
    IReadOnlyList<CustomerCreditProfileDto> GetAllCustomerProfiles(string? search = null);

    /// <summary>Registers a new customer or updates contact details for an existing customer (available to employees and owner).</summary>
    CustomerCreditProfileDto RegisterOrUpdateCustomer(RegisterCustomerRequest request);

    /// <summary>Submits a pending credit authorization or limit-increase request (prevents duplicates).</summary>
    CreditAuthorizationRequestDto SubmitAuthorizationRequest(SubmitCreditAuthorizationRequest request);

    /// <summary>Lists authorization requests, optionally filtered by status.</summary>
    IReadOnlyList<CreditAuthorizationRequestDto> GetAuthorizationRequests(CreditRequestStatus? status = null);

    /// <summary>Owner-only: approves a pending request (initial approval is immediate; limit increase takes effect next business day).</summary>
    CustomerCreditProfileDto ApproveRequest(ApproveCreditRequestCommand command);

    /// <summary>Owner-only: rejects a pending authorization or limit-increase request.</summary>
    CreditAuthorizationRequestDto RejectRequest(RejectCreditRequestCommand command);

    /// <summary>Owner-only: authorizes a new credit line, schedules a limit increase for next business day, or immediately reduces a limit.</summary>
    CustomerCreditProfileDto OwnerSetCreditLimit(OwnerSetCreditLimitCommand command);

    /// <summary>Owner-only: immediately suspends a customer's credit line without altering existing obligations.</summary>
    CustomerCreditProfileDto SuspendCreditLine(SuspendCreditLineCommand command);

    /// <summary>Owner-only: reactivates a previously suspended credit line.</summary>
    CustomerCreditProfileDto ReactivateCreditLine(ReactivateCreditLineCommand command);

    /// <summary>Owner-only: updates store credit financing percentage, legal annual rate cap, grace days, and business time zone.</summary>
    void UpdateCreditFinancingSettings(UpdateCreditFinancingSettingsCommand command);

    /// <summary>Computes a live non-persisted preview of a catalog-backed credit sale and remaining limit.</summary>
    CreditSalePreviewDto PreviewAuthorizedCreditSale(CreditSalePreviewRequest request);

    /// <summary>Atomically validates authorization, cupo, delinquency, stock, and owner financing to create a credit sale.</summary>
    StoreCreditAccountDto CreateAuthorizedCreditSale(CreateAuthorizedCreditSaleRequest request);

    /// <summary>
    /// Validates and computes financing/credit-line eligibility for external credit workflows (such as Dispatches)
    /// inside an already active transaction, preventing bypass of owner credit authorization.
    /// </summary>
    AuthorizedCreditValidationResult ValidateAndReserveForExternalCredit(
        string canonicalDocument,
        decimal subtotalAmount,
        int installmentCount,
        InstallmentFrequency frequency,
        string currencyCode,
        string sourceWorkflow);

    /// <summary>Records an explicit unauthorized operation attempt in the persistent credit governance audit trail.</summary>
    void RecordUnauthorizedAttempt(string actionDescription, int? customerId = null, string notes = "");

    /// <summary>Returns credit governance audit logs ordered newest first.</summary>
    IReadOnlyList<CreditGovernanceAuditLogDto> GetGovernanceAuditLogs(int? customerId = null, DateTime? fromUtc = null, DateTime? toUtc = null);

    /// <summary>Returns the set of product identifiers that represent pre-assembled market combos.</summary>
    IReadOnlySet<int> GetComboProductIds();
}
