using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Application service orchestrating internal store credit accounts, customer installments,
/// overdue tracking, and role-gated cancellations.
/// </summary>
public class StoreCreditManager : IStoreCreditService
{
    private readonly IStoreCreditRepository _creditRepository;
    private readonly IAuthService? _authService;
    private readonly IUnitOfWork? _unitOfWork;
    private readonly ISettingsService? _settingsService;
    private readonly IDispatchRepository? _dispatchRepository;

    /// <summary>Initializes a new instance of <see cref="StoreCreditManager"/>.</summary>
    public StoreCreditManager(
        IStoreCreditRepository creditRepository,
        IAuthService? authService = null,
        IUnitOfWork? unitOfWork = null,
        ISettingsService? settingsService = null,
        IDispatchRepository? dispatchRepository = null)
    {
        _creditRepository = creditRepository ?? throw new ArgumentNullException(nameof(creditRepository));
        _authService = authService;
        _unitOfWork = unitOfWork;
        _settingsService = settingsService;
        _dispatchRepository = dispatchRepository;
    }

    /// <inheritdoc />
    public StoreCreditAccountDto CreateManualCredit(CreateStoreCreditRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "registrar créditos propios");

        var (actorGuid, actorName) = ResolveCurrentActorIdentity();
        var summary = string.IsNullOrWhiteSpace(request.ProductSummary)
            ? "Crédito manual de tienda"
            : request.ProductSummary.Trim();

        var account = new StoreCreditAccount(
            customerName: request.CustomerName,
            originalAmount: request.OriginalAmount,
            productSummary: summary,
            movementId: null,
            dispatchId: null,
            customerDocument: request.CustomerDocument,
            customerPhone: request.CustomerPhone,
            dueDate: null,
            notes: request.Notes,
            createdByGuid: actorGuid,
            createdByName: actorName,
            currencyCode: ResolveActiveCurrency(),
            installmentCount: request.InstallmentCount,
            installmentFrequency: request.InstallmentFrequency);

        _creditRepository.AddAccount(account);
        return ToAccountDto(account);
    }

    /// <inheritdoc />
    public StoreCreditPaymentDto RegisterPayment(RegisterStoreCreditPaymentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "registrar abonos de cartera");

        if (request.PaymentMethod == PaymentMethodType.StoreCredit)
            throw new ArgumentException("No se puede registrar un abono usando Crédito propio como medio de pago.", nameof(request));

        return ExecuteInTransaction(() =>
        {
            var account = GetRequiredAccount(request.StoreCreditAccountId);
            var now = DateTime.Now;
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();

            account.ApplyPayment(request.Amount, now);
            var paymentCurrency = string.IsNullOrWhiteSpace(account.CurrencyCode)
                ? ResolveActiveCurrency()
                : account.CurrencyCode;
            var payment = new StoreCreditPayment(
                account.Id,
                request.Amount,
                request.PaymentMethod,
                request.ReferenceCode,
                request.Notes,
                actorGuid,
                actorName,
                now,
                paymentCurrency);

            _creditRepository.AddPayment(payment);
            _creditRepository.UpdateAccount(account);
            return ToPaymentDto(payment);
        });
    }

    /// <inheritdoc />
    public StoreCreditAccountDto CancelCredit(int accountId, string reason)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanCancelStoreCredit, "anular créditos propios");

        return ExecuteInTransaction(() =>
        {
            var account = GetRequiredAccount(accountId);

            if (account.DispatchId.HasValue)
            {
                var linkedDispatch = _dispatchRepository?.GetById(account.DispatchId.Value);
                if (linkedDispatch == null || linkedDispatch.Status is not (DispatchStatus.Stopped or DispatchStatus.Returned))
                {
                    throw new InvalidOperationException(
                        $"Este crédito está vinculado al envío #ENV-{account.DispatchId.Value:0000}. Detenga o registre la devolución desde el módulo Envíos para mantener sincronizados stock y cartera.");
                }
            }

            account.Cancel(reason);
            _creditRepository.UpdateAccount(account);
            return ToAccountDto(account);
        });
    }

    /// <inheritdoc />
    public IReadOnlyList<StoreCreditAccountDto> GetAccounts(StoreCreditFilter? filter = null)
    {
        IEnumerable<StoreCreditAccount> query = _creditRepository.GetAllAccounts();

        if (filter != null)
        {
            if (filter.OverdueOnly)
            {
                var today = DateTime.Today;
                query = query.Where(a => a.Status == StoreCreditStatus.Open
                    && a.DueDate.HasValue
                    && a.DueDate.Value.Date < today);
            }
            else if (filter.Status.HasValue)
            {
                query = query.Where(a => a.Status == filter.Status.Value);
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
            {
                var term = filter.SearchTerm.Trim();
                query = query.Where(a =>
                    a.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || a.CustomerDocument.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || a.CustomerPhone.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || a.ProductSummary.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || a.Notes.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || $"#CR-{a.Id:0000}".Contains(term, StringComparison.OrdinalIgnoreCase));
            }
        }

        return query
            .OrderByDescending(a => a.Status == StoreCreditStatus.Open)
            .ThenByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Select(ToAccountDto)
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<StoreCreditPaymentDto> GetPayments(int accountId)
    {
        if (accountId <= 0)
            return Array.Empty<StoreCreditPaymentDto>();

        return _creditRepository.GetPaymentsByAccountId(accountId)
            .OrderByDescending(p => p.Date)
            .ThenByDescending(p => p.Id)
            .Select(ToPaymentDto)
            .ToList();
    }

    /// <inheritdoc />
    public StoreCreditSummaryDto GetSummary()
    {
        var accounts = _creditRepository.GetAllAccounts().ToList();
        var today = DateTime.Today;

        var openAccounts = accounts.Where(a => a.Status == StoreCreditStatus.Open).ToList();
        var overdueCount = openAccounts.Count(a => a.DueDate.HasValue && a.DueDate.Value.Date < today);
        var paidCount = accounts.Count(a => a.Status == StoreCreditStatus.Paid);
        var receivable = openAccounts.Sum(a => a.RemainingBalance);
        var collected = accounts.Where(a => a.Status != StoreCreditStatus.Cancelled).Sum(a => a.PaidAmount);

        return new StoreCreditSummaryDto(
            openAccounts.Count,
            overdueCount,
            paidCount,
            receivable,
            collected);
    }

    /// <inheritdoc />
    public int GetOpenCount() =>
        _creditRepository.GetAllAccounts().Count(a => a.Status == StoreCreditStatus.Open);

    private string ResolveActiveCurrency() =>
        _settingsService?.GetSettings().CurrencyCode ?? "USD";

    private T ExecuteInTransaction<T>(Func<T> work) =>
        _unitOfWork != null ? _unitOfWork.ExecuteInTransaction(work) : work();

    private StoreCreditAccount GetRequiredAccount(int accountId)
    {
        if (accountId <= 0)
            throw new ArgumentOutOfRangeException(nameof(accountId), "El identificador del crédito debe ser mayor a cero.");

        return _creditRepository.GetAccountById(accountId)
            ?? throw new ArgumentException("La cuenta de crédito especificada no existe.", nameof(accountId));
    }

    private (Guid? ActorGuid, string ActorName) ResolveCurrentActorIdentity()
    {
        var user = _authService?.CurrentUser;
        if (user == null)
            return (null, "Sistema");

        var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName;
        return (user.UserGuid, name);
    }

    private static StoreCreditAccountDto ToAccountDto(StoreCreditAccount account)
    {
        return new StoreCreditAccountDto(
            account.Id,
            account.CustomerName,
            account.CustomerDocument,
            account.CustomerPhone,
            account.MovementId,
            account.DispatchId,
            account.ProductSummary,
            account.OriginalAmount,
            account.PaidAmount,
            account.RemainingBalance,
            account.Status,
            account.CreatedAt,
            account.DueDate,
            account.UpdatedAt,
            account.Notes,
            account.CreatedByGuid,
            account.CreatedByName,
            account.InstallmentCount,
            account.InstallmentFrequency);
    }

    private static StoreCreditPaymentDto ToPaymentDto(StoreCreditPayment payment)
    {
        return new StoreCreditPaymentDto(
            payment.Id,
            payment.StoreCreditAccountId,
            payment.Date,
            payment.Amount,
            payment.PaymentMethod,
            payment.ReferenceCode,
            payment.Notes,
            payment.ReceivedByGuid,
            payment.ReceivedByName);
    }
}
