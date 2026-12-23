using System.Text.Json;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Aggregates separate per-employee audit reports by immutable <see cref="User.UserGuid"/>
/// over the shared single-store inventory and builds portable JSON audit packages.
/// </summary>
public sealed class EmployeeAuditManager : IEmployeeAuditService
{
    private const int PackageSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IUserRepository _userRepository;
    private readonly IStockMovementRepository _movementRepository;
    private readonly IProductRepository _productRepository;
    private readonly IProductModificationRepository? _modificationRepository;
    private readonly IDispatchRepository? _dispatchRepository;
    private readonly ISettingsService? _settingsService;
    private readonly IAuthService? _authService;
    private readonly IStoreCreditRepository? _storeCreditRepository;
    private readonly ICustomerCreditRepository? _customerCreditRepository;

    /// <summary>
    /// Initializes a new instance of <see cref="EmployeeAuditManager"/>.
    /// </summary>
    public EmployeeAuditManager(
        IUserRepository userRepository,
        IStockMovementRepository movementRepository,
        IProductRepository productRepository,
        IProductModificationRepository? modificationRepository = null,
        IDispatchRepository? dispatchRepository = null,
        ISettingsService? settingsService = null,
        IAuthService? authService = null,
        IStoreCreditRepository? storeCreditRepository = null,
        ICustomerCreditRepository? customerCreditRepository = null)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _movementRepository = movementRepository ?? throw new ArgumentNullException(nameof(movementRepository));
        _productRepository = productRepository ?? throw new ArgumentNullException(nameof(productRepository));
        _modificationRepository = modificationRepository;
        _dispatchRepository = dispatchRepository;
        _settingsService = settingsService;
        _authService = authService;
        _storeCreditRepository = storeCreditRepository;
        _customerCreditRepository = customerCreditRepository;
    }

    /// <inheritdoc />
    public IReadOnlyList<EmployeeAuditSummaryDto> GetEmployeeAuditSummaries(
        DateTime? fromDate = null,
        DateTime? toDate = null)
    {
        EnsureCanAudit();

        var users = _userRepository.GetAll().ToList();
        var productsById = _productRepository.GetAll().ToDictionary(p => p.Id);
        var movements = FilterByDate(_movementRepository.GetAll(), m => m.Date, fromDate, toDate).ToList();
        var modifications = FilterByDate(_modificationRepository?.GetAll() ?? Enumerable.Empty<ProductModification>(), m => m.Date, fromDate, toDate).ToList();
        var dispatches = FilterByDate(_dispatchRepository?.GetAll() ?? Enumerable.Empty<DispatchOrder>(), d => d.CreatedAt, fromDate, toDate).ToList();
        var creditPayments = FilterByDate(_storeCreditRepository?.GetAllPayments() ?? Enumerable.Empty<StoreCreditPayment>(), p => p.Date, fromDate, toDate).ToList();

        var dispatchMovementIds = dispatches.Select(d => d.MovementId).ToHashSet();

        return users.Select(user =>
        {
            var userMovements = movements.Where(m => m.PerformedByGuid == user.UserGuid).ToList();
            var userSales = userMovements
                .Where(m => m.MovementType == MovementType.Exit
                    && m.OriginType == MovementOriginType.Standard
                    && !dispatchMovementIds.Contains(m.Id))
                .ToList();
            var userEntries = userMovements
                .Where(m => m.MovementType == MovementType.Entry
                    && m.OriginType is MovementOriginType.Standard or MovementOriginType.InitialStock)
                .ToList();

            var salesTotal = userSales.Sum(m =>
            {
                var unitPrice = m.UnitPrice
                    ?? (productsById.TryGetValue(m.ProductId, out var product) ? product.SalePrice : 0m);

                var baseSale = unitPrice * m.Quantity;
                return m.FeeAddedToCustomer ? baseSale + m.CommissionAmount : baseSale;
            });

            var userMods = modifications.Where(m => m.PerformedByGuid == user.UserGuid).ToList();
            var userDispatches = dispatches.Where(d => d.CreatedByGuid == user.UserGuid).ToList();
            var userCreditPayments = creditPayments
                .Where(p => p.ReceivedByGuid == user.UserGuid && !p.IsCreditBalanceTransfer)
                .ToList();
            var creditCollected = userCreditPayments.Sum(p => p.Amount);

            var timestamps = userMovements.Select(m => m.Date)
                .Concat(userMods.Select(m => m.Date))
                .Concat(userDispatches.Select(d => d.CreatedAt))
                .Concat(userCreditPayments.Select(p => p.Date))
                .ToList();

            DateTime? lastActivity = timestamps.Count > 0 ? timestamps.Max() : null;

            return new EmployeeAuditSummaryDto(
                user.UserGuid,
                user.ShortGuid,
                user.Username,
                user.DisplayName,
                RolePermissions.GetLabel(user.Role),
                user.IsActive,
                SalesCount: userSales.Count,
                SalesUnits: userSales.Sum(m => m.Quantity),
                SalesTotalAmount: salesTotal,
                EntriesCount: userEntries.Count,
                EntriesUnits: userEntries.Sum(m => m.Quantity),
                AdjustmentsCount: userMods.Count,
                DispatchesCount: userDispatches.Count,
                LastActivityAt: lastActivity,
                CreditPaymentsCount: userCreditPayments.Count,
                CreditCollectedAmount: creditCollected);
        })
        .OrderByDescending(s => s.LastActivityAt ?? DateTime.MinValue)
        .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
        .ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<EmployeeAuditEventDto> GetEmployeeAuditEvents(
        Guid? employeeGuid = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        string? category = null)
    {
        EnsureCanAudit();

        var productsById = _productRepository.GetAll().ToDictionary(p => p.Id);
        var movements = FilterByDate(_movementRepository.GetAll(), m => m.Date, fromDate, toDate).ToList();
        var modifications = FilterByDate(_modificationRepository?.GetAll() ?? Enumerable.Empty<ProductModification>(), m => m.Date, fromDate, toDate).ToList();
        var dispatches = FilterByDate(_dispatchRepository?.GetAll() ?? Enumerable.Empty<DispatchOrder>(), d => d.CreatedAt, fromDate, toDate).ToList();
        var dispatchMovementIds = dispatches.Select(d => d.MovementId).ToHashSet();

        var events = new List<EmployeeAuditEventDto>();

        foreach (var movement in movements)
        {
            if (movement.OriginType is not (MovementOriginType.Standard or MovementOriginType.InitialStock)
                || dispatchMovementIds.Contains(movement.Id))
                continue;

            if (employeeGuid.HasValue && movement.PerformedByGuid != employeeGuid.Value)
                continue;

            var hasProduct = productsById.TryGetValue(movement.ProductId, out var product);
            var sku = hasProduct ? product!.SKU : $"#{movement.ProductId}";
            var name = hasProduct ? product!.Name : $"Producto #{movement.ProductId}";
            var isExit = movement.MovementType == MovementType.Exit;
            var unitPrice = movement.UnitPrice ?? (hasProduct ? (isExit ? product!.SalePrice : product!.PurchasePrice) : 0m);

            var paymentLabel = PaymentMethodCatalog.GetLabel(movement.PaymentMethod);
            var noteParts = new List<string>();
            if (isExit)
                noteParts.Add($"Medio: {paymentLabel}");
            if (!string.IsNullOrWhiteSpace(movement.PaymentReference))
                noteParts.Add($"Ref: {movement.PaymentReference}");
            if (!string.IsNullOrWhiteSpace(movement.CustomerName))
                noteParts.Add($"Cliente: {movement.CustomerName}");
            if (!string.IsNullOrWhiteSpace(movement.Notes))
                noteParts.Add(movement.Notes);

            var baseAmount = unitPrice * movement.Quantity;
            var resolvedAmount = isExit && movement.FeeAddedToCustomer
                ? baseAmount + movement.CommissionAmount
                : baseAmount;

            events.Add(new EmployeeAuditEventDto(
                Date: movement.Date,
                ActorGuid: movement.PerformedByGuid,
                ActorName: movement.PerformedByName,
                Category: isExit ? "Venta" : "Entrada",
                ActionLabel: isExit
                    ? $"Venta · {paymentLabel}"
                    : (movement.OriginType == MovementOriginType.InitialStock ? "Stock inicial" : "Entrada de stock"),
                ProductSku: sku,
                ProductName: name,
                QuantityDelta: isExit ? -movement.Quantity : movement.Quantity,
                MonetaryAmount: resolvedAmount,
                Reference: isExit ? $"#V-{movement.Id:0000}" : $"#C-{movement.Id:0000}",
                Notes: string.Join(" · ", noteParts))
            {
                EventType = isExit ? "Sale" : "Entry",
                CustomerName = string.IsNullOrWhiteSpace(movement.CustomerName) ? null : movement.CustomerName,
                PaymentMethodLabel = isExit ? paymentLabel : null,
                CurrencyCode = string.IsNullOrWhiteSpace(movement.CurrencyCode) ? null : movement.CurrencyCode,
                ReceiptReference = string.IsNullOrWhiteSpace(movement.PaymentReference) ? null : movement.PaymentReference,
                RawNotes = string.IsNullOrWhiteSpace(movement.Notes) ? null : movement.Notes
            });
        }

        if (_storeCreditRepository != null)
        {
            var accountsById = _storeCreditRepository.GetAllAccounts().ToDictionary(a => a.Id);
            var persistedAudits = FilterByDate(_storeCreditRepository.GetAllAuditEntries(), a => a.OccurredAt, fromDate, toDate).ToList();
            var auditedPaymentIds = persistedAudits
                .Where(a => a.PaymentId.HasValue)
                .Select(a => a.PaymentId!.Value)
                .ToHashSet();

            foreach (var audit in persistedAudits)
            {
                if (employeeGuid.HasValue && audit.ActorGuid != employeeGuid.Value)
                    continue;

                if (string.Equals(audit.EventType, "Creation", StringComparison.OrdinalIgnoreCase))
                    continue;

                accountsById.TryGetValue(audit.StoreCreditAccountId, out var account);
                var customerLabel = account?.CustomerName ?? $"Crédito #{audit.StoreCreditAccountId}";
                var methodLabel = audit.PaymentMethod.HasValue
                    ? PaymentMethodCatalog.GetLabel(audit.PaymentMethod.Value)
                    : (audit.EventType is "Settlement" or "Payment" or "Reversal" or "Reactivation"
                        ? "Saldo a favor"
                        : string.Empty);

                var actionLabel = audit.EventType switch
                {
                    "Settlement" => $"Liquidación crédito · {methodLabel}",
                    "Reversal" => $"Reversión abono · {methodLabel}",
                    "Reactivation" => $"Reactivación crédito por reversión · {methodLabel}",
                    "Refund" => $"Reembolso crédito · {methodLabel}",
                    "Cancellation" => "Anulación crédito propio",
                    "CreditBalanceRefund" => $"Devolución saldo a favor · {methodLabel}",
                    "CreditBalanceAppliedOut" => "Saldo a favor aplicado a crédito",
                    "CreditBalanceRestored" => "Saldo a favor restaurado por reversión",
                    _ => string.IsNullOrEmpty(methodLabel) ? "Abono crédito" : $"Abono crédito · {methodLabel}"
                };

                var noteParts = new List<string>();
                if (!string.IsNullOrEmpty(methodLabel))
                    noteParts.Add($"Medio: {methodLabel}");
                noteParts.Add($"Saldo: {audit.PreviousBalance:0.##} -> {audit.NewBalance:0.##}");
                noteParts.Add($"Estado: {FormatCreditStatus(audit.PreviousStatus)} -> {FormatCreditStatus(audit.NewStatus)}");
                if (!string.IsNullOrWhiteSpace(audit.ReceiptReference))
                    noteParts.Add($"Comp.: {audit.ReceiptReference}");
                if (!string.IsNullOrWhiteSpace(audit.Notes))
                    noteParts.Add(audit.Notes);

                var reference = !string.IsNullOrWhiteSpace(audit.ReceiptReference)
                    ? audit.ReceiptReference
                    : (audit.PaymentId.HasValue ? $"#ABN-{audit.PaymentId.Value:0000}" : audit.TransactionId);

                events.Add(new EmployeeAuditEventDto(
                    Date: audit.OccurredAt,
                    ActorGuid: audit.ActorGuid,
                    ActorName: audit.ActorName,
                    Category: "Cartera",
                    ActionLabel: actionLabel,
                    ProductSku: $"#CR-{audit.StoreCreditAccountId:0000}",
                    ProductName: customerLabel,
                    QuantityDelta: 0,
                    MonetaryAmount: audit.Amount,
                    Reference: reference,
                    Notes: string.Join(" · ", noteParts))
                {
                    EventType = audit.EventType,
                    TransactionId = string.IsNullOrWhiteSpace(audit.TransactionId) ? null : audit.TransactionId,
                    CustomerName = customerLabel,
                    PaymentMethodLabel = string.IsNullOrWhiteSpace(methodLabel) ? null : methodLabel,
                    CurrencyCode = string.IsNullOrWhiteSpace(audit.CurrencyCode) ? null : audit.CurrencyCode,
                    ReceiptReference = string.IsNullOrWhiteSpace(audit.ReceiptReference) ? null : audit.ReceiptReference,
                    RawNotes = string.IsNullOrWhiteSpace(audit.Notes) ? null : audit.Notes,
                    PreviousBalance = audit.PreviousBalance,
                    NewBalance = audit.NewBalance,
                    PreviousStatus = FormatCreditStatus(audit.PreviousStatus),
                    NewStatus = FormatCreditStatus(audit.NewStatus),
                    StoreCreditAccountId = audit.StoreCreditAccountId
                });
            }

            // Include legacy payments created before StoreCreditAuditLogs existed without duplicating audited payments.
            var payments = FilterByDate(_storeCreditRepository.GetAllPayments(), p => p.Date, fromDate, toDate);
            foreach (var payment in payments)
            {
                if (auditedPaymentIds.Contains(payment.Id))
                    continue;

                if (employeeGuid.HasValue && payment.ReceivedByGuid != employeeGuid.Value)
                    continue;

                accountsById.TryGetValue(payment.StoreCreditAccountId, out var account);
                var customerLabel = account?.CustomerName ?? $"Crédito #{payment.StoreCreditAccountId}";
                var methodLabel = payment.IsCreditBalanceTransfer
                    ? "Saldo a favor"
                    : PaymentMethodCatalog.GetLabel(payment.PaymentMethod);
                var noteParts = new List<string> { $"Medio: {methodLabel}" };
                if (!string.IsNullOrWhiteSpace(payment.ReferenceCode))
                    noteParts.Add($"Ref: {payment.ReferenceCode}");
                if (!string.IsNullOrWhiteSpace(payment.Notes))
                    noteParts.Add(payment.Notes);

                var isRefund = payment.Amount < 0m;
                events.Add(new EmployeeAuditEventDto(
                    Date: payment.Date,
                    ActorGuid: payment.ReceivedByGuid,
                    ActorName: payment.ReceivedByName,
                    Category: "Cartera",
                    ActionLabel: isRefund ? $"Reembolso crédito · {methodLabel}" : $"Abono crédito · {methodLabel}",
                    ProductSku: $"#CR-{payment.StoreCreditAccountId:0000}",
                    ProductName: customerLabel,
                    QuantityDelta: 0,
                    MonetaryAmount: payment.Amount,
                    Reference: isRefund ? $"#REF-{payment.Id:0000}" : $"#ABN-{payment.Id:0000}",
                    Notes: string.Join(" · ", noteParts))
                {
                    EventType = isRefund ? "Refund" : "Installment",
                    TransactionId = string.IsNullOrWhiteSpace(payment.OperationId) ? null : payment.OperationId,
                    CustomerName = customerLabel,
                    PaymentMethodLabel = methodLabel,
                    CurrencyCode = string.IsNullOrWhiteSpace(payment.CurrencyCode) ? null : payment.CurrencyCode,
                    ReceiptReference = !string.IsNullOrWhiteSpace(payment.ReceiptCode)
                        ? payment.ReceiptCode
                        : (string.IsNullOrWhiteSpace(payment.ReferenceCode) ? null : payment.ReferenceCode),
                    RawNotes = string.IsNullOrWhiteSpace(payment.Notes) ? null : payment.Notes,
                    StoreCreditAccountId = payment.StoreCreditAccountId
                });
            }
        }

        foreach (var mod in modifications)
        {
            if (employeeGuid.HasValue && mod.PerformedByGuid != employeeGuid.Value)
                continue;

            var isDispatchMod = mod.ActionType.Contains("Envío", StringComparison.OrdinalIgnoreCase)
                || mod.ActionType.Contains("Devolución", StringComparison.OrdinalIgnoreCase);

            events.Add(new EmployeeAuditEventDto(
                Date: mod.Date,
                ActorGuid: mod.PerformedByGuid,
                ActorName: mod.PerformedBy,
                Category: isDispatchMod ? "Envío" : "Inventario",
                ActionLabel: mod.ActionType,
                ProductSku: mod.ProductSku,
                ProductName: mod.ProductName,
                QuantityDelta: mod.QuantityDelta,
                MonetaryAmount: null,
                Reference: $"#MOD-{mod.Id:0000}",
                Notes: mod.Notes)
            {
                EventType = isDispatchMod ? "Dispatch" : "InventoryModification",
                RawNotes = string.IsNullOrWhiteSpace(mod.Notes) ? null : mod.Notes,
                PreviousStock = mod.PreviousStock,
                NewStock = mod.NewStock
            });
        }

        if (_customerCreditRepository != null)
        {
            var customersById = _customerCreditRepository.GetAllCustomers().ToDictionary(c => c.Id);
            var govLogs = FilterByDate(
                _customerCreditRepository.GetGovernanceAuditLogs(),
                l => l.OccurredAtUtc.ToLocalTime(),
                fromDate,
                toDate);

            foreach (var log in govLogs)
            {
                if (employeeGuid.HasValue && log.ActorGuid != employeeGuid.Value)
                    continue;

                var customerName = log.CustomerId.HasValue && customersById.TryGetValue(log.CustomerId.Value, out var cust)
                    ? $"{cust.FullName} ({cust.CanonicalDocument})"
                    : "Configuración de crédito";
                var sku = log.StoreCreditAccountId.HasValue
                    ? $"#CR-{log.StoreCreditAccountId.Value:0000}"
                    : (log.RequestId.HasValue ? $"#SOL-{log.RequestId.Value:0000}" : "CR-GOV");

                var actionLabel = log.EventType switch
                {
                    "CustomerCreated" => "Registro de cliente",
                    "CustomerUpdated" => "Actualización de cliente",
                    "RequestCreated" => "Solicitud de cupo creada",
                    "RequestApproved" => "Autorización de crédito aprobada",
                    "RequestRejected" => "Solicitud de crédito rechazada",
                    "LineAuthorized" => "Línea de crédito autorizada",
                    "LimitIncreaseScheduled" => "Aumento de cupo programado",
                    "LimitIncreaseApplied" => "Aumento de cupo aplicado",
                    "LimitReduced" => "Reducción de cupo aplicada",
                    "LineSuspended" => "Línea de crédito suspendida",
                    "LineReactivated" => "Línea de crédito reactivada",
                    "FinancingConfigChanged" => "Cambio de tasa de financiación",
                    "CreditSaleAuthorized" => "Venta a crédito autorizada",
                    "UnauthorizedAttempt" => "Intento no autorizado bloqueado",
                    "DelinquencyBlocked" => "Venta bloqueada por morosidad",
                    "LimitExceededBlocked" => "Venta bloqueada por cupo insuficiente",
                    _ => log.EventType
                };

                events.Add(new EmployeeAuditEventDto(
                    Date: log.OccurredAtUtc.ToLocalTime(),
                    ActorGuid: log.ActorGuid,
                    ActorName: log.ActorName,
                    Category: "Cartera",
                    ActionLabel: actionLabel,
                    ProductSku: sku,
                    ProductName: customerName,
                    QuantityDelta: 0,
                    MonetaryAmount: null,
                    Reference: $"#GOV-{log.Id:0000}",
                    Notes: log.Notes)
                {
                    EventType = log.EventType,
                    TransactionId = log.EventGuid.ToString("D"),
                    CustomerName = customerName,
                    CurrencyCode = string.IsNullOrWhiteSpace(log.CurrencyCode) ? null : log.CurrencyCode,
                    RawNotes = log.Notes,
                    StoreCreditAccountId = log.StoreCreditAccountId
                });
            }
        }

        IEnumerable<EmployeeAuditEventDto> filtered = events;
        if (!string.IsNullOrWhiteSpace(category))
        {
            var normalized = category.Trim();
            filtered = filtered.Where(e => string.Equals(e.Category, normalized, StringComparison.OrdinalIgnoreCase));
        }

        return filtered
            .OrderByDescending(e => e.Date)
            .ThenByDescending(e => e.Reference, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc />
    public string ExportAuditPackageJson(
        Guid? employeeGuid = null,
        DateTime? fromDate = null,
        DateTime? toDate = null)
    {
        EnsureCanAudit();

        var summaries = GetEmployeeAuditSummaries(fromDate, toDate);
        if (employeeGuid.HasValue)
            summaries = summaries.Where(s => s.UserGuid == employeeGuid.Value).ToList();

        var events = GetEmployeeAuditEvents(employeeGuid, fromDate, toDate);
        var settings = _settingsService?.GetSettings();

        var package = new AuditExportPackageDto(
            SchemaVersion: PackageSchemaVersion,
            ExportedAtUtc: DateTime.UtcNow,
            StationName: Environment.MachineName,
            BusinessName: string.IsNullOrWhiteSpace(settings?.BusinessName) ? "Almacén Central" : settings.BusinessName.Trim(),
            CurrencyCode: CurrencyFormatter.NormalizeCurrencyCode(settings?.CurrencyCode),
            ScopeEmployeeGuid: employeeGuid,
            Employees: summaries,
            Events: events);

        return JsonSerializer.Serialize(package, JsonOptions);
    }

    private void EnsureCanAudit()
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanViewEmployeeAudits, "consultar o exportar auditorías por empleado");
    }

    private static IEnumerable<T> FilterByDate<T>(
        IEnumerable<T> source,
        Func<T, DateTime> dateSelector,
        DateTime? fromDate,
        DateTime? toDate)
    {
        var query = source;
        if (fromDate.HasValue)
            query = query.Where(item => dateSelector(item) >= fromDate.Value);

        if (toDate.HasValue)
        {
            var upper = toDate.Value;
            query = upper.TimeOfDay == TimeSpan.Zero
                ? query.Where(item => dateSelector(item) < upper.Date.AddDays(1))
                : query.Where(item => dateSelector(item) <= upper);
        }

        return query;
    }

    private static string FormatCreditStatus(StoreCreditStatus status) => status switch
    {
        StoreCreditStatus.Open => "Activo",
        StoreCreditStatus.Paid => "Liquidado",
        StoreCreditStatus.Cancelled => "Anulado",
        _ => status.ToString()
    };
}
