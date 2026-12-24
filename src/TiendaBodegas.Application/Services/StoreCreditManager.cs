using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Application service orchestrating internal store credit accounts, customer installments,
/// settlement receipts, compensating reversals, overdue tracking, and role-gated cancellations.
/// </summary>
public class StoreCreditManager : IStoreCreditService
{
    private static readonly TimeSpan ImmediateDuplicateWindow = TimeSpan.FromSeconds(5);

    private readonly IStoreCreditRepository _creditRepository;
    private readonly IAuthService? _authService;
    private readonly IUnitOfWork? _unitOfWork;
    private readonly ISettingsService? _settingsService;
    private readonly IDispatchRepository? _dispatchRepository;
    private readonly IQrSigningKeyProvider? _signingKeyProvider;
    private readonly IProductRepository? _productRepository;
    private readonly IStockMovementRepository? _movementRepository;
    private readonly ICustomerCreditService? _customerCreditService;

    /// <summary>Initializes a new instance of <see cref="StoreCreditManager"/>.</summary>
    public StoreCreditManager(
        IStoreCreditRepository creditRepository,
        IAuthService? authService = null,
        IUnitOfWork? unitOfWork = null,
        ISettingsService? settingsService = null,
        IDispatchRepository? dispatchRepository = null,
        IQrSigningKeyProvider? signingKeyProvider = null,
        IProductRepository? productRepository = null,
        IStockMovementRepository? movementRepository = null,
        ICustomerCreditService? customerCreditService = null)
    {
        _creditRepository = creditRepository ?? throw new ArgumentNullException(nameof(creditRepository));
        _authService = authService;
        _unitOfWork = unitOfWork;
        _settingsService = settingsService;
        _dispatchRepository = dispatchRepository;
        _signingKeyProvider = signingKeyProvider;
        _productRepository = productRepository;
        _movementRepository = movementRepository;
        _customerCreditService = customerCreditService;
    }

    /// <inheritdoc />
    public StoreCreditAccountDto CreateManualCredit(CreateStoreCreditRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            RolePermissions.EnsureOwner(_authService, "registrar créditos manuales de saldo");
        }
        catch (InvalidOperationException)
        {
            _customerCreditService?.RecordUnauthorizedAttempt(
                "registrar crédito manual de saldo",
                notes: $"Cliente: {request.CustomerName} ({request.CustomerDocument}), monto: {request.OriginalAmount}");
            throw;
        }

        return ExecuteInTransaction(() =>
        {
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var summary = string.IsNullOrWhiteSpace(request.ProductSummary)
                ? "Crédito manual de tienda"
                : request.ProductSummary.Trim();
            var activeCurrency = ResolveActiveCurrency();

            var validatedItems = ValidateAndPrepareProductItems(request.Items);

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
                currencyCode: activeCurrency,
                installmentCount: request.InstallmentCount,
                installmentFrequency: request.InstallmentFrequency,
                isLegacyManual: true);

            _creditRepository.AddAccount(account);

            if (validatedItems.Count > 0)
            {
                var movementNotes = string.IsNullOrWhiteSpace(account.Notes)
                    ? $"Salida por crédito propio #CR-{account.Id:0000} · {account.CustomerName}"
                    : $"Salida por crédito propio #CR-{account.Id:0000} · {account.CustomerName} · {account.Notes}";

                foreach (var (product, quantity) in validatedItems)
                {
                    var exitMovement = new StockMovement(
                        productId: product.Id,
                        quantity: quantity,
                        movementType: MovementType.Exit,
                        notes: movementNotes,
                        date: account.CreatedAt,
                        performedByGuid: actorGuid,
                        performedByName: actorName,
                        paymentMethod: PaymentMethodType.StoreCredit,
                        paymentReference: $"#CR-{account.Id:0000}",
                        customerName: account.CustomerName,
                        unitPrice: product.SalePrice,
                        currencyCode: activeCurrency,
                        productSku: product.SKU,
                        originType: MovementOriginType.Standard);
                    _movementRepository!.Add(exitMovement);
                    _creditRepository.AddStockMovementLink(account.Id, exitMovement.Id, product.Id, quantity);
                }
            }

            _creditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                transactionId: $"OP-CRT-{Guid.NewGuid():N}",
                storeCreditAccountId: account.Id,
                paymentId: null,
                eventType: "Creation",
                occurredAt: account.CreatedAt,
                actorGuid: actorGuid,
                actorName: actorName,
                previousBalance: 0m,
                newBalance: account.RemainingBalance,
                amount: account.OriginalAmount,
                paymentMethod: PaymentMethodType.StoreCredit,
                previousStatus: StoreCreditStatus.Open,
                newStatus: account.Status,
                receiptReference: $"#CR-{account.Id:0000}",
                notes: string.IsNullOrWhiteSpace(account.Notes) ? account.ProductSummary : account.Notes,
                currencyCode: activeCurrency));

            return ToAccountDto(account);
        });
    }

    /// <inheritdoc />
    public StoreCreditPaymentDto RegisterPayment(RegisterStoreCreditPaymentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "registrar abonos de cartera");

        ValidateInstallmentPaymentMethod(request.PaymentMethod, nameof(request));

        if (request.Amount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "El monto del abono debe ser mayor a cero.");

        return ExecuteInTransaction(() =>
        {
            var explicitOperationId = string.IsNullOrWhiteSpace(request.OperationId)
                ? null
                : request.OperationId.Trim();

            if (explicitOperationId != null && _creditRepository.GetPaymentByOperationId(explicitOperationId) != null)
                throw new InvalidOperationException("Este pago ya fue registrado anteriormente (operación duplicada).");

            var account = GetRequiredAccount(request.StoreCreditAccountId);
            var paymentCurrency = string.IsNullOrWhiteSpace(account.CurrencyCode)
                ? ResolveActiveCurrency()
                : account.CurrencyCode;
            var normalizedAmount = PaymentMethodCatalog.NormalizeMonetaryAmount(request.Amount, paymentCurrency);
            if (normalizedAmount <= 0m)
                throw new ArgumentOutOfRangeException(nameof(request), "El monto del abono debe ser mayor a cero.");

            var existingPayments = _creditRepository.GetPaymentsByAccountId(account.Id).ToList();
            var reversedIds = GetReversedPaymentIds(existingPayments);
            var now = DateTime.Now;

            EnsureNotDuplicatePayment(request, normalizedAmount, existingPayments, reversedIds, explicitOperationId, now);

            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var previousBalance = account.RemainingBalance;
            var previousStatus = account.Status;

            var applied = account.ApplyPayment(normalizedAmount, request.OverpaymentHandling, now);

            var resolvedOperationId = explicitOperationId ?? $"OP-{Guid.NewGuid():N}";
            var receiptCode = applied.SettledNow
                ? BuildReceiptCode(account.Id, resolvedOperationId)
                : string.Empty;

            var enrichedNotes = BuildPaymentNotes(request.Notes, applied, request.OverpaymentHandling);
            var entryKind = applied.SettledNow
                ? StoreCreditPaymentKind.Settlement
                : StoreCreditPaymentKind.Installment;

            var payment = new StoreCreditPayment(
                storeCreditAccountId: account.Id,
                amount: applied.AppliedAmount,
                paymentMethod: request.PaymentMethod,
                referenceCode: request.ReferenceCode,
                notes: enrichedNotes,
                receivedByGuid: actorGuid,
                receivedByName: actorName,
                date: now,
                currencyCode: paymentCurrency,
                entryKind: entryKind,
                operationId: resolvedOperationId,
                receiptCode: receiptCode,
                tenderedAmount: normalizedAmount,
                excessAmount: applied.ExcessAmount,
                overpaymentMode: request.OverpaymentHandling);

            _creditRepository.AddPayment(payment);
            _creditRepository.UpdateAccount(account);

            _creditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                transactionId: resolvedOperationId,
                storeCreditAccountId: account.Id,
                paymentId: payment.Id,
                eventType: applied.SettledNow ? "Settlement" : "Payment",
                occurredAt: now,
                actorGuid: actorGuid,
                actorName: actorName,
                previousBalance: previousBalance,
                newBalance: account.RemainingBalance,
                amount: applied.AppliedAmount,
                paymentMethod: request.PaymentMethod,
                previousStatus: previousStatus,
                newStatus: account.Status,
                receiptReference: receiptCode,
                notes: enrichedNotes,
                currencyCode: paymentCurrency));

            return ToPaymentDto(payment, isReversed: false);
        });
    }

    /// <inheritdoc />
    public StoreCreditPaymentDto ReversePayment(ReverseStoreCreditPaymentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanCancelStoreCredit, "revertir abonos de créditos propios");

        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new ArgumentException("Indique el motivo de la reversión del abono.", nameof(request));

        return ExecuteInTransaction(() =>
        {
            var explicitOperationId = string.IsNullOrWhiteSpace(request.OperationId)
                ? null
                : request.OperationId.Trim();

            if (explicitOperationId != null && _creditRepository.GetPaymentByOperationId(explicitOperationId) != null)
                throw new InvalidOperationException("Esta reversión ya fue registrada anteriormente (operación duplicada).");

            var account = GetRequiredAccount(request.StoreCreditAccountId);
            if (account.Status == StoreCreditStatus.Cancelled)
                throw new InvalidOperationException("No se pueden revertir abonos sobre un crédito anulado.");

            var original = _creditRepository.GetPaymentById(request.PaymentId)
                ?? throw new ArgumentException("El abono especificado no existe.", nameof(request));

            if (original.StoreCreditAccountId != account.Id)
                throw new ArgumentException("El abono especificado no pertenece a esta cuenta de crédito.", nameof(request));

            if (original.Amount <= 0m || original.EntryKind is StoreCreditPaymentKind.Reversal or StoreCreditPaymentKind.Refund)
                throw new InvalidOperationException("No se puede revertir un movimiento compensatorio o reembolso.");

            if (_creditRepository.HasReversalForPayment(original.Id))
                throw new InvalidOperationException("Este abono ya fue revertido anteriormente.");

            var creditBalanceDelta = original.OverpaymentMode == OverpaymentHandlingMode.CreditBalance && original.ExcessAmount > 0m
                ? -original.ExcessAmount
                : 0m;

            if (creditBalanceDelta < 0m && account.CustomerCreditBalance + creditBalanceDelta < 0m)
            {
                throw new InvalidOperationException(
                    "No se puede revertir este abono porque el saldo a favor generado por su excedente ya fue utilizado o devuelto.");
            }

            var currency = ResolveAccountCurrency(account);
            StoreCreditAccount? sourceAccount = null;
            if (original.SourceStoreCreditAccountId.HasValue)
            {
                sourceAccount = GetRequiredAccount(original.SourceStoreCreditAccountId.Value);
                if (sourceAccount.Status == StoreCreditStatus.Cancelled)
                {
                    throw new InvalidOperationException(
                        $"No se puede revertir este abono porque la cuenta origen #CR-{sourceAccount.Id:0000} del saldo a favor está anulada.");
                }

                var sourceCurrency = ResolveAccountCurrency(sourceAccount);
                if (!string.Equals(sourceCurrency, currency, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"No se puede restaurar saldo a favor entre cuentas con monedas distintas ({currency} vs {sourceCurrency}).");
                }
            }

            var now = DateTime.Now;
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var previousBalance = account.RemainingBalance;
            var previousStatus = account.Status;
            var resolvedOperationId = explicitOperationId ?? $"OP-REV-{Guid.NewGuid():N}";

            var reversal = StoreCreditPayment.CreateReversal(
                originalPayment: original,
                reason: request.Reason,
                receivedByGuid: actorGuid,
                receivedByName: actorName,
                date: now,
                operationId: resolvedOperationId);

            _creditRepository.AddPayment(reversal);

            // Recompute net paid strictly from the append-only payment ledger so balance stays reconciled.
            var ledgerPayments = _creditRepository.GetPaymentsByAccountId(account.Id).ToList();
            var recalculatedPaid = ledgerPayments.Sum(p => p.Amount);

            var reactivated = account.ApplyLedgerRecalculation(recalculatedPaid, creditBalanceDelta, now);
            _creditRepository.UpdateAccount(account);

            if (sourceAccount != null)
            {
                var prevSourceCredit = sourceAccount.CustomerCreditBalance;
                sourceAccount.RestoreCustomerCreditBalance(original.Amount, now);
                _creditRepository.UpdateAccount(sourceAccount);

                _creditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                    transactionId: $"{resolvedOperationId}-SRCREST",
                    storeCreditAccountId: sourceAccount.Id,
                    paymentId: reversal.Id,
                    eventType: "CreditBalanceRestored",
                    occurredAt: now,
                    actorGuid: actorGuid,
                    actorName: actorName,
                    previousBalance: prevSourceCredit,
                    newBalance: sourceAccount.CustomerCreditBalance,
                    amount: original.Amount,
                    paymentMethod: null,
                    previousStatus: sourceAccount.Status,
                    newStatus: sourceAccount.Status,
                    receiptReference: $"#CR-{account.Id:0000}",
                    notes: $"Saldo a favor restaurado por reversión de abono #{original.Id:0000} en #CR-{account.Id:0000}: {request.Reason.Trim()}",
                    currencyCode: currency));
            }

            _creditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                transactionId: resolvedOperationId,
                storeCreditAccountId: account.Id,
                paymentId: reversal.Id,
                eventType: reactivated ? "Reactivation" : "Reversal",
                occurredAt: now,
                actorGuid: actorGuid,
                actorName: actorName,
                previousBalance: previousBalance,
                newBalance: account.RemainingBalance,
                amount: reversal.Amount,
                paymentMethod: original.IsCreditBalanceTransfer ? null : original.PaymentMethod,
                previousStatus: previousStatus,
                newStatus: account.Status,
                receiptReference: reversal.ReferenceCode,
                notes: reversal.Notes,
                currencyCode: currency));

            return ToPaymentDto(reversal, isReversed: false);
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

            var previousBalance = account.RemainingBalance;
            var previousStatus = account.Status;
            var now = DateTime.Now;
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();

            account.Cancel(reason, now);
            _creditRepository.UpdateAccount(account);

            var currency = string.IsNullOrWhiteSpace(account.CurrencyCode)
                ? ResolveActiveCurrency()
                : account.CurrencyCode;

            var restoredUnits = RestoreManualCreditStockOnCancellation(
                account,
                reason.Trim(),
                now,
                actorGuid,
                actorName,
                currency);

            var cancellationNotes = restoredUnits > 0
                ? $"Anulado: {reason.Trim()} · Stock reintegrado ({restoredUnits} u.)"
                : $"Anulado: {reason.Trim()}";

            _creditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                transactionId: $"OP-CAN-{Guid.NewGuid():N}",
                storeCreditAccountId: account.Id,
                paymentId: null,
                eventType: "Cancellation",
                occurredAt: now,
                actorGuid: actorGuid,
                actorName: actorName,
                previousBalance: previousBalance,
                newBalance: account.RemainingBalance,
                amount: 0m,
                paymentMethod: null,
                previousStatus: previousStatus,
                newStatus: account.Status,
                receiptReference: $"#CR-{account.Id:0000}",
                notes: cancellationNotes,
                currencyCode: currency));

            return ToAccountDto(account);
        });
    }

    private int RestoreManualCreditStockOnCancellation(
        StoreCreditAccount account,
        string trimmedReason,
        DateTime now,
        Guid? actorGuid,
        string actorName,
        string currency)
    {
        if (account.DispatchId.HasValue || account.MovementId.HasValue)
            return 0;

        var links = _creditRepository.GetStockMovementLinksByAccountId(account.Id);
        var pendingLinks = links.Where(l => !l.RestoredMovementId.HasValue).ToList();
        if (pendingLinks.Count == 0)
            return 0;

        if (_movementRepository == null)
        {
            throw new InvalidOperationException(
                "El servicio de inventario no está disponible para reintegrar el stock del crédito anulado.");
        }

        var folio = $"#CR-{account.Id:0000}";
        var restoreNotes = $"Reintegro por anulación de crédito {folio} · {account.CustomerName} · {trimmedReason}";
        var totalRestored = 0;

        foreach (var link in pendingLinks)
        {
            var product = _productRepository?.GetById(link.ProductId);
            var restoreMovement = new StockMovement(
                productId: link.ProductId,
                quantity: link.Quantity,
                movementType: MovementType.Entry,
                notes: restoreNotes,
                date: now,
                performedByGuid: actorGuid,
                performedByName: actorName,
                paymentMethod: PaymentMethodType.StoreCredit,
                paymentReference: folio,
                customerName: account.CustomerName,
                unitPrice: product?.SalePrice,
                currencyCode: currency,
                productSku: product?.SKU ?? string.Empty,
                originType: MovementOriginType.DispatchRestore);

            _movementRepository.Add(restoreMovement);

            if (!_creditRepository.TryMarkStockMovementRestored(link.Id, restoreMovement.Id, now))
                throw new InvalidOperationException("El stock asociado a este crédito ya fue reintegrado anteriormente.");

            totalRestored = checked(totalRestored + link.Quantity);
        }

        return totalRestored;
    }

    /// <inheritdoc />
    public StoreCreditAccountDto RefundCustomerCreditBalance(RefundCustomerCreditBalanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "devolver saldo a favor de créditos propios");

        ValidateInstallmentPaymentMethod(request.PaymentMethod, nameof(request), isRefund: true);

        return ExecuteInTransaction(() =>
        {
            var explicitOperationId = string.IsNullOrWhiteSpace(request.OperationId)
                ? null
                : request.OperationId.Trim();

            if (explicitOperationId != null && _creditRepository.GetAuditEntryByTransactionId(explicitOperationId) != null)
                throw new InvalidOperationException("Esta devolución de saldo a favor ya fue registrada anteriormente.");

            var account = GetRequiredAccount(request.StoreCreditAccountId);
            var currency = ResolveAccountCurrency(account);
            var normalizedAmount = PaymentMethodCatalog.NormalizeMonetaryAmount(request.Amount, currency);
            var previousCreditBalance = account.CustomerCreditBalance;
            var now = DateTime.Now;
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();

            var noteParts = new List<string> { $"Devolución de saldo a favor ({PaymentMethodCatalog.GetLabel(request.PaymentMethod)})" };
            if (request.PaymentMethod != PaymentMethodType.Cash && !string.IsNullOrWhiteSpace(request.ReferenceCode))
                noteParts.Add($"Ref: {request.ReferenceCode.Trim()}");
            if (!string.IsNullOrWhiteSpace(request.Notes))
                noteParts.Add(request.Notes.Trim());
            var refundNotes = string.Join(" · ", noteParts);

            if (explicitOperationId == null)
                EnsureNotDuplicateCreditBalanceRefund(account.Id, normalizedAmount, request.PaymentMethod, refundNotes, now);

            account.ConsumeCustomerCreditBalance(normalizedAmount, now);
            _creditRepository.UpdateAccount(account);

            _creditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                transactionId: explicitOperationId ?? $"OP-FAVREF-{Guid.NewGuid():N}",
                storeCreditAccountId: account.Id,
                paymentId: null,
                eventType: "CreditBalanceRefund",
                occurredAt: now,
                actorGuid: actorGuid,
                actorName: actorName,
                previousBalance: previousCreditBalance,
                newBalance: account.CustomerCreditBalance,
                amount: -normalizedAmount,
                paymentMethod: request.PaymentMethod,
                previousStatus: account.Status,
                newStatus: account.Status,
                receiptReference: $"#FAV-{account.Id:0000}",
                notes: refundNotes,
                currencyCode: currency));

            return ToAccountDto(account);
        });
    }

    /// <inheritdoc />
    public StoreCreditPaymentDto ApplyCustomerCreditBalanceToCredit(ApplyCustomerCreditBalanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "aplicar saldo a favor a otro crédito propio");

        if (request.SourceAccountId == request.TargetAccountId)
            throw new ArgumentException("El crédito origen y el crédito destino deben ser diferentes.", nameof(request));

        if (request.Amount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "El monto de saldo a favor a aplicar debe ser mayor a cero.");

        return ExecuteInTransaction(() =>
        {
            var explicitOperationId = string.IsNullOrWhiteSpace(request.OperationId)
                ? null
                : request.OperationId.Trim();

            if (explicitOperationId != null
                && (_creditRepository.GetPaymentByOperationId(explicitOperationId) != null
                    || _creditRepository.GetAuditEntryByTransactionId(explicitOperationId) != null))
            {
                throw new InvalidOperationException("Esta aplicación de saldo a favor ya fue registrada anteriormente.");
            }

            var source = GetRequiredAccount(request.SourceAccountId);
            var target = GetRequiredAccount(request.TargetAccountId);

            if (target.Status != StoreCreditStatus.Open)
                throw new InvalidOperationException("Solo se puede aplicar saldo a favor sobre un crédito activo.");

            if (!TryResolveCanonicalCustomerIdentity(source.CustomerDocument, out var sourceDocument)
                || !TryResolveCanonicalCustomerIdentity(target.CustomerDocument, out var targetDocument)
                || !string.Equals(sourceDocument, targetDocument, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Solo se puede aplicar saldo a favor entre créditos del mismo cliente con documento de identidad válido y coincidente.");
            }

            var sourceCurrency = ResolveAccountCurrency(source);
            var targetCurrency = ResolveAccountCurrency(target);
            if (!string.Equals(sourceCurrency, targetCurrency, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"No se puede aplicar saldo a favor entre créditos con monedas distintas ({sourceCurrency} vs {targetCurrency}).");
            }

            var normalizedAmount = PaymentMethodCatalog.NormalizeMonetaryAmount(request.Amount, targetCurrency);
            if (normalizedAmount <= 0m)
                throw new ArgumentOutOfRangeException(nameof(request), "El monto de saldo a favor a aplicar debe ser mayor a cero.");

            if (normalizedAmount > target.RemainingBalance)
                throw new InvalidOperationException("El monto a aplicar no puede superar el saldo pendiente del crédito destino.");

            var now = DateTime.Now;
            if (explicitOperationId == null)
                EnsureNotDuplicateCreditBalanceApplication(source.Id, target.Id, normalizedAmount, now);

            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var prevSourceCredit = source.CustomerCreditBalance;
            var prevTargetBalance = target.RemainingBalance;
            var prevTargetStatus = target.Status;

            source.ConsumeCustomerCreditBalance(normalizedAmount, now);
            var applied = target.ApplyPayment(normalizedAmount, OverpaymentHandlingMode.Reject, now);

            var resolvedOpId = explicitOperationId ?? $"OP-FAVAPP-{Guid.NewGuid():N}";
            var receiptCode = applied.SettledNow
                ? BuildReceiptCode(target.Id, resolvedOpId)
                : string.Empty;

            var noteParts = new List<string> { $"Aplicado desde saldo a favor de #CR-{source.Id:0000}" };
            if (!string.IsNullOrWhiteSpace(request.Notes))
                noteParts.Add(request.Notes.Trim());
            if (applied.SettledNow)
                noteParts.Add("Liquidación total del crédito");

            var payment = new StoreCreditPayment(
                storeCreditAccountId: target.Id,
                amount: applied.AppliedAmount,
                paymentMethod: PaymentMethodType.Cash,
                referenceCode: $"FAV-CR-{source.Id:0000}",
                notes: string.Join(" · ", noteParts),
                receivedByGuid: actorGuid,
                receivedByName: actorName,
                date: now,
                currencyCode: targetCurrency,
                entryKind: applied.SettledNow ? StoreCreditPaymentKind.Settlement : StoreCreditPaymentKind.Installment,
                operationId: resolvedOpId,
                receiptCode: receiptCode,
                tenderedAmount: applied.AppliedAmount,
                excessAmount: 0m,
                overpaymentMode: OverpaymentHandlingMode.Reject,
                sourceStoreCreditAccountId: source.Id);

            _creditRepository.AddPayment(payment);
            _creditRepository.UpdateAccount(source);
            _creditRepository.UpdateAccount(target);

            _creditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                transactionId: $"{resolvedOpId}-SRC",
                storeCreditAccountId: source.Id,
                paymentId: payment.Id,
                eventType: "CreditBalanceAppliedOut",
                occurredAt: now,
                actorGuid: actorGuid,
                actorName: actorName,
                previousBalance: prevSourceCredit,
                newBalance: source.CustomerCreditBalance,
                amount: -normalizedAmount,
                paymentMethod: null,
                previousStatus: source.Status,
                newStatus: source.Status,
                receiptReference: $"#CR-{target.Id:0000}",
                notes: $"Saldo a favor aplicado al crédito #CR-{target.Id:0000} (abono #{payment.Id:0000})",
                currencyCode: sourceCurrency));

            _creditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                transactionId: resolvedOpId,
                storeCreditAccountId: target.Id,
                paymentId: payment.Id,
                eventType: applied.SettledNow ? "Settlement" : "Payment",
                occurredAt: now,
                actorGuid: actorGuid,
                actorName: actorName,
                previousBalance: prevTargetBalance,
                newBalance: target.RemainingBalance,
                amount: applied.AppliedAmount,
                paymentMethod: null,
                previousStatus: prevTargetStatus,
                newStatus: target.Status,
                receiptReference: receiptCode,
                notes: payment.Notes,
                currencyCode: targetCurrency));

            return ToPaymentDto(payment, isReversed: false);
        });
    }

    /// <inheritdoc />
    public IReadOnlyList<StoreCreditAccountDto> GetAccounts(StoreCreditFilter? filter = null)
    {
        var (businessToday, graceDays) = ResolveDelinquencyContext();
        IEnumerable<StoreCreditAccount> query = _creditRepository.GetAllAccounts();

        if (filter != null)
        {
            if (filter.OverdueOnly)
            {
                query = query.Where(a => a.Status == StoreCreditStatus.Open
                    && a.DueDate.HasValue
                    && businessToday > a.DueDate.Value.Date.AddDays(graceDays));
            }
            else if (filter.PartiallyPaidOnly)
            {
                query = query.Where(a => a.Status == StoreCreditStatus.Open && a.PaidAmount > 0m && a.RemainingBalance > 0m);
            }
            else if (filter.ActiveOnly)
            {
                query = query.Where(a => a.Status == StoreCreditStatus.Open);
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
            .Select(a => ToAccountDto(a, businessToday, graceDays))
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<StoreCreditPaymentDto> GetPayments(int accountId)
    {
        if (accountId <= 0)
            return Array.Empty<StoreCreditPaymentDto>();

        var payments = _creditRepository.GetPaymentsByAccountId(accountId)
            .OrderByDescending(p => p.Date)
            .ThenByDescending(p => p.Id)
            .ToList();

        var reversedIds = GetReversedPaymentIds(payments);
        return payments
            .Select(p => ToPaymentDto(p, reversedIds.Contains(p.Id)))
            .ToList();
    }

    /// <inheritdoc />
    public StoreCreditSettlementReceiptDto? GetSettlementReceipt(int accountId)
    {
        if (accountId <= 0)
            return null;

        var account = _creditRepository.GetAccountById(accountId);
        if (account == null || account.Status != StoreCreditStatus.Paid)
            return null;

        var payments = _creditRepository.GetPaymentsByAccountId(account.Id)
            .OrderBy(p => p.Date)
            .ThenBy(p => p.Id)
            .ToList();

        var reversedIds = GetReversedPaymentIds(payments);
        var activePositivePayments = payments
            .Where(p => p.Amount > 0m && !reversedIds.Contains(p.Id))
            .ToList();

        var settlingPayment = activePositivePayments
            .LastOrDefault(p => p.EntryKind == StoreCreditPaymentKind.Settlement)
            ?? activePositivePayments.LastOrDefault();

        var settledAt = account.SettledAt ?? settlingPayment?.Date ?? account.UpdatedAt;
        var lastPaymentAmount = settlingPayment?.Amount ?? account.PaidAmount;
        var totalPaid = account.PaidAmount;
        var paymentId = settlingPayment?.Id ?? 0;
        var previousPaymentsTotal = paymentId > 0
            ? activePositivePayments.Where(p => p.Id != paymentId).Sum(p => p.Amount)
            : 0m;
        var operationId = !string.IsNullOrWhiteSpace(settlingPayment?.OperationId)
            ? settlingPayment!.OperationId
            : $"OP-LIQ-{account.Id:0000}-{paymentId:0000}";
        var receiptCode = !string.IsNullOrWhiteSpace(settlingPayment?.ReceiptCode)
            ? settlingPayment!.ReceiptCode
            : $"#LIQ-{account.Id:0000}-{paymentId:0000}";

        var paymentMethod = settlingPayment?.PaymentMethod ?? PaymentMethodType.Cash;
        var paymentMethodLabel = settlingPayment?.IsCreditBalanceTransfer == true
            ? $"Saldo a favor (#CR-{settlingPayment.SourceStoreCreditAccountId!.Value:0000})"
            : PaymentMethodCatalog.GetLabel(paymentMethod);
        var currencyCode = ResolveAccountCurrency(account);

        var (qrPayload, verificationCode) = QrPayloadBuilder.BuildStoreCreditSettlementPayload(
            creditId: account.Id,
            paymentId: paymentId,
            receiptCode: receiptCode,
            totalPaid: totalPaid,
            settledAt: settledAt,
            hmacKey: ResolveHmacKey());

        return new StoreCreditSettlementReceiptDto(
            OperationId: operationId,
            ReceiptCode: receiptCode,
            CreditId: account.Id,
            CreditFolio: $"#CR-{account.Id:0000}",
            PaymentId: paymentId,
            CustomerName: account.CustomerName,
            CustomerDocument: account.CustomerDocument,
            CustomerPhone: account.CustomerPhone,
            ProductSummary: account.ProductSummary,
            OriginalAmount: account.OriginalAmount,
            PreviousPaymentsTotal: previousPaymentsTotal,
            LastPaymentAmount: lastPaymentAmount,
            TenderedAmount: settlingPayment?.TenderedAmount ?? lastPaymentAmount,
            ExcessAmount: settlingPayment?.ExcessAmount ?? 0m,
            OverpaymentMode: settlingPayment?.OverpaymentMode ?? OverpaymentHandlingMode.Reject,
            CustomerCreditBalance: account.CustomerCreditBalance,
            TotalPaid: totalPaid,
            RemainingBalance: account.RemainingBalance,
            PaymentMethod: paymentMethod,
            PaymentMethodLabel: paymentMethodLabel,
            PaymentReference: settlingPayment?.ReferenceCode ?? string.Empty,
            SettledAt: settledAt,
            ResponsibleUserGuid: settlingPayment?.ReceivedByGuid ?? account.CreatedByGuid,
            ResponsibleUserName: settlingPayment?.ReceivedByName ?? account.CreatedByName,
            CreditStatusLabel: "Liquidado",
            CurrencyCode: currencyCode,
            QrPayload: qrPayload,
            VerificationCode: verificationCode);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoreCreditAuditEntryDto> GetAuditHistory(int accountId)
    {
        if (accountId <= 0)
            return Array.Empty<StoreCreditAuditEntryDto>();

        return _creditRepository.GetAuditEntriesByAccountId(accountId)
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .Select(ToAuditEntryDto)
            .ToList();
    }

    /// <inheritdoc />
    public StoreCreditSummaryDto GetSummary()
    {
        var accounts = _creditRepository.GetAllAccounts().ToList();
        var (businessToday, graceDays) = ResolveDelinquencyContext();

        var openAccounts = accounts.Where(a => a.Status == StoreCreditStatus.Open).ToList();
        var overdueCount = openAccounts.Count(a => a.DueDate.HasValue && businessToday > a.DueDate.Value.Date.AddDays(graceDays));
        var partiallyPaidCount = openAccounts.Count(a => a.PaidAmount > 0m && a.RemainingBalance > 0m);
        var paidCount = accounts.Count(a => a.Status == StoreCreditStatus.Paid);
        var cancelledCount = accounts.Count(a => a.Status == StoreCreditStatus.Cancelled);

        // Global portfolio financial totals are reserved exclusively for the business owner (never exposed to sellers or delegated admins).
        var includeFinancials = RolePermissions.CanViewGlobalCreditFinancials(_authService);
        if (!includeFinancials)
        {
            return new StoreCreditSummaryDto(
                OpenAccountsCount: openAccounts.Count,
                OverdueAccountsCount: overdueCount,
                PaidAccountsCount: paidCount,
                TotalReceivableBalance: 0m,
                TotalCollectedAmount: 0m,
                PartiallyPaidAccountsCount: partiallyPaidCount,
                CancelledAccountsCount: cancelledCount,
                TotalHistoricalGrantedAmount: 0m,
                TotalHistoricalRecoveredAmount: 0m,
                TotalCustomerCreditBalance: 0m,
                IncludesFinancialTotals: false);
        }

        // Active receivables only sum Open accounts so liquidated credits never inflate active debt.
        var receivable = openAccounts.Sum(a => a.RemainingBalance);
        var nonCancelledAccounts = accounts.Where(a => a.Status != StoreCreditStatus.Cancelled).ToList();
        var historicalGranted = nonCancelledAccounts.Sum(a => a.OriginalAmount);
        var historicalRecovered = nonCancelledAccounts.Sum(a => a.PaidAmount);
        var customerCreditBalance = nonCancelledAccounts.Sum(a => a.CustomerCreditBalance);

        return new StoreCreditSummaryDto(
            OpenAccountsCount: openAccounts.Count,
            OverdueAccountsCount: overdueCount,
            PaidAccountsCount: paidCount,
            TotalReceivableBalance: receivable,
            TotalCollectedAmount: historicalRecovered,
            PartiallyPaidAccountsCount: partiallyPaidCount,
            CancelledAccountsCount: cancelledCount,
            TotalHistoricalGrantedAmount: historicalGranted,
            TotalHistoricalRecoveredAmount: historicalRecovered,
            TotalCustomerCreditBalance: customerCreditBalance,
            IncludesFinancialTotals: true);
    }

    /// <inheritdoc />
    public int GetOpenCount() =>
        _creditRepository.CountAccountsByStatus(StoreCreditStatus.Open);

    private void ValidateInstallmentPaymentMethod(
        PaymentMethodType paymentMethod,
        string paramName,
        bool isRefund = false)
    {
        if (paymentMethod == PaymentMethodType.StoreCredit)
        {
            throw new ArgumentException(
                isRefund
                    ? "El medio de devolución seleccionado no es válido."
                    : "No se puede registrar un abono usando Crédito propio como medio de pago.",
                paramName);
        }

        if (!PaymentMethodCatalog.IsInstallmentMethod(paymentMethod))
        {
            throw new ArgumentException(
                isRefund
                    ? "El medio de devolución seleccionado no es válido."
                    : "El medio de pago seleccionado no es válido para abonos de cartera.",
                paramName);
        }

        var settings = _settingsService?.GetSettings();
        if (settings != null && !settings.IsPaymentMethodEnabled(paymentMethod))
        {
            throw new InvalidOperationException(
                $"El medio de pago {PaymentMethodCatalog.GetLabel(paymentMethod)} está desactivado en Ajustes.");
        }
    }

    private static void EnsureNotDuplicatePayment(
        RegisterStoreCreditPaymentRequest request,
        decimal normalizedAmount,
        IReadOnlyList<StoreCreditPayment> existingPayments,
        HashSet<int> reversedIds,
        string? explicitOperationId,
        DateTime now)
    {
        var normalizedRef = (request.ReferenceCode ?? string.Empty).Trim();
        var normalizedNotes = (request.Notes ?? string.Empty).Trim();

        foreach (var existing in existingPayments)
        {
            if (existing.Amount <= 0m || reversedIds.Contains(existing.Id))
                continue;

            if (!string.IsNullOrEmpty(normalizedRef)
                && string.Equals(existing.ReferenceCode, normalizedRef, StringComparison.OrdinalIgnoreCase)
                && existing.PaymentMethod == request.PaymentMethod
                && existing.TenderedAmount == normalizedAmount)
            {
                throw new InvalidOperationException("Ya existe un abono activo con la misma referencia y monto para este crédito (posible pago duplicado).");
            }

            if (explicitOperationId == null
                && existing.PaymentMethod == request.PaymentMethod
                && existing.TenderedAmount == normalizedAmount
                && string.Equals(existing.ReferenceCode, normalizedRef, StringComparison.OrdinalIgnoreCase)
                && string.Equals(existing.Notes, normalizedNotes, StringComparison.OrdinalIgnoreCase)
                && Math.Abs((now - existing.Date).TotalSeconds) <= ImmediateDuplicateWindow.TotalSeconds)
            {
                throw new InvalidOperationException("Se detectó un pago duplicado inmediato. Verifique el historial antes de reintentar.");
            }
        }
    }

    private static string BuildReceiptCode(int accountId, string operationId)
    {
        var clean = new string(operationId.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var suffix = clean.Length >= 6 ? clean[^6..] : clean.PadLeft(6, '0');
        return $"#LIQ-{accountId:0000}-{suffix}";
    }

    private static string BuildPaymentNotes(
        string? rawNotes,
        StoreCreditPaymentApplicationResult applied,
        OverpaymentHandlingMode mode)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(rawNotes))
            parts.Add(rawNotes.Trim());

        if (applied.ChangeReturned > 0m && mode == OverpaymentHandlingMode.ReturnChange)
            parts.Add($"Excedente devuelto como cambio: {applied.ChangeReturned:0.##}");
        else if (applied.AddedCreditBalance > 0m && mode == OverpaymentHandlingMode.CreditBalance)
            parts.Add($"Excedente acreditado como saldo a favor: {applied.AddedCreditBalance:0.##}");

        if (applied.SettledNow)
            parts.Add("Liquidación total del crédito");

        return string.Join(" · ", parts);
    }

    private static HashSet<int> GetReversedPaymentIds(IEnumerable<StoreCreditPayment> payments) =>
        payments
            .Where(p => p.ReversedPaymentId.HasValue)
            .Select(p => p.ReversedPaymentId!.Value)
            .ToHashSet();

    private ReadOnlySpan<byte> ResolveHmacKey() =>
        _signingKeyProvider != null
            ? _signingKeyProvider.GetQrHmacKey()
            : QrPayloadBuilder.GetFallbackProcessKey();

    private void EnsureNotDuplicateCreditBalanceRefund(
        int accountId,
        decimal normalizedAmount,
        PaymentMethodType paymentMethod,
        string refundNotes,
        DateTime now)
    {
        foreach (var entry in _creditRepository.GetAuditEntriesByAccountId(accountId))
        {
            if (string.Equals(entry.EventType, "CreditBalanceRefund", StringComparison.OrdinalIgnoreCase)
                && entry.PaymentMethod == paymentMethod
                && entry.Amount == -normalizedAmount
                && string.Equals(entry.Notes, refundNotes, StringComparison.OrdinalIgnoreCase)
                && Math.Abs((now - entry.OccurredAt).TotalSeconds) <= ImmediateDuplicateWindow.TotalSeconds)
            {
                throw new InvalidOperationException("Se detectó una devolución duplicada inmediata de saldo a favor. Verifique el historial antes de reintentar.");
            }
        }
    }

    private void EnsureNotDuplicateCreditBalanceApplication(
        int sourceAccountId,
        int targetAccountId,
        decimal normalizedAmount,
        DateTime now)
    {
        var targetReference = $"#CR-{targetAccountId:0000}";
        foreach (var entry in _creditRepository.GetAuditEntriesByAccountId(sourceAccountId))
        {
            if (string.Equals(entry.EventType, "CreditBalanceAppliedOut", StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.ReceiptReference, targetReference, StringComparison.OrdinalIgnoreCase)
                && entry.Amount == -normalizedAmount
                && Math.Abs((now - entry.OccurredAt).TotalSeconds) <= ImmediateDuplicateWindow.TotalSeconds)
            {
                throw new InvalidOperationException("Se detectó una aplicación duplicada inmediata de saldo a favor. Verifique el historial antes de reintentar.");
            }
        }
    }

    private static bool TryResolveCanonicalCustomerIdentity(string? rawDocument, out string canonicalDocument)
    {
        if (CustomerDocumentId.TryParse(rawDocument, out var parsed, out _))
        {
            canonicalDocument = parsed.CanonicalValue;
            return true;
        }

        canonicalDocument = string.Empty;
        return false;
    }

    private string ResolveAccountCurrency(StoreCreditAccount account) =>
        string.IsNullOrWhiteSpace(account.CurrencyCode)
            ? ResolveActiveCurrency()
            : account.CurrencyCode.Trim().ToUpperInvariant();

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

    private (DateTime BusinessToday, int GraceDays) ResolveDelinquencyContext()
    {
        var settings = _settingsService?.GetSettings();
        if (settings == null)
            return (DateTime.Today, 0);

        var businessToday = CreditPricingCalculator.ResolveBusinessDate(settings.BusinessTimeZoneId, DateTime.UtcNow);
        return (businessToday, Math.Max(0, settings.StoreCreditDelinquencyGraceDays));
    }

    private StoreCreditAccountDto ToAccountDto(StoreCreditAccount account)
    {
        var (businessToday, graceDays) = ResolveDelinquencyContext();
        return ToAccountDto(account, businessToday, graceDays);
    }

    private static StoreCreditAccountDto ToAccountDto(StoreCreditAccount account, DateTime businessToday, int graceDays)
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
            account.InstallmentFrequency,
            account.SettledAt,
            account.CustomerCreditBalance,
            account.CurrencyCode,
            account.CustomerId,
            account.SubtotalAmount,
            account.FinancingPercent,
            account.FinancingAmount,
            account.IsLegacyManual,
            businessToday,
            graceDays);
    }

    private static StoreCreditPaymentDto ToPaymentDto(StoreCreditPayment payment, bool isReversed)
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
            payment.ReceivedByName,
            payment.EntryKind,
            payment.OperationId,
            payment.ReversedPaymentId,
            payment.ReceiptCode,
            isReversed,
            payment.TenderedAmount,
            payment.ExcessAmount,
            payment.OverpaymentMode,
            payment.SourceStoreCreditAccountId);
    }

    private List<(Product Product, int Quantity)> ValidateAndPrepareProductItems(IReadOnlyList<StoreCreditProductItem>? items)
    {
        var result = new List<(Product Product, int Quantity)>();
        if (items == null || items.Count == 0)
            return result;

        if (_productRepository == null || _movementRepository == null)
        {
            throw new InvalidOperationException(
                "El servicio de inventario no está disponible para validar y descontar el stock del crédito.");
        }

        var aggregated = new Dictionary<int, int>();
        foreach (var item in items)
        {
            if (item == null)
                throw new ArgumentException("Se recibió una línea de producto inválida.", nameof(items));

            if (item.ProductId <= 0)
                throw new ArgumentException("El identificador del producto debe ser válido.", nameof(items));

            if (item.Quantity <= 0)
                throw new ArgumentOutOfRangeException(nameof(items), "La cantidad de cada producto en el crédito debe ser mayor a cero.");

            aggregated[item.ProductId] = checked(aggregated.GetValueOrDefault(item.ProductId) + item.Quantity);
        }

        foreach (var (productId, requestedQuantity) in aggregated)
        {
            var product = _productRepository.GetById(productId)
                ?? throw new ArgumentException($"El producto con ID {productId} no existe.", nameof(items));

            var availableStock = _movementRepository.GetByProductId(product.Id)
                .Sum(m => m.MovementType == MovementType.Entry ? m.Quantity : -m.Quantity);

            if (availableStock < requestedQuantity)
            {
                throw new InvalidOperationException(
                    $"Stock insuficiente para \"{product.Name}\". Disponible: {availableStock}, solicitado: {requestedQuantity}.");
            }

            result.Add((product, requestedQuantity));
        }

        return result;
    }

    private static StoreCreditAuditEntryDto ToAuditEntryDto(StoreCreditAuditEntry entry)
    {
        return new StoreCreditAuditEntryDto(
            entry.Id,
            entry.TransactionId,
            entry.StoreCreditAccountId,
            entry.PaymentId,
            entry.EventType,
            entry.OccurredAt,
            entry.ActorGuid,
            entry.ActorName,
            entry.PreviousBalance,
            entry.NewBalance,
            entry.Amount,
            entry.PaymentMethod,
            entry.PreviousStatus,
            entry.NewStatus,
            entry.ReceiptReference,
            entry.Notes,
            entry.CurrencyCode);
    }
}
