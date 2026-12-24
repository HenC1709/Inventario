using System.Globalization;
using System.Text.Json;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Central business engine enforcing owner-exclusive credit line governance, scheduled next-day limit increases,
/// delinquency blocking, legal financing caps, atomic catalog-priced credit sales, and security audit logging.
/// </summary>
public sealed class CustomerCreditManager : ICustomerCreditService
{
    private readonly ICustomerCreditRepository _customerCreditRepository;
    private readonly IStoreCreditRepository _storeCreditRepository;
    private readonly IProductRepository _productRepository;
    private readonly IStockMovementRepository _movementRepository;
    private readonly ISettingsRepository _settingsRepository;
    private readonly IMarketComboRepository? _marketComboRepository;
    private readonly ISettingsService? _settingsService;
    private readonly IAuthService? _authService;
    private readonly IUserRepository? _userRepository;
    private readonly IUnitOfWork? _unitOfWork;
    private readonly Func<DateTime> _utcNow;

    public CustomerCreditManager(
        ICustomerCreditRepository customerCreditRepository,
        IStoreCreditRepository storeCreditRepository,
        IProductRepository productRepository,
        IStockMovementRepository movementRepository,
        ISettingsRepository settingsRepository,
        IMarketComboRepository? marketComboRepository = null,
        ISettingsService? settingsService = null,
        IAuthService? authService = null,
        IUserRepository? userRepository = null,
        IUnitOfWork? unitOfWork = null,
        Func<DateTime>? utcNow = null)
    {
        _customerCreditRepository = customerCreditRepository ?? throw new ArgumentNullException(nameof(customerCreditRepository));
        _storeCreditRepository = storeCreditRepository ?? throw new ArgumentNullException(nameof(storeCreditRepository));
        _productRepository = productRepository ?? throw new ArgumentNullException(nameof(productRepository));
        _movementRepository = movementRepository ?? throw new ArgumentNullException(nameof(movementRepository));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _marketComboRepository = marketComboRepository;
        _settingsService = settingsService;
        _authService = authService;
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <inheritdoc />
    public CustomerCreditProfileDto? LookupCustomerByDocument(CustomerDocumentType documentType, string documentNumber)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar el estado crediticio de clientes");
        var parsed = CustomerDocumentId.Create(documentType, documentNumber);
        return LookupCustomerByCanonicalDocument(parsed.CanonicalValue);
    }

    /// <inheritdoc />
    public CustomerCreditProfileDto? LookupCustomerByCanonicalDocument(string canonicalDocument)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar el estado crediticio de clientes");
        var parsed = CustomerDocumentId.Parse(canonicalDocument, nameof(canonicalDocument));
        var customer = _customerCreditRepository.GetCustomerByCanonicalDocument(parsed.CanonicalValue);
        if (customer == null)
            return null;

        return ExecuteInTransaction(() => BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: true));
    }

    /// <inheritdoc />
    public IReadOnlyList<CustomerCreditProfileDto> GetAllCustomerProfiles(string? search = null)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar clientes y líneas de crédito");
        var query = (search ?? string.Empty).Trim();

        return ExecuteInTransaction(() =>
        {
            var customers = _customerCreditRepository.GetAllCustomers();
            if (!string.IsNullOrEmpty(query))
            {
                customers = customers.Where(c =>
                    c.FullName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || c.CanonicalDocument.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || c.DocumentNumber.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || c.Phone.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            return customers
                .Select(c => BuildCustomerProfileInternal(c, persistDueScheduledIncrease: true))
                .ToList();
        });
    }

    /// <inheritdoc />
    public CustomerCreditProfileDto RegisterOrUpdateCustomer(RegisterCustomerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "registrar clientes");

        var parsedDoc = CustomerDocumentId.Create(request.DocumentType, request.DocumentNumber);
        if (string.IsNullOrWhiteSpace(request.FullName))
            throw new ArgumentException("El nombre completo del cliente es obligatorio.", nameof(request));

        return ExecuteInTransaction(() =>
        {
            var nowUtc = _utcNow();
            var (actorGuid, actorName, actorRole) = ResolveCurrentActor();
            var existing = _customerCreditRepository.GetCustomerByCanonicalDocument(parsedDoc.CanonicalValue);

            if (existing != null)
            {
                var prevJson = SerializeJson(new { existing.FullName, existing.Phone, existing.Notes });
                existing.UpdateContact(request.FullName, request.Phone, request.Notes, nowUtc);
                _customerCreditRepository.UpdateCustomer(existing);

                _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                    eventType: "CustomerUpdated",
                    actorGuid: actorGuid,
                    actorName: actorName,
                    actorRole: actorRole,
                    customerId: existing.Id,
                    previousValueJson: prevJson,
                    newValueJson: SerializeJson(new { existing.FullName, existing.Phone, existing.Notes }),
                    currencyCode: ResolveActiveCurrency(),
                    notes: $"Cliente {existing.CanonicalDocument} actualizado.",
                    occurredAtUtc: nowUtc));

                return BuildCustomerProfileInternal(existing, persistDueScheduledIncrease: true);
            }

            var customer = new Customer(
                fullName: request.FullName,
                document: parsedDoc,
                phone: request.Phone,
                notes: request.Notes,
                createdByGuid: actorGuid,
                createdByName: actorName,
                createdAtUtc: nowUtc);
            _customerCreditRepository.AddCustomer(customer);

            _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                eventType: "CustomerCreated",
                actorGuid: actorGuid,
                actorName: actorName,
                actorRole: actorRole,
                customerId: customer.Id,
                newValueJson: SerializeJson(new { customer.CanonicalDocument, customer.FullName, customer.Phone }),
                currencyCode: ResolveActiveCurrency(),
                notes: $"Cliente registrado: {customer.FullName} ({customer.CanonicalDocument}).",
                occurredAtUtc: nowUtc));

            return BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: false);
        });
    }

    /// <inheritdoc />
    public CreditAuthorizationRequestDto SubmitAuthorizationRequest(SubmitCreditAuthorizationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "solicitar autorización de crédito");

        if (request.RequestedLimit <= 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "El cupo solicitado debe ser mayor a cero.");

        return ExecuteInTransaction(() =>
        {
            var nowUtc = _utcNow();
            var settings = GetCurrentSettings();
            var currency = CurrencyFormatter.NormalizeCurrencyCode(settings.CurrencyCode);
            var customer = GetRequiredCustomer(request.CustomerId);
            var (actorGuid, actorName, actorRole) = ResolveCurrentActor();
            var resolvedActorGuid = actorGuid ?? Guid.NewGuid();

            var profile = BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: true);

            if (profile.HasPendingRequest)
                throw new InvalidOperationException("Este cliente ya tiene una solicitud de crédito pendiente de revisión por el propietario.");

            if (profile.LineStatus == CreditLineStatus.Suspended)
                throw new InvalidOperationException("La línea de crédito está suspendida. Solo el propietario puede reactivarla.");

            var kind = profile.HasActiveLine
                ? CreditRequestKind.LimitIncrease
                : CreditRequestKind.InitialAuthorization;

            if (kind == CreditRequestKind.LimitIncrease)
            {
                if (profile.IsDelinquent)
                    throw new InvalidOperationException("No se puede solicitar aumento de cupo mientras el cliente tenga créditos vencidos en mora.");

                if (request.RequestedLimit <= profile.ApprovedLimit)
                    throw new ArgumentOutOfRangeException(nameof(request), "Para solicitar aumento de cupo, el valor solicitado debe ser mayor al cupo vigente.");
            }

            var entity = new CreditAuthorizationRequest(
                customerId: customer.Id,
                requestKind: kind,
                requestedLimit: request.RequestedLimit,
                currencyCode: currency,
                justification: request.Justification,
                requestedByGuid: resolvedActorGuid,
                requestedByName: actorName,
                requestedAtUtc: nowUtc);

            _customerCreditRepository.AddRequest(entity);

            _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                eventType: "RequestCreated",
                actorGuid: actorGuid,
                actorName: actorName,
                actorRole: actorRole,
                customerId: customer.Id,
                creditLineId: profile.CreditLineId,
                requestId: entity.Id,
                previousValueJson: SerializeJson(new { profile.LineStatus, profile.ApprovedLimit }),
                newValueJson: SerializeJson(new { RequestKind = kind.ToString(), entity.RequestedLimit }),
                currencyCode: currency,
                notes: string.IsNullOrWhiteSpace(entity.Justification)
                    ? $"Solicitud {kind} por {CurrencyFormatter.Format(entity.RequestedLimit, currency)} para {customer.FullName}."
                    : entity.Justification,
                occurredAtUtc: nowUtc));

            return ToRequestDto(entity, customer);
        });
    }

    /// <inheritdoc />
    public IReadOnlyList<CreditAuthorizationRequestDto> GetAuthorizationRequests(CreditRequestStatus? status = null)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar solicitudes de crédito");
        var customersById = _customerCreditRepository.GetAllCustomers().ToDictionary(c => c.Id);

        return _customerCreditRepository
            .GetRequests(status)
            .Select(r =>
            {
                customersById.TryGetValue(r.CustomerId, out var customer);
                return ToRequestDto(r, customer);
            })
            .ToList();
    }

    /// <inheritdoc />
    public CustomerCreditProfileDto ApproveRequest(ApproveCreditRequestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        EnsureOwnerOrAuditViolation("aprobar solicitudes de crédito", null, $"Intento sobre solicitud #{command.RequestId}");

        if (command.ApprovedLimit <= 0m)
            throw new ArgumentOutOfRangeException(nameof(command), "El cupo aprobado debe ser mayor a cero.");

        return ExecuteInTransaction(() =>
        {
            var nowUtc = _utcNow();
            var settings = GetCurrentSettings();
            var businessToday = CreditPricingCalculator.ResolveBusinessDate(settings.BusinessTimeZoneId, nowUtc);
            var (ownerGuid, ownerName, ownerRole) = ResolveCurrentOwner();

            var req = _customerCreditRepository.GetRequestById(command.RequestId)
                ?? throw new ArgumentException("La solicitud de crédito especificada no existe.", nameof(command));
            var customer = GetRequiredCustomer(req.CustomerId);
            var line = _customerCreditRepository.GetCreditLineByCustomerId(customer.Id);
            if (line != null)
                ApplyDueScheduledIncreaseInternal(line, businessToday, nowUtc);

            var prevLimit = line?.ApprovedLimit ?? 0m;
            var prevStatus = line?.Status ?? CreditLineStatus.NotAuthorized;

            req.Approve(command.ApprovedLimit, ownerGuid, ownerName, command.ReviewNotes, nowUtc);

            if (line == null)
            {
                line = new CustomerCreditLine(customer.Id, req.CurrencyCode, nowUtc);
                line.ApproveInitial(req.ApprovedLimit!.Value, req.CurrencyCode, ownerGuid, ownerName, nowUtc);
                _customerCreditRepository.AddCreditLine(line);
                _customerCreditRepository.UpdateRequest(req);

                _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                    eventType: "RequestApproved",
                    actorGuid: ownerGuid,
                    actorName: ownerName,
                    actorRole: ownerRole,
                    customerId: customer.Id,
                    creditLineId: line.Id,
                    requestId: req.Id,
                    previousValueJson: SerializeJson(new { Status = prevStatus.ToString(), ApprovedLimit = prevLimit }),
                    newValueJson: SerializeJson(new { Status = line.Status.ToString(), line.ApprovedLimit }),
                    currencyCode: line.CurrencyCode,
                    notes: string.IsNullOrWhiteSpace(command.ReviewNotes)
                        ? $"Línea autorizada inicialmente por {CurrencyFormatter.Format(line.ApprovedLimit, line.CurrencyCode)}."
                        : command.ReviewNotes,
                    occurredAtUtc: nowUtc));
            }
            else if (line.Status != CreditLineStatus.Active)
            {
                line.ApproveInitial(req.ApprovedLimit!.Value, req.CurrencyCode, ownerGuid, ownerName, nowUtc);
                _customerCreditRepository.UpdateCreditLine(line);
                _customerCreditRepository.UpdateRequest(req);

                _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                    eventType: "RequestApproved",
                    actorGuid: ownerGuid,
                    actorName: ownerName,
                    actorRole: ownerRole,
                    customerId: customer.Id,
                    creditLineId: line.Id,
                    requestId: req.Id,
                    previousValueJson: SerializeJson(new { Status = prevStatus.ToString(), ApprovedLimit = prevLimit }),
                    newValueJson: SerializeJson(new { Status = line.Status.ToString(), line.ApprovedLimit }),
                    currencyCode: line.CurrencyCode,
                    notes: string.IsNullOrWhiteSpace(command.ReviewNotes)
                        ? $"Línea autorizada por {CurrencyFormatter.Format(line.ApprovedLimit, line.CurrencyCode)}."
                        : command.ReviewNotes,
                    occurredAtUtc: nowUtc));
            }
            else
            {
                // Limit increases on an active line take effect on the next business calendar day.
                var effectiveDate = businessToday.AddDays(1);
                line.ScheduleIncrease(req.ApprovedLimit!.Value, effectiveDate, ownerGuid, ownerName, nowUtc);
                _customerCreditRepository.UpdateCreditLine(line);
                _customerCreditRepository.UpdateRequest(req);

                _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                    eventType: "LimitIncreaseScheduled",
                    actorGuid: ownerGuid,
                    actorName: ownerName,
                    actorRole: ownerRole,
                    customerId: customer.Id,
                    creditLineId: line.Id,
                    requestId: req.Id,
                    previousValueJson: SerializeJson(new { ApprovedLimit = prevLimit }),
                    newValueJson: SerializeJson(new
                    {
                        ScheduledLimit = line.ScheduledLimit,
                        EffectiveDate = effectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    }),
                    currencyCode: line.CurrencyCode,
                    notes: string.IsNullOrWhiteSpace(command.ReviewNotes)
                        ? $"Aumento programado de {CurrencyFormatter.Format(prevLimit, line.CurrencyCode)} a {CurrencyFormatter.Format(line.ScheduledLimit!.Value, line.CurrencyCode)} vigente el {effectiveDate:dd/MM/yyyy}."
                        : command.ReviewNotes,
                    occurredAtUtc: nowUtc));
            }

            return BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: false);
        });
    }

    /// <inheritdoc />
    public CreditAuthorizationRequestDto RejectRequest(RejectCreditRequestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        EnsureOwnerOrAuditViolation("rechazar solicitudes de crédito", null, $"Intento sobre solicitud #{command.RequestId}");

        return ExecuteInTransaction(() =>
        {
            var nowUtc = _utcNow();
            var (ownerGuid, ownerName, ownerRole) = ResolveCurrentOwner();
            var req = _customerCreditRepository.GetRequestById(command.RequestId)
                ?? throw new ArgumentException("La solicitud de crédito especificada no existe.", nameof(command));
            var customer = GetRequiredCustomer(req.CustomerId);

            req.Reject(command.Reason, ownerGuid, ownerName, nowUtc);
            _customerCreditRepository.UpdateRequest(req);

            var line = _customerCreditRepository.GetCreditLineByCustomerId(customer.Id);
            if (req.RequestKind == CreditRequestKind.InitialAuthorization)
            {
                if (line == null)
                {
                    line = new CustomerCreditLine(customer.Id, req.CurrencyCode, nowUtc);
                    line.MarkRejected(ownerGuid, ownerName, nowUtc);
                    _customerCreditRepository.AddCreditLine(line);
                }
                else if (line.Status != CreditLineStatus.Active)
                {
                    line.MarkRejected(ownerGuid, ownerName, nowUtc);
                    _customerCreditRepository.UpdateCreditLine(line);
                }
            }

            _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                eventType: "RequestRejected",
                actorGuid: ownerGuid,
                actorName: ownerName,
                actorRole: ownerRole,
                customerId: customer.Id,
                creditLineId: line?.Id,
                requestId: req.Id,
                previousValueJson: SerializeJson(new { RequestStatus = "Pending", req.RequestedLimit }),
                newValueJson: SerializeJson(new { RequestStatus = "Rejected" }),
                currencyCode: req.CurrencyCode,
                notes: command.Reason.Trim(),
                occurredAtUtc: nowUtc));

            return ToRequestDto(req, customer);
        });
    }

    /// <inheritdoc />
    public CustomerCreditProfileDto OwnerSetCreditLimit(OwnerSetCreditLimitCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        EnsureOwnerOrAuditViolation("modificar cupos de crédito", command.CustomerId, $"Cupo intentado: {command.NewLimit}");

        if (command.NewLimit < 0m)
            throw new ArgumentOutOfRangeException(nameof(command), "El cupo no puede ser negativo.");

        return ExecuteInTransaction(() =>
        {
            var nowUtc = _utcNow();
            var settings = GetCurrentSettings();
            var currency = CurrencyFormatter.NormalizeCurrencyCode(settings.CurrencyCode);
            var businessToday = CreditPricingCalculator.ResolveBusinessDate(settings.BusinessTimeZoneId, nowUtc);
            var (ownerGuid, ownerName, ownerRole) = ResolveCurrentOwner();
            var customer = GetRequiredCustomer(command.CustomerId);

            var line = _customerCreditRepository.GetCreditLineByCustomerId(customer.Id);
            if (line != null)
                ApplyDueScheduledIncreaseInternal(line, businessToday, nowUtc);

            if (line == null || line.Status is CreditLineStatus.NotAuthorized or CreditLineStatus.Rejected)
            {
                if (command.NewLimit <= 0m)
                    throw new ArgumentOutOfRangeException(nameof(command), "El cupo inicial autorizado debe ser mayor a cero.");

                var isNew = line == null;
                line ??= new CustomerCreditLine(customer.Id, currency, nowUtc);
                line.ApproveInitial(command.NewLimit, currency, ownerGuid, ownerName, nowUtc);
                if (isNew)
                    _customerCreditRepository.AddCreditLine(line);
                else
                    _customerCreditRepository.UpdateCreditLine(line);

                ResolveMatchingPendingRequestOnDirectOwnerAction(customer.Id, line.ApprovedLimit, ownerGuid, ownerName, command.Notes, nowUtc);

                _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                    eventType: "LineAuthorized",
                    actorGuid: ownerGuid,
                    actorName: ownerName,
                    actorRole: ownerRole,
                    customerId: customer.Id,
                    creditLineId: line.Id,
                    previousValueJson: SerializeJson(new { ApprovedLimit = 0m }),
                    newValueJson: SerializeJson(new { Status = line.Status.ToString(), line.ApprovedLimit }),
                    currencyCode: line.CurrencyCode,
                    notes: string.IsNullOrWhiteSpace(command.Notes)
                        ? $"Autorización directa del propietario por {CurrencyFormatter.Format(line.ApprovedLimit, line.CurrencyCode)}."
                        : command.Notes.Trim(),
                    occurredAtUtc: nowUtc));
            }
            else if (command.NewLimit > line.ApprovedLimit)
            {
                var prevLimit = line.ApprovedLimit;
                var effectiveDate = businessToday.AddDays(1);
                line.ScheduleIncrease(command.NewLimit, effectiveDate, ownerGuid, ownerName, nowUtc);
                _customerCreditRepository.UpdateCreditLine(line);

                ResolveMatchingPendingRequestOnDirectOwnerAction(customer.Id, line.ScheduledLimit!.Value, ownerGuid, ownerName, command.Notes, nowUtc);

                _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                    eventType: "LimitIncreaseScheduled",
                    actorGuid: ownerGuid,
                    actorName: ownerName,
                    actorRole: ownerRole,
                    customerId: customer.Id,
                    creditLineId: line.Id,
                    previousValueJson: SerializeJson(new { ApprovedLimit = prevLimit }),
                    newValueJson: SerializeJson(new
                    {
                        ScheduledLimit = line.ScheduledLimit,
                        EffectiveDate = effectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    }),
                    currencyCode: line.CurrencyCode,
                    notes: string.IsNullOrWhiteSpace(command.Notes)
                        ? $"Aumento programado a {CurrencyFormatter.Format(line.ScheduledLimit!.Value, line.CurrencyCode)} vigente el {effectiveDate:dd/MM/yyyy}."
                        : command.Notes.Trim(),
                    occurredAtUtc: nowUtc));
            }
            else if (command.NewLimit < line.ApprovedLimit)
            {
                var previous = line.ReduceLimitImmediate(command.NewLimit, ownerGuid, ownerName, nowUtc);
                _customerCreditRepository.UpdateCreditLine(line);

                _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                    eventType: "LimitReduced",
                    actorGuid: ownerGuid,
                    actorName: ownerName,
                    actorRole: ownerRole,
                    customerId: customer.Id,
                    creditLineId: line.Id,
                    previousValueJson: SerializeJson(new { ApprovedLimit = previous }),
                    newValueJson: SerializeJson(new { ApprovedLimit = line.ApprovedLimit }),
                    currencyCode: line.CurrencyCode,
                    notes: string.IsNullOrWhiteSpace(command.Notes)
                        ? $"Reducción inmediata de cupo de {CurrencyFormatter.Format(previous, line.CurrencyCode)} a {CurrencyFormatter.Format(line.ApprovedLimit, line.CurrencyCode)}."
                        : command.Notes.Trim(),
                    occurredAtUtc: nowUtc));
            }

            return BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: false);
        });
    }

    /// <inheritdoc />
    public CustomerCreditProfileDto SuspendCreditLine(SuspendCreditLineCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        EnsureOwnerOrAuditViolation("suspender líneas de crédito", command.CustomerId, command.Reason);

        return ExecuteInTransaction(() =>
        {
            var nowUtc = _utcNow();
            var (ownerGuid, ownerName, ownerRole) = ResolveCurrentOwner();
            var customer = GetRequiredCustomer(command.CustomerId);
            var line = _customerCreditRepository.GetCreditLineByCustomerId(customer.Id)
                ?? throw new InvalidOperationException("El cliente no cuenta con una línea de crédito registrada.");

            var prevJson = SerializeJson(new { Status = line.Status.ToString(), line.ApprovedLimit, line.ScheduledLimit });
            line.Suspend(command.Reason, ownerGuid, ownerName, nowUtc);
            _customerCreditRepository.UpdateCreditLine(line);

            _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                eventType: "LineSuspended",
                actorGuid: ownerGuid,
                actorName: ownerName,
                actorRole: ownerRole,
                customerId: customer.Id,
                creditLineId: line.Id,
                previousValueJson: prevJson,
                newValueJson: SerializeJson(new { Status = line.Status.ToString(), line.SuspensionReason }),
                currencyCode: line.CurrencyCode,
                notes: command.Reason.Trim(),
                occurredAtUtc: nowUtc));

            return BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: false);
        });
    }

    /// <inheritdoc />
    public CustomerCreditProfileDto ReactivateCreditLine(ReactivateCreditLineCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        EnsureOwnerOrAuditViolation("reactivar líneas de crédito", command.CustomerId, command.Notes);

        return ExecuteInTransaction(() =>
        {
            var nowUtc = _utcNow();
            var (ownerGuid, ownerName, ownerRole) = ResolveCurrentOwner();
            var customer = GetRequiredCustomer(command.CustomerId);
            var line = _customerCreditRepository.GetCreditLineByCustomerId(customer.Id)
                ?? throw new InvalidOperationException("El cliente no cuenta con una línea de crédito registrada.");

            line.Reactivate(ownerGuid, ownerName, nowUtc);
            _customerCreditRepository.UpdateCreditLine(line);

            _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                eventType: "LineReactivated",
                actorGuid: ownerGuid,
                actorName: ownerName,
                actorRole: ownerRole,
                customerId: customer.Id,
                creditLineId: line.Id,
                previousValueJson: SerializeJson(new { Status = "Suspended" }),
                newValueJson: SerializeJson(new { Status = "Active", line.ApprovedLimit }),
                currencyCode: line.CurrencyCode,
                notes: string.IsNullOrWhiteSpace(command.Notes) ? "Línea de crédito reactivada por el propietario." : command.Notes.Trim(),
                occurredAtUtc: nowUtc));

            return BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: false);
        });
    }

    /// <inheritdoc />
    public void UpdateCreditFinancingSettings(UpdateCreditFinancingSettingsCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        EnsureOwnerOrAuditViolation(
            "configurar el porcentaje de financiación de crédito propio",
            null,
            $"Tasa mensual intentada: {command.MonthlyFinancingRatePercent}%");

        CreditPricingCalculator.ValidateMonthlyRateAgainstLegalCap(
            command.MonthlyFinancingRatePercent,
            command.MaxLegalAnnualRatePercent);

        if (command.DelinquencyGraceDays < 0)
            throw new ArgumentOutOfRangeException(nameof(command), "Los días de gracia por mora no pueden ser negativos.");

        var normalizedTz = string.IsNullOrWhiteSpace(command.BusinessTimeZoneId)
            ? AppSettings.DefaultBusinessTimeZoneId
            : command.BusinessTimeZoneId.Trim();
        _ = CreditPricingCalculator.ResolveTimeZone(normalizedTz);

        ExecuteInTransaction(() =>
        {
            var nowUtc = _utcNow();
            var (ownerGuid, ownerName, ownerRole) = ResolveCurrentOwner();
            var settings = _settingsRepository.Get();
            var prevJson = SerializeJson(new
            {
                settings.StoreCreditMonthlyFinancingRatePercent,
                settings.StoreCreditMaxLegalAnnualRatePercent,
                settings.StoreCreditDelinquencyGraceDays,
                settings.BusinessTimeZoneId
            });

            settings.Update(
                settings.BusinessName,
                settings.CurrencyCode,
                settings.DefaultLowStockThreshold,
                storeCreditMonthlyFinancingRatePercent: command.MonthlyFinancingRatePercent,
                storeCreditMaxLegalAnnualRatePercent: command.MaxLegalAnnualRatePercent,
                storeCreditDelinquencyGraceDays: command.DelinquencyGraceDays,
                businessTimeZoneId: normalizedTz);

            _settingsRepository.Save(settings);

            var ea = CreditPricingCalculator.ComputeEquivalentAnnualRatePercent(command.MonthlyFinancingRatePercent);
            _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                eventType: "FinancingConfigChanged",
                actorGuid: ownerGuid,
                actorName: ownerName,
                actorRole: ownerRole,
                previousValueJson: prevJson,
                newValueJson: SerializeJson(new
                {
                    settings.StoreCreditMonthlyFinancingRatePercent,
                    EquivalentAnnualRatePercent = ea,
                    settings.StoreCreditMaxLegalAnnualRatePercent,
                    settings.StoreCreditDelinquencyGraceDays,
                    settings.BusinessTimeZoneId
                }),
                currencyCode: settings.CurrencyCode,
                notes: $"Tasa mensual actualizada a {command.MonthlyFinancingRatePercent:0.##}% ({ea:0.##}% E.A., tope legal {command.MaxLegalAnnualRatePercent:0.##}% E.A.).",
                occurredAtUtc: nowUtc));

            return true;
        });
    }

    /// <inheritdoc />
    public CreditSalePreviewDto PreviewAuthorizedCreditSale(CreditSalePreviewRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "previsualizar una venta a crédito");

        var customer = GetRequiredCustomer(request.CustomerId);
        var profile = ExecuteInTransaction(() => BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: true));
        var settings = GetCurrentSettings();
        var currency = CurrencyFormatter.NormalizeCurrencyCode(settings.CurrencyCode);

        var (lines, subtotal, stockError) = ResolveCatalogLines(request.Items, currency);
        var calc = CreditPricingCalculator.Calculate(
            subtotal,
            settings.StoreCreditMonthlyFinancingRatePercent,
            request.InstallmentCount,
            request.InstallmentFrequency,
            currency);

        var remainingAfter = profile.AvailableCredit - calc.TotalFinanced;
        var blockReason = EvaluateSaleEligibility(settings, profile, lines.Count, subtotal, calc.TotalFinanced, stockError, currency);
        var businessToday = CreditPricingCalculator.ResolveBusinessDate(settings.BusinessTimeZoneId, _utcNow());
        var schedule = CreditPricingCalculator.BuildInstallmentSchedule(
            businessToday,
            calc.TotalFinanced,
            request.InstallmentCount,
            request.InstallmentFrequency,
            currency);
        decimal? minSubtotal = null;

        return new CreditSalePreviewDto(
            Customer: profile,
            Items: lines,
            CurrencyCode: currency,
            Subtotal: calc.Subtotal,
            MonthlyRatePercent: calc.MonthlyRatePercent,
            AppliedFinancingPercent: calc.AppliedFinancingPercent,
            FinancingAmount: calc.FinancingAmount,
            TotalFinanced: calc.TotalFinanced,
            InstallmentCount: request.InstallmentCount,
            InstallmentFrequency: request.InstallmentFrequency,
            EstimatedInstallmentAmount: calc.EstimatedInstallmentAmount,
            EquivalentAnnualRatePercent: calc.EquivalentAnnualRatePercent,
            RemainingCreditAfterSale: remainingAfter,
            CanConfirm: string.IsNullOrEmpty(blockReason),
            BlockReason: blockReason,
            FirstDueDate: schedule.Count > 0 ? schedule[0].DueDate : null,
            FinalDueDate: schedule.Count > 0 ? schedule[^1].DueDate : null,
            MinimumSubtotalRequired: minSubtotal,
            InstallmentSchedule: schedule);
    }

    /// <inheritdoc />
    public StoreCreditAccountDto CreateAuthorizedCreditSale(CreateAuthorizedCreditSaleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "registrar una venta a crédito");

        string? auditBlockEventType = null;
        string? auditBlockNotes = null;
        int? auditCustomerId = request.CustomerId;

        try
        {
            return ExecuteInTransaction(() =>
            {
                var nowUtc = _utcNow();
                var operationNow = nowUtc.ToLocalTime();
                var settings = GetCurrentSettings();
                var businessToday = CreditPricingCalculator.ResolveBusinessDate(settings.BusinessTimeZoneId, nowUtc);
                var scheduledDueDate = InstallmentScheduleCatalog.CalculateDueDate(
                    businessToday,
                    request.InstallmentCount,
                    request.InstallmentFrequency);
                var currency = CurrencyFormatter.NormalizeCurrencyCode(settings.CurrencyCode);
                var (actorGuid, actorName, actorRole) = ResolveCurrentActor();
                EnsureActiveSessionActorInDb(actorGuid);

                var explicitOperationId = string.IsNullOrWhiteSpace(request.OperationId)
                    ? string.Empty
                    : request.OperationId.Trim();
                if (!string.IsNullOrEmpty(explicitOperationId)
                    && _storeCreditRepository.GetAccountByOperationId(explicitOperationId) != null)
                {
                    throw new InvalidOperationException("Esta venta a crédito ya fue registrada anteriormente (operación duplicada).");
                }

                var customer = GetRequiredCustomer(request.CustomerId);
                var profile = BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: true);

                var (lines, subtotal, stockError) = ResolveCatalogLines(request.Items, currency);
                var calc = CreditPricingCalculator.Calculate(
                    subtotal,
                    settings.StoreCreditMonthlyFinancingRatePercent,
                    request.InstallmentCount,
                    request.InstallmentFrequency,
                    currency);

                var blockReason = EvaluateSaleEligibility(settings, profile, lines.Count, subtotal, calc.TotalFinanced, stockError, currency);
                if (!string.IsNullOrEmpty(blockReason))
                {
                    if (profile.IsDelinquent)
                        auditBlockEventType = "DelinquencyBlocked";
                    else if (profile.HasActiveLine && calc.TotalFinanced > profile.AvailableCredit)
                        auditBlockEventType = "LimitExceededBlocked";
                    auditBlockNotes = blockReason;
                    throw new InvalidOperationException(blockReason);
                }

                var resolvedOpId = !string.IsNullOrEmpty(explicitOperationId)
                    ? explicitOperationId
                    : $"OP-CSALE-{Guid.NewGuid():N}";

                var productSummary = string.Join(", ", lines.Select(l => $"{l.Quantity} x {l.ProductName}"));
                var account = new StoreCreditAccount(
                    customerName: customer.FullName,
                    originalAmount: calc.TotalFinanced,
                    productSummary: productSummary,
                    movementId: null,
                    dispatchId: null,
                    customerDocument: customer.CanonicalDocument,
                    customerPhone: customer.Phone,
                    dueDate: scheduledDueDate,
                    notes: request.Notes,
                    createdByGuid: actorGuid,
                    createdByName: actorName,
                    createdAt: operationNow,
                    currencyCode: currency,
                    installmentCount: request.InstallmentCount,
                    installmentFrequency: request.InstallmentFrequency,
                    customerId: customer.Id,
                    subtotalAmount: calc.Subtotal,
                    financingPercent: calc.AppliedFinancingPercent,
                    financingAmount: calc.FinancingAmount,
                    isLegacyManual: false,
                    operationId: resolvedOpId);

                _storeCreditRepository.AddAccount(account);

                var folio = $"#CR-{account.Id:0000}";
                var movementNotes = string.IsNullOrWhiteSpace(account.Notes)
                    ? $"Venta a crédito autorizado {folio} · {customer.FullName}"
                    : $"Venta a crédito autorizado {folio} · {customer.FullName} · {account.Notes}";

                var saleItems = new List<StoreCreditSaleItem>(lines.Count);
                foreach (var line in lines)
                {
                    var exitMovement = new StockMovement(
                        productId: line.ProductId,
                        quantity: line.Quantity,
                        movementType: MovementType.Exit,
                        notes: movementNotes,
                        date: operationNow,
                        performedByGuid: actorGuid,
                        performedByName: actorName,
                        paymentMethod: PaymentMethodType.StoreCredit,
                        paymentReference: folio,
                        customerName: customer.FullName,
                        unitPrice: line.UnitSalePrice,
                        netAmount: line.LineSubtotal,
                        currencyCode: currency,
                        productSku: line.ProductSku,
                        originType: MovementOriginType.Standard);

                    _movementRepository.Add(exitMovement);
                    _storeCreditRepository.AddStockMovementLink(account.Id, exitMovement.Id, line.ProductId, line.Quantity);

                    saleItems.Add(new StoreCreditSaleItem(
                        storeCreditAccountId: account.Id,
                        productId: line.ProductId,
                        productSku: line.ProductSku,
                        productName: line.ProductName,
                        isCombo: line.IsCombo,
                        quantity: line.Quantity,
                        unitSalePrice: line.UnitSalePrice,
                        lineSubtotal: line.LineSubtotal,
                        exitMovementId: exitMovement.Id));
                }

                _customerCreditRepository.AddSaleItems(saleItems);

                _storeCreditRepository.AddAuditEntry(new StoreCreditAuditEntry(
                    transactionId: resolvedOpId,
                    storeCreditAccountId: account.Id,
                    paymentId: null,
                    eventType: "Creation",
                    occurredAt: operationNow,
                    actorGuid: actorGuid,
                    actorName: actorName,
                    previousBalance: 0m,
                    newBalance: account.RemainingBalance,
                    amount: account.OriginalAmount,
                    paymentMethod: PaymentMethodType.StoreCredit,
                    previousStatus: StoreCreditStatus.Open,
                    newStatus: account.Status,
                    receiptReference: folio,
                    notes: $"Subtotal {CurrencyFormatter.Format(calc.Subtotal, currency)} + Financiación {calc.AppliedFinancingPercent:0.##}% ({CurrencyFormatter.Format(calc.FinancingAmount, currency)}) = {CurrencyFormatter.Format(calc.TotalFinanced, currency)}",
                    currencyCode: currency));

                _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                    eventType: "CreditSaleAuthorized",
                    actorGuid: actorGuid,
                    actorName: actorName,
                    actorRole: actorRole,
                    customerId: customer.Id,
                    creditLineId: profile.CreditLineId,
                    storeCreditAccountId: account.Id,
                    previousValueJson: SerializeJson(new { profile.UsedCredit, profile.AvailableCredit }),
                    newValueJson: SerializeJson(new
                    {
                        Folio = folio,
                        calc.Subtotal,
                        calc.AppliedFinancingPercent,
                        calc.FinancingAmount,
                        calc.TotalFinanced,
                        NewUsedCredit = profile.UsedCredit + calc.TotalFinanced,
                        NewAvailableCredit = Math.Max(0m, profile.AvailableCredit - calc.TotalFinanced)
                    }),
                    currencyCode: currency,
                    notes: $"Venta a crédito {folio} por {CurrencyFormatter.Format(calc.TotalFinanced, currency)} ({lines.Count} ítem(s)).",
                    occurredAtUtc: nowUtc));

                return MapAccountToDto(account, businessToday, settings.StoreCreditDelinquencyGraceDays);
            });
        }
        catch (InvalidOperationException) when (auditBlockEventType != null)
        {
            TryRecordBlockedEventOutsideTransaction(auditBlockEventType, auditCustomerId, auditBlockNotes ?? string.Empty);
            throw;
        }
    }

    /// <inheritdoc />
    public AuthorizedCreditValidationResult ValidateAndReserveForExternalCredit(
        string canonicalDocument,
        decimal subtotalAmount,
        int installmentCount,
        InstallmentFrequency frequency,
        string currencyCode,
        string sourceWorkflow)
    {
        RolePermissions.EnsureAuthenticated(_authService, "validar crédito autorizado");

        var parsedDoc = CustomerDocumentId.Parse(canonicalDocument, nameof(canonicalDocument));
        var customer = _customerCreditRepository.GetCustomerByCanonicalDocument(parsedDoc.CanonicalValue);
        if (customer == null)
        {
            throw new InvalidOperationException(
                $"El cliente con documento {parsedDoc.CanonicalValue} no está registrado ni tiene línea de crédito autorizada por el propietario.");
        }

        var settings = GetCurrentSettings();
        var normalizedCurrency = CurrencyFormatter.NormalizeCurrencyCode(
            string.IsNullOrWhiteSpace(currencyCode) ? settings.CurrencyCode : currencyCode);
        var profile = BuildCustomerProfileInternal(customer, persistDueScheduledIncrease: true);

        var calc = CreditPricingCalculator.Calculate(
            subtotalAmount,
            settings.StoreCreditMonthlyFinancingRatePercent,
            installmentCount,
            frequency,
            normalizedCurrency);

        var blockReason = EvaluateSaleEligibility(
            settings,
            profile,
            itemCount: 1,
            subtotal: calc.Subtotal,
            totalFinanced: calc.TotalFinanced,
            stockError: string.Empty,
            currency: normalizedCurrency);

        if (!string.IsNullOrEmpty(blockReason))
            throw new InvalidOperationException(blockReason);

        return new AuthorizedCreditValidationResult(
            CustomerId: customer.Id,
            CanonicalDocument: customer.CanonicalDocument,
            CustomerName: customer.FullName,
            CustomerPhone: customer.Phone,
            SubtotalAmount: calc.Subtotal,
            AppliedFinancingPercent: calc.AppliedFinancingPercent,
            FinancingAmount: calc.FinancingAmount,
            TotalFinancedAmount: calc.TotalFinanced,
            AvailableBeforeSale: profile.AvailableCredit);
    }

    /// <inheritdoc />
    public void RecordUnauthorizedAttempt(string actionDescription, int? customerId = null, string notes = "")
    {
        var detail = string.IsNullOrWhiteSpace(notes)
            ? $"Intento no autorizado para {actionDescription}."
            : $"Intento no autorizado para {actionDescription}: {notes.Trim()}";
        TryRecordBlockedEventOutsideTransaction("UnauthorizedAttempt", customerId, detail);
    }

    /// <inheritdoc />
    public IReadOnlyList<CreditGovernanceAuditLogDto> GetGovernanceAuditLogs(int? customerId = null, DateTime? fromUtc = null, DateTime? toUtc = null)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanViewEmployeeAudits, "consultar la auditoría de crédito propio");
        return _customerCreditRepository
            .GetGovernanceAuditLogs(customerId, fromUtc, toUtc)
            .Select(l => new CreditGovernanceAuditLogDto(
                l.Id,
                l.EventGuid,
                l.OccurredAtUtc,
                l.EventType,
                l.CustomerId,
                l.CreditLineId,
                l.RequestId,
                l.StoreCreditAccountId,
                l.ActorGuid,
                l.ActorName,
                l.ActorRole,
                l.PreviousValueJson,
                l.NewValueJson,
                l.CurrencyCode,
                l.Notes))
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlySet<int> GetComboProductIds() =>
        _marketComboRepository?.GetAllComboProductIds() ?? new HashSet<int>();

    private CustomerCreditProfileDto BuildCustomerProfileInternal(Customer customer, bool persistDueScheduledIncrease)
    {
        var settings = GetCurrentSettings();
        var nowUtc = _utcNow();
        var businessToday = CreditPricingCalculator.ResolveBusinessDate(settings.BusinessTimeZoneId, nowUtc);

        var line = _customerCreditRepository.GetCreditLineByCustomerId(customer.Id);
        if (line != null && persistDueScheduledIncrease)
            ApplyDueScheduledIncreaseInternal(line, businessToday, nowUtc);

        var lineCurrency = line != null && !string.IsNullOrWhiteSpace(line.CurrencyCode)
            ? line.CurrencyCode
            : CurrencyFormatter.NormalizeCurrencyCode(settings.CurrencyCode);

        var openAccounts = _storeCreditRepository.GetOpenAccountsByCustomer(customer.Id, customer.CanonicalDocument);
        var usedCredit = openAccounts.Sum(a => a.RemainingBalance);
        var graceDays = Math.Max(0, settings.StoreCreditDelinquencyGraceDays);
        var overdueCount = openAccounts.Count(a =>
            a.DueDate.HasValue && businessToday > a.DueDate.Value.Date.AddDays(graceDays));

        var approvedLimit = line?.Status == CreditLineStatus.Active || line?.Status == CreditLineStatus.Suspended
            ? line.ApprovedLimit
            : 0m;
        var availableCredit = line?.Status == CreditLineStatus.Active
            ? Math.Max(0m, approvedLimit - usedCredit)
            : 0m;

        var pendingRequest = _customerCreditRepository.GetPendingRequestByCustomerId(customer.Id);

        return new CustomerCreditProfileDto(
            CustomerId: customer.Id,
            CustomerGuid: customer.CustomerGuid,
            DocumentType: customer.DocumentType,
            DocumentNumber: customer.DocumentNumber,
            CanonicalDocument: customer.CanonicalDocument,
            FullName: customer.FullName,
            Phone: customer.Phone,
            Notes: customer.Notes,
            CreditLineId: line?.Id,
            LineStatus: line?.Status ?? CreditLineStatus.NotAuthorized,
            ApprovedLimit: approvedLimit,
            UsedCredit: usedCredit,
            AvailableCredit: availableCredit,
            CurrencyCode: lineCurrency,
            ApprovedAtUtc: line?.ApprovedAtUtc,
            OwnerGuid: line?.OwnerGuid,
            OwnerName: line?.OwnerName ?? string.Empty,
            ScheduledLimit: line?.ScheduledLimit,
            ScheduledEffectiveDate: line?.ScheduledEffectiveDate,
            SuspendedAtUtc: line?.SuspendedAtUtc,
            SuspensionReason: line?.SuspensionReason ?? string.Empty,
            OpenAccountsCount: openAccounts.Count,
            OverdueAccountsCount: overdueCount,
            IsDelinquent: overdueCount > 0,
            PendingRequest: pendingRequest != null ? ToRequestDto(pendingRequest, customer) : null);
    }

    private void ApplyDueScheduledIncreaseInternal(CustomerCreditLine line, DateTime businessToday, DateTime nowUtc)
    {
        if (!line.TryApplyScheduledIncrease(businessToday, nowUtc, out var previousLimit, out var newLimit))
            return;

        _customerCreditRepository.UpdateCreditLine(line);
        _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
            eventType: "LimitIncreaseApplied",
            actorGuid: line.OwnerGuid,
            actorName: string.IsNullOrWhiteSpace(line.OwnerName) ? "Sistema" : line.OwnerName,
            actorRole: "Propietario",
            customerId: line.CustomerId,
            creditLineId: line.Id,
            previousValueJson: SerializeJson(new { ApprovedLimit = previousLimit }),
            newValueJson: SerializeJson(new { ApprovedLimit = newLimit, BusinessDate = businessToday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }),
            currencyCode: line.CurrencyCode,
            notes: $"Aumento programado aplicado automáticamente al iniciar el día comercial {businessToday:dd/MM/yyyy}.",
            occurredAtUtc: nowUtc));
    }

    private (IReadOnlyList<CreditSalePreviewLineDto> Lines, decimal Subtotal, string StockError) ResolveCatalogLines(
        IReadOnlyList<CreditSaleItemRequest>? items,
        string currency)
    {
        if (items == null || items.Count == 0)
            return (Array.Empty<CreditSalePreviewLineDto>(), 0m, string.Empty);

        var grouped = items
            .GroupBy(i => i.ProductId)
            .Select(g => (ProductId: g.Key, Quantity: g.Sum(x => x.Quantity)))
            .ToList();

        var comboIds = _marketComboRepository?.GetAllComboProductIds() ?? new HashSet<int>();
        var result = new List<CreditSalePreviewLineDto>(grouped.Count);
        decimal subtotal = 0m;
        var stockErrors = new List<string>();

        foreach (var (productId, quantity) in grouped)
        {
            if (productId <= 0 || quantity <= 0)
            {
                stockErrors.Add("Cada producto o combo debe tener una cantidad mayor a cero.");
                continue;
            }

            var product = _productRepository.GetById(productId);
            if (product == null)
            {
                stockErrors.Add($"El producto #{productId} ya no existe en el catálogo.");
                continue;
            }

            if (product.SalePrice <= 0m)
            {
                stockErrors.Add($"El producto '{product.Name}' no tiene un precio de venta válido en el catálogo.");
                continue;
            }

            var availableStock = _movementRepository.GetStockSumByProductId(product.Id);
            if (availableStock < quantity)
                stockErrors.Add($"Stock insuficiente para '{product.Name}'. Disponible: {availableStock}, solicitado: {quantity}.");

            var lineSubtotal = PaymentMethodCatalog.NormalizeMonetaryAmount(product.SalePrice * quantity, currency);
            subtotal += lineSubtotal;

            result.Add(new CreditSalePreviewLineDto(
                ProductId: product.Id,
                ProductSku: product.SKU,
                ProductName: product.Name,
                IsCombo: comboIds.Contains(product.Id),
                Quantity: quantity,
                AvailableStock: availableStock,
                UnitSalePrice: product.SalePrice,
                LineSubtotal: lineSubtotal,
                CurrencyCode: currency));
        }

        return (result, subtotal, stockErrors.FirstOrDefault() ?? string.Empty);
    }

    private static string EvaluateSaleEligibility(
        AppSettings settings,
        CustomerCreditProfileDto profile,
        int itemCount,
        decimal subtotal,
        decimal totalFinanced,
        string stockError,
        string currency)
    {
        if (!settings.IsPaymentMethodEnabled(PaymentMethodType.StoreCredit))
            return "El medio de pago Crédito propio está desactivado en Ajustes.";

        if (profile.LineStatus == CreditLineStatus.Suspended)
            return "La línea de crédito del cliente está suspendida. Solo el propietario puede reactivarla.";

        if (!profile.HasActiveLine)
        {
            return profile.HasPendingRequest
                ? "El cliente tiene una solicitud de autorización pendiente de aprobación por el propietario."
                : "El cliente no tiene una línea de crédito autorizada por el propietario.";
        }

        if (profile.IsDelinquent)
        {
            return $"Cliente bloqueado por morosidad ({profile.OverdueAccountsCount} crédito(s) vencido(s)). Debe ponerse al día antes de nuevas compras a crédito.";
        }

        if (!string.Equals(profile.CurrencyCode, currency, StringComparison.OrdinalIgnoreCase))
            return $"La moneda de la línea ({profile.CurrencyCode}) no coincide con la moneda activa de la tienda ({currency}).";

        if (itemCount == 0)
            return "Agrega al menos un producto o combo del catálogo para calcular la venta a crédito.";

        if (!string.IsNullOrEmpty(stockError))
            return stockError;

        if (subtotal <= 0m)
            return "El subtotal de los productos seleccionados debe ser mayor a cero.";

        if (totalFinanced > profile.AvailableCredit)
        {
            return $"El total financiado ({CurrencyFormatter.Format(totalFinanced, currency)}) supera el cupo disponible ({CurrencyFormatter.Format(profile.AvailableCredit, currency)}).";
        }

        return string.Empty;
    }

    private void ResolveMatchingPendingRequestOnDirectOwnerAction(
        int customerId,
        decimal approvedLimit,
        Guid ownerGuid,
        string ownerName,
        string notes,
        DateTime nowUtc)
    {
        var pending = _customerCreditRepository.GetPendingRequestByCustomerId(customerId);
        if (pending == null)
            return;

        pending.Approve(approvedLimit, ownerGuid, ownerName, notes, nowUtc);
        _customerCreditRepository.UpdateRequest(pending);
    }

    private void EnsureOwnerOrAuditViolation(string actionDescription, int? customerId, string notes)
    {
        try
        {
            RolePermissions.EnsureOwner(_authService, actionDescription);
        }
        catch (InvalidOperationException)
        {
            RecordUnauthorizedAttempt(actionDescription, customerId, notes);
            throw;
        }
    }

    private void EnsureActiveSessionActorInDb(Guid? actorGuid)
    {
        if (_authService == null || _userRepository == null || !actorGuid.HasValue)
            return;

        var dbUser = _userRepository.GetByGuid(actorGuid.Value);
        if (dbUser == null || !dbUser.IsActive)
            throw new InvalidOperationException("La cuenta del usuario actual ya no está activa. Inicie sesión nuevamente.");
    }

    private void TryRecordBlockedEventOutsideTransaction(string eventType, int? customerId, string notes)
    {
        try
        {
            var (actorGuid, actorName, actorRole) = ResolveCurrentActor();
            _customerCreditRepository.AddGovernanceAuditLog(new CreditGovernanceAuditLog(
                eventType: eventType,
                actorGuid: actorGuid,
                actorName: actorName,
                actorRole: actorRole,
                customerId: customerId,
                currencyCode: ResolveActiveCurrency(),
                notes: notes,
                occurredAtUtc: _utcNow()));
        }
        catch (Exception)
        {
            // Never mask the primary security exception if audit persistence fails.
        }
    }

    private Customer GetRequiredCustomer(int customerId) =>
        _customerCreditRepository.GetCustomerById(customerId)
        ?? throw new ArgumentException("El cliente especificado no existe.", nameof(customerId));

    private AppSettings GetCurrentSettings() => _settingsService?.GetSettings() ?? _settingsRepository.Get();

    private string ResolveActiveCurrency() => CurrencyFormatter.NormalizeCurrencyCode(GetCurrentSettings().CurrencyCode);

    private (Guid? ActorGuid, string ActorName, string ActorRole) ResolveCurrentActor()
    {
        var user = _authService?.CurrentUser;
        if (user == null)
            return (null, "Sistema", "Sistema");

        var role = user.IsOwner ? "Propietario" : RolePermissions.GetLabel(user.Role);
        return (user.UserGuid, user.DisplayName, role);
    }

    private (Guid OwnerGuid, string OwnerName, string OwnerRole) ResolveCurrentOwner()
    {
        var user = _authService?.CurrentUser;
        if (user != null)
            return (user.UserGuid, user.DisplayName, "Propietario");

        return (Guid.Parse("00000000-0000-0000-0000-000000000001"), "Propietario", "Propietario");
    }

    private T ExecuteInTransaction<T>(Func<T> work) =>
        _unitOfWork != null ? _unitOfWork.ExecuteInTransaction(work) : work();

    private static string SerializeJson(object payload) => JsonSerializer.Serialize(payload);

    private static CreditAuthorizationRequestDto ToRequestDto(CreditAuthorizationRequest r, Customer? customer) => new(
        Id: r.Id,
        CustomerId: r.CustomerId,
        CustomerName: customer?.FullName ?? $"Cliente #{r.CustomerId}",
        CanonicalDocument: customer?.CanonicalDocument ?? string.Empty,
        RequestKind: r.RequestKind,
        Status: r.Status,
        RequestedLimit: r.RequestedLimit,
        ApprovedLimit: r.ApprovedLimit,
        CurrencyCode: r.CurrencyCode,
        Justification: r.Justification,
        RequestedByGuid: r.RequestedByGuid,
        RequestedByName: r.RequestedByName,
        RequestedAtUtc: r.RequestedAtUtc,
        ReviewedByGuid: r.ReviewedByGuid,
        ReviewedByName: r.ReviewedByName,
        ReviewedAtUtc: r.ReviewedAtUtc,
        ReviewNotes: r.ReviewNotes);

    private static StoreCreditAccountDto MapAccountToDto(
        StoreCreditAccount account,
        DateTime? referenceBusinessDate = null,
        int delinquencyGraceDays = 0) => new(
        Id: account.Id,
        CustomerName: account.CustomerName,
        CustomerDocument: account.CustomerDocument,
        CustomerPhone: account.CustomerPhone,
        MovementId: account.MovementId,
        DispatchId: account.DispatchId,
        ProductSummary: account.ProductSummary,
        OriginalAmount: account.OriginalAmount,
        PaidAmount: account.PaidAmount,
        RemainingBalance: account.RemainingBalance,
        Status: account.Status,
        CreatedAt: account.CreatedAt,
        DueDate: account.DueDate,
        UpdatedAt: account.UpdatedAt,
        Notes: account.Notes,
        CreatedByGuid: account.CreatedByGuid,
        CreatedByName: account.CreatedByName,
        InstallmentCount: account.InstallmentCount,
        InstallmentFrequency: account.InstallmentFrequency,
        SettledAt: account.SettledAt,
        CustomerCreditBalance: account.CustomerCreditBalance,
        CurrencyCode: account.CurrencyCode,
        CustomerId: account.CustomerId,
        SubtotalAmount: account.SubtotalAmount,
        FinancingPercent: account.FinancingPercent,
        FinancingAmount: account.FinancingAmount,
        IsLegacyManual: account.IsLegacyManual,
        ReferenceBusinessDate: referenceBusinessDate,
        DelinquencyGraceDays: Math.Max(0, delinquencyGraceDays));
}
