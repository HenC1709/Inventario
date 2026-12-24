using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Application service orchestrating dispatch creation (immediate stock reservation),
/// distance/time shipping fees, owner verification, halts, and automatic stock restoration on stop/return.
/// </summary>
public class DispatchManager : IDispatchService
{
    private readonly IDispatchRepository _dispatchRepository;
    private readonly IProductRepository _productRepository;
    private readonly IStockMovementRepository _movementRepository;
    private readonly ISettingsService _settingsService;
    private readonly IProductModificationRepository? _modificationRepository;
    private readonly IAuthService? _authService;
    private readonly IStoreCreditRepository? _storeCreditRepository;
    private readonly IUnitOfWork? _unitOfWork;
    private readonly IProofStorageService? _proofStorageService;
    private readonly ICustomerCreditService? _customerCreditService;

    /// <summary>
    /// Initializes a new instance of <see cref="DispatchManager"/>.
    /// </summary>
    public DispatchManager(
        IDispatchRepository dispatchRepository,
        IProductRepository productRepository,
        IStockMovementRepository movementRepository,
        ISettingsService settingsService,
        IProductModificationRepository? modificationRepository = null,
        IAuthService? authService = null,
        IStoreCreditRepository? storeCreditRepository = null,
        IUnitOfWork? unitOfWork = null,
        IProofStorageService? proofStorageService = null,
        ICustomerCreditService? customerCreditService = null)
    {
        _dispatchRepository = dispatchRepository ?? throw new ArgumentNullException(nameof(dispatchRepository));
        _productRepository = productRepository ?? throw new ArgumentNullException(nameof(productRepository));
        _movementRepository = movementRepository ?? throw new ArgumentNullException(nameof(movementRepository));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _modificationRepository = modificationRepository;
        _authService = authService;
        _storeCreditRepository = storeCreditRepository;
        _unitOfWork = unitOfWork;
        _proofStorageService = proofStorageService;
        _customerCreditService = customerCreditService;
    }

    /// <inheritdoc />
    public decimal CalculateShippingFee(decimal distanceKm, int estimatedMinutes)
    {
        if (distanceKm < 0m)
            throw new ArgumentOutOfRangeException(nameof(distanceKm), "La distancia no puede ser negativa.");
        if (estimatedMinutes < 0)
            throw new ArgumentOutOfRangeException(nameof(estimatedMinutes), "El tiempo estimado no puede ser negativo.");

        var settings = _settingsService.GetSettings();
        var raw = settings.ShippingBaseFee
            + (distanceKm * settings.ShippingRatePerKm)
            + (estimatedMinutes * settings.ShippingRatePerMinute);

        var decimals = string.Equals(settings.CurrencyCode, "COP", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
        return Math.Round(Math.Max(0m, raw), decimals, MidpointRounding.AwayFromZero);
    }

    /// <inheritdoc />
    public DispatchOrderDto CreatePendingDispatch(CreateDispatchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "registrar envíos");

        if (request.Quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "La cantidad a enviar debe ser mayor a cero.");

        if (request.DistanceKm < 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "La distancia en km no puede ser negativa.");

        if (request.EstimatedMinutes < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "El tiempo estimado en minutos no puede ser negativo.");

        if (request.CustomShippingFee.HasValue && request.CustomShippingFee.Value < 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "El costo de envío no puede ser negativo.");

        var recipient = (request.RecipientName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(recipient))
            throw new ArgumentException("El destinatario del envío es obligatorio.", nameof(request));

        var destination = (request.DestinationAddress ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(destination))
            throw new ArgumentException("La dirección o destino de envío es obligatorio.", nameof(request));

        return ExecuteInTransaction(() =>
        {
            var product = _productRepository.GetById(request.ProductId)
                ?? throw new ArgumentException("El producto especificado no existe.", nameof(request));

            var settings = _settingsService.GetSettings();

            if (!Enum.IsDefined(typeof(DispatchPaymentMethod), request.PaymentMethod))
                throw new ArgumentException("La modalidad de pago del envío no es válida.", nameof(request));

            if (request.SalePaymentMethod.HasValue
                && !Enum.IsDefined(typeof(PaymentMethodType), request.SalePaymentMethod.Value))
            {
                throw new ArgumentException("El medio de pago seleccionado para el envío no es válido.", nameof(request));
            }

            var isPrepaid = request.PaymentMethod == DispatchPaymentMethod.Prepaid;
            PaymentMethodType salePaymentMethod;
            if (isPrepaid)
            {
                if (request.SalePaymentMethod == PaymentMethodType.Cash)
                {
                    throw new ArgumentException(
                        "Un envío con pago previo no puede registrarse en Efectivo. Seleccione Transferencia, Tarjeta, Addi, Sistecrédito o Crédito Propio.",
                        nameof(request));
                }

                salePaymentMethod = request.SalePaymentMethod ?? PaymentMethodType.Transfer;
            }
            else
            {
                if (request.SalePaymentMethod.HasValue && request.SalePaymentMethod.Value != PaymentMethodType.Cash)
                {
                    throw new ArgumentException(
                        "Un envío contra entrega solo admite cobro en Efectivo.",
                        nameof(request));
                }

                salePaymentMethod = PaymentMethodType.Cash;
            }

            if (!settings.IsPaymentMethodEnabled(salePaymentMethod))
            {
                throw new InvalidOperationException(
                    $"El medio de pago {PaymentMethodCatalog.GetLabel(salePaymentMethod)} está desactivado en Ajustes.");
            }

            var referenceCode = isPrepaid ? (request.ReferenceCode ?? string.Empty).Trim() : string.Empty;
            if (isPrepaid && salePaymentMethod != PaymentMethodType.StoreCredit && string.IsNullOrWhiteSpace(referenceCode))
            {
                var refMessage = PaymentMethodCatalog.RequiresApprovalReference(salePaymentMethod)
                    ? $"En envíos por {PaymentMethodCatalog.GetLabel(salePaymentMethod)}, el código de aprobación o referencia es obligatorio."
                    : "En pago previo, el número de referencia o comprobante es obligatorio.";
                throw new ArgumentException(refMessage, nameof(request));
            }

            var originChannel = (request.OriginChannel ?? string.Empty).Trim();
            var rawPlatform = isPrepaid ? (request.PaymentPlatform ?? string.Empty).Trim() : string.Empty;
            var paymentPlatform = isPrepaid
                ? (string.IsNullOrWhiteSpace(rawPlatform) && salePaymentMethod != PaymentMethodType.Transfer
                    ? PaymentMethodCatalog.GetLabel(salePaymentMethod)
                    : rawPlatform)
                : string.Empty;
            var rawProofPath = isPrepaid ? (request.ProofFilePath ?? string.Empty).Trim() : string.Empty;
            var proofFilePath = string.Empty;
            if (!string.IsNullOrWhiteSpace(rawProofPath))
            {
                proofFilePath = _proofStorageService != null
                    ? _proofStorageService.StoreValidatedProof(rawProofPath)
                    : ProofFileValidator.ValidateProofFile(rawProofPath);
            }
            var courierName = isPrepaid ? string.Empty : (request.CourierName ?? string.Empty).Trim();
            var shippingPaidByCustomer = !isPrepaid && request.ShippingPaidByCustomerOnDelivery;

            var previousStock = CalculateProductStock(product.Id);
            if (previousStock < request.Quantity)
            {
                throw new InvalidOperationException(
                    $"Stock insuficiente para reservar el envío. Disponible: {previousStock}, solicitado: {request.Quantity}.");
            }

            var shippingFee = request.CustomShippingFee ?? CalculateShippingFee(request.DistanceKm, request.EstimatedMinutes);
            var subtotalAmount = product.SalePrice * request.Quantity;
            var storeBillableBaseAmount = shippingPaidByCustomer
                ? subtotalAmount
                : subtotalAmount + shippingFee;

            AuthorizedCreditValidationResult? authorizedCredit = null;
            if (salePaymentMethod == PaymentMethodType.StoreCredit)
            {
                var parsedDoc = CustomerDocumentId.Parse(request.CustomerDocument, nameof(request));

                InstallmentScheduleCatalog.Validate(request.CreditInstallmentCount, request.CreditInstallmentFrequency);

                if (_customerCreditService != null)
                {
                    authorizedCredit = _customerCreditService.ValidateAndReserveForExternalCredit(
                        parsedDoc.CanonicalValue,
                        storeBillableBaseAmount,
                        request.CreditInstallmentCount,
                        request.CreditInstallmentFrequency,
                        settings.CurrencyCode,
                        "Dispatch");
                }
            }
            var commissionPercent = settings.GetCommissionPercent(salePaymentMethod);
            var breakdown = PaymentMethodCatalog.CalculateFeeBreakdown(
                storeBillableBaseAmount,
                commissionPercent,
                settings.CreditFeeMode,
                settings.CurrencyCode);

            var paymentLabel = isPrepaid
                ? (salePaymentMethod == PaymentMethodType.Transfer ? "Pago previo" : PaymentMethodCatalog.GetLabel(salePaymentMethod))
                : "Contra entrega";

            var noteParts = new List<string>
            {
                $"Reserva envío ({paymentLabel}) a {recipient} ({destination})"
            };
            if (!string.IsNullOrWhiteSpace(originChannel))
                noteParts.Add($"Canal: {originChannel}");
            if (!string.IsNullOrWhiteSpace(paymentPlatform) && !string.Equals(paymentPlatform, paymentLabel, StringComparison.OrdinalIgnoreCase))
                noteParts.Add($"Medio: {paymentPlatform}");
            if (!string.IsNullOrWhiteSpace(referenceCode))
                noteParts.Add($"Ref: {referenceCode}");
            if (!string.IsNullOrWhiteSpace(courierName))
                noteParts.Add($"Repartidor: {courierName}");
            if (shippingPaidByCustomer)
                noteParts.Add("Domicilio lo paga el cliente al recibir");
            if (!string.IsNullOrWhiteSpace(request.Notes))
                noteParts.Add(request.Notes.Trim());

            var (actorGuid, actor) = ResolveCurrentActorIdentity();
            var movementNote = string.Join(" · ", noteParts);
            var movement = new StockMovement(
                product.Id,
                request.Quantity,
                MovementType.Exit,
                movementNote,
                DateTime.Now,
                actorGuid,
                actor,
                salePaymentMethod,
                referenceCode,
                salePaymentMethod == PaymentMethodType.StoreCredit ? recipient : string.Empty,
                commissionPercent,
                breakdown.FeeAmount,
                breakdown.StoreNetAmount,
                breakdown.AddedToCustomer,
                unitPrice: product.SalePrice,
                currencyCode: settings.CurrencyCode,
                productSku: product.SKU,
                originType: MovementOriginType.Dispatch,
                shippingFee: shippingPaidByCustomer ? 0m : shippingFee);
            _movementRepository.Add(movement);

            var order = new DispatchOrder(
                movement.Id,
                product.Id,
                product.SKU,
                product.Name,
                request.Quantity,
                product.SalePrice,
                request.DistanceKm,
                request.EstimatedMinutes,
                shippingFee,
                request.PaymentMethod,
                recipient,
                destination,
                referenceCode,
                request.Notes,
                actor,
                movement.Date,
                originChannel,
                paymentPlatform,
                proofFilePath,
                courierName,
                shippingPaidByCustomer,
                actorGuid,
                salePaymentMethod,
                commissionPercent,
                breakdown.FeeAmount,
                breakdown.AddedToCustomer,
                settings.CurrencyCode);

            _dispatchRepository.Add(order);

            if (salePaymentMethod == PaymentMethodType.StoreCredit && _storeCreditRepository != null)
            {
                var creditAccount = new StoreCreditAccount(
                    customerName: authorizedCredit?.CustomerName ?? recipient,
                    originalAmount: authorizedCredit?.TotalFinancedAmount ?? order.TotalAmount,
                    productSummary: $"{order.Quantity} x {order.ProductName} (Envío #ENV-{order.Id:0000})",
                    movementId: movement.Id,
                    dispatchId: order.Id,
                    customerDocument: authorizedCredit?.CanonicalDocument ?? request.CustomerDocument,
                    customerPhone: !string.IsNullOrWhiteSpace(request.CustomerPhone)
                        ? request.CustomerPhone
                        : (authorizedCredit?.CustomerPhone ?? string.Empty),
                    dueDate: null,
                    notes: request.Notes,
                    createdByGuid: actorGuid,
                    createdByName: actor,
                    createdAt: order.CreatedAt,
                    currencyCode: settings.CurrencyCode,
                    installmentCount: request.CreditInstallmentCount,
                    installmentFrequency: request.CreditInstallmentFrequency,
                    customerId: authorizedCredit?.CustomerId,
                    subtotalAmount: authorizedCredit?.SubtotalAmount,
                    financingPercent: authorizedCredit?.AppliedFinancingPercent ?? 0m,
                    financingAmount: authorizedCredit?.FinancingAmount ?? 0m);
                _storeCreditRepository.AddAccount(creditAccount);
            }

            var newStock = previousStock - request.Quantity;
            var auditParts = new List<string>
            {
                $"#ENV-{order.Id:0000}",
                paymentLabel
            };
            if (!string.IsNullOrWhiteSpace(paymentPlatform))
                auditParts.Add(paymentPlatform);
            if (!string.IsNullOrWhiteSpace(originChannel))
                auditParts.Add(originChannel);
            auditParts.Add($"{recipient} ({request.DistanceKm:0.##} km, {request.EstimatedMinutes} min)");

            RecordModification(
                product.Id,
                product.SKU,
                product.Name,
                "Envío pendiente",
                -request.Quantity,
                previousStock,
                newStock,
                actor,
                string.Join(" · ", auditParts),
                order.CreatedAt,
                actorGuid);

            return ToDto(order);
        });
    }

    /// <inheritdoc />
    public DispatchOrderDto ApproveDispatch(int dispatchId, string reviewNotes = "")
    {
        EnsureAdministrator("aprobar envíos");
        return ExecuteInTransaction(() =>
        {
            var order = GetRequiredOrder(dispatchId);
            EnsureLinkedStoreCreditNotCancelled(order, "aprobar");
            var (actorGuid, actor) = ResolveCurrentActorIdentity();

            order.Approve(actor, reviewNotes, reviewedByGuid: actorGuid);
            _dispatchRepository.Update(order);

            var currentStock = CalculateProductStock(order.ProductId);
            var detail = string.IsNullOrWhiteSpace(reviewNotes)
                ? $"#ENV-{order.Id:0000} aceptado para impresión de ticket"
                : $"#ENV-{order.Id:0000} aceptado · {reviewNotes.Trim()}";

            RecordModification(
                order.ProductId,
                order.ProductSku,
                order.ProductName,
                "Envío aceptado",
                0,
                currentStock,
                currentStock,
                actor,
                detail,
                order.UpdatedAt,
                actorGuid);

            return ToDto(order);
        });
    }

    /// <inheritdoc />
    public DispatchOrderDto MarkDispatched(int dispatchId, string reviewNotes = "")
    {
        EnsureAdministrator("marcar envíos como despachados");
        return ExecuteInTransaction(() =>
        {
            var order = GetRequiredOrder(dispatchId);
            EnsureLinkedStoreCreditNotCancelled(order, "marcar como despachado");
            var (actorGuid, actor) = ResolveCurrentActorIdentity();

            order.MarkDispatched(actor, reviewNotes, reviewedByGuid: actorGuid);
            _dispatchRepository.Update(order);

            var currentStock = CalculateProductStock(order.ProductId);
            var detail = string.IsNullOrWhiteSpace(reviewNotes)
                ? $"#ENV-{order.Id:0000} entregado a transporte"
                : $"#ENV-{order.Id:0000} despachado · {reviewNotes.Trim()}";

            RecordModification(
                order.ProductId,
                order.ProductSku,
                order.ProductName,
                "Envío despachado",
                0,
                currentStock,
                currentStock,
                actor,
                detail,
                order.UpdatedAt,
                actorGuid);

            return ToDto(order);
        });
    }

    /// <inheritdoc />
    public DispatchOrderDto RegisterDispatchCollection(
        int dispatchId,
        PaymentMethodType? effectivePaymentMethod = null,
        DateTime? collectedAt = null)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanCollectDispatchPayment, "registrar el cobro de envíos");

        return ExecuteInTransaction(() =>
        {
            var order = GetRequiredOrder(dispatchId);
            var settings = _settingsService.GetSettings();
            var paymentMethod = effectivePaymentMethod ?? order.SalePaymentMethod;

            if (order.SalePaymentMethod == PaymentMethodType.StoreCredit)
            {
                throw new InvalidOperationException(
                    "Los envíos a Crédito propio se cobran mediante abonos en el módulo Cartera.");
            }

            if (paymentMethod == PaymentMethodType.StoreCredit || !Enum.IsDefined(paymentMethod))
                throw new ArgumentException("El medio de pago seleccionado no es válido para registrar el cobro.", nameof(effectivePaymentMethod));

            if (!settings.IsPaymentMethodEnabled(paymentMethod))
            {
                throw new InvalidOperationException(
                    $"El medio de pago {PaymentMethodCatalog.GetLabel(paymentMethod)} está desactivado en Ajustes.");
            }

            var (actorGuid, actor) = ResolveCurrentActorIdentity();
            order.RegisterCollection(actorGuid, actor, paymentMethod, collectedAt);
            if (!_dispatchRepository.TryPersistCollection(order))
                throw new InvalidOperationException("El cobro de este envío ya fue registrado anteriormente o su estado cambió.");

            var currentStock = CalculateProductStock(order.ProductId);
            RecordModification(
                order.ProductId,
                order.ProductSku,
                order.ProductName,
                "Cobro de envío",
                0,
                currentStock,
                currentStock,
                actor,
                $"#ENV-{order.Id:0000} cobrado ({PaymentMethodCatalog.GetLabel(paymentMethod)})",
                order.CollectedAt!.Value,
                actorGuid);

            return ToDto(order);
        });
    }

    /// <inheritdoc />
    public DispatchOrderDto RegisterDispatchRefund(
        int dispatchId,
        PaymentMethodType refundPaymentMethod,
        DateTime? refundedAt = null)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanRefundDispatchPayment, "registrar reembolsos de envíos");

        if (refundPaymentMethod == PaymentMethodType.StoreCredit || !PaymentMethodCatalog.IsInstallmentMethod(refundPaymentMethod))
            throw new ArgumentException("El medio de devolución seleccionado no es válido.", nameof(refundPaymentMethod));

        return ExecuteInTransaction(() =>
        {
            var order = GetRequiredOrder(dispatchId);
            var settings = _settingsService.GetSettings();

            if (order.SalePaymentMethod == PaymentMethodType.StoreCredit)
            {
                throw new InvalidOperationException(
                    "Los envíos a Crédito propio gestionan sus devoluciones mediante el módulo Cartera.");
            }

            if (!settings.IsPaymentMethodEnabled(refundPaymentMethod))
            {
                throw new InvalidOperationException(
                    $"El medio de pago {PaymentMethodCatalog.GetLabel(refundPaymentMethod)} está desactivado en Ajustes.");
            }

            var (actorGuid, actor) = ResolveCurrentActorIdentity();
            order.RegisterRefund(actorGuid, actor, refundPaymentMethod, refundedAt);
            if (!_dispatchRepository.TryPersistRefund(order))
                throw new InvalidOperationException("El reembolso de este envío ya fue registrado anteriormente o su estado cambió.");

            var currentStock = CalculateProductStock(order.ProductId);
            RecordModification(
                order.ProductId,
                order.ProductSku,
                order.ProductName,
                "Reembolso de envío",
                0,
                currentStock,
                currentStock,
                actor,
                $"#ENV-{order.Id:0000} reembolsado ({PaymentMethodCatalog.GetLabel(refundPaymentMethod)})",
                order.RefundedAt!.Value,
                actorGuid);

            return ToDto(order);
        });
    }

    /// <inheritdoc />
    public DispatchOrderDto StopDispatch(int dispatchId, string reason)
    {
        EnsureAdministrator("detener envíos");
        return ExecuteInTransaction(() =>
        {
            var order = GetRequiredOrder(dispatchId);
            var (actorGuid, actor) = ResolveCurrentActorIdentity();
            var shouldRestore = !order.StockRestored;

            order.Stop(actor, reason, reviewedByGuid: actorGuid);
            _dispatchRepository.Update(order);
            CancelLinkedStoreCredit(order, $"Envío #ENV-{order.Id:0000} detenido: {order.ReviewNotes}", actorGuid, actor);

            var previousStock = CalculateProductStock(order.ProductId);
            var restoredDelta = 0;

            if (shouldRestore)
            {
                var restoreNote = $"Reintegro por envío detenido #ENV-{order.Id:0000}: {order.ReviewNotes}";
                var restoreCurrency = string.IsNullOrWhiteSpace(order.CurrencyCode)
                    ? _settingsService.GetSettings().CurrencyCode
                    : order.CurrencyCode;
                _movementRepository.Add(new StockMovement(
                    order.ProductId,
                    order.Quantity,
                    MovementType.Entry,
                    restoreNote,
                    order.UpdatedAt,
                    actorGuid,
                    actor,
                    unitPrice: order.UnitPrice,
                    currencyCode: restoreCurrency,
                    productSku: order.ProductSku,
                    originType: MovementOriginType.DispatchRestore));
                restoredDelta = order.Quantity;
            }

            RecordModification(
                order.ProductId,
                order.ProductSku,
                order.ProductName,
                "Envío detenido",
                restoredDelta,
                previousStock,
                previousStock + restoredDelta,
                actor,
                $"#ENV-{order.Id:0000} detenido · {order.ReviewNotes}",
                order.UpdatedAt,
                actorGuid);

            return ToDto(order);
        });
    }

    /// <inheritdoc />
    public DispatchOrderDto ReturnDispatch(int dispatchId, string reason)
    {
        EnsureAdministrator("registrar devoluciones de envíos");
        return ExecuteInTransaction(() =>
        {
            var order = GetRequiredOrder(dispatchId);
            var (actorGuid, actor) = ResolveCurrentActorIdentity();
            var shouldRestore = !order.StockRestored;

            order.MarkReturned(actor, reason, reviewedByGuid: actorGuid);
            _dispatchRepository.Update(order);
            CancelLinkedStoreCredit(order, $"Devolución envío #ENV-{order.Id:0000}: {order.ReviewNotes}", actorGuid, actor);

            var previousStock = CalculateProductStock(order.ProductId);
            var restoredDelta = 0;

            if (shouldRestore)
            {
                var restoreNote = $"Devolución de envío #ENV-{order.Id:0000}: {order.ReviewNotes}";
                var restoreCurrency = string.IsNullOrWhiteSpace(order.CurrencyCode)
                    ? _settingsService.GetSettings().CurrencyCode
                    : order.CurrencyCode;
                _movementRepository.Add(new StockMovement(
                    order.ProductId,
                    order.Quantity,
                    MovementType.Entry,
                    restoreNote,
                    order.UpdatedAt,
                    actorGuid,
                    actor,
                    unitPrice: order.UnitPrice,
                    currencyCode: restoreCurrency,
                    productSku: order.ProductSku,
                    originType: MovementOriginType.DispatchRestore));
                restoredDelta = order.Quantity;
            }

            RecordModification(
                order.ProductId,
                order.ProductSku,
                order.ProductName,
                "Devolución de envío",
                restoredDelta,
                previousStock,
                previousStock + restoredDelta,
                actor,
                $"#ENV-{order.Id:0000} devuelto · {order.ReviewNotes}",
                order.UpdatedAt,
                actorGuid);

            return ToDto(order);
        });
    }

    /// <inheritdoc />
    public IEnumerable<DispatchOrderDto> GetDispatches(DispatchFilter? filter = null)
    {
        IEnumerable<DispatchOrder> query = _dispatchRepository.GetAll();

        if (filter != null)
        {
            if (filter.StoppedOrReturnedOnly)
                query = query.Where(o => o.Status is DispatchStatus.Stopped or DispatchStatus.Returned);
            else if (filter.Status.HasValue)
                query = query.Where(o => o.Status == filter.Status.Value);

            if (filter.PaymentMethod.HasValue)
                query = query.Where(o => o.PaymentMethod == filter.PaymentMethod.Value);

            if (filter.CreatedByGuid.HasValue)
            {
                var creatorGuid = filter.CreatedByGuid.Value;
                query = query.Where(o => o.CreatedByGuid == creatorGuid);
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
            {
                var term = filter.SearchTerm.Trim();
                query = query.Where(o =>
                    o.RecipientName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.DestinationAddress.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.ProductName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.ProductSku.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.ReferenceCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.OriginChannel.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.PaymentPlatform.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.CourierName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.CreatedBy.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || $"#ENV-{o.Id:0000}".Contains(term, StringComparison.OrdinalIgnoreCase));
            }
        }

        return query
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Select(ToDto)
            .ToList();
    }

    /// <inheritdoc />
    public int GetPendingCount() =>
        _dispatchRepository.CountByStatus(DispatchStatus.PendingReview);

    /// <inheritdoc />
    public DispatchTicketDto BuildTicketDto(int dispatchId)
    {
        EnsureAdministrator("generar o imprimir tickets de envío");

        var order = GetRequiredOrder(dispatchId);
        if (order.Status is not (DispatchStatus.Approved or DispatchStatus.Dispatched))
        {
            throw new InvalidOperationException(
                "El ticket de envío solo puede imprimirse cuando el envío ha sido aceptado por el administrador.");
        }

        var dto = ToDto(order);
        return new DispatchTicketDto(
            DispatchId: order.Id,
            MovementId: order.MovementId,
            Date: order.CreatedAt,
            ProductId: order.ProductId,
            ProductSku: order.ProductSku,
            ProductName: order.ProductName,
            Quantity: order.Quantity,
            UnitPrice: order.UnitPrice,
            TotalAmount: dto.StoreCollectableAmount,
            RecipientName: order.RecipientName,
            DestinationAddress: order.DestinationAddress,
            ReferenceCode: order.ReferenceCode,
            Notes: string.IsNullOrWhiteSpace(order.ReviewNotes) ? order.Notes : $"{order.Notes} · {order.ReviewNotes}".Trim(' ', '·'),
            DispatchedBy: string.IsNullOrWhiteSpace(order.ReviewedBy) ? order.CreatedBy : order.ReviewedBy,
            ShippingFee: order.ShippingFee,
            DistanceKm: order.DistanceKm,
            EstimatedMinutes: order.EstimatedMinutes,
            PaymentMethodLabel: dto.PaymentMethodLabel,
            SubtotalAmount: order.SubtotalAmount,
            OriginChannel: order.OriginChannel,
            PaymentPlatform: order.PaymentPlatform,
            CourierName: order.CourierName,
            ShippingPaidByCustomerOnDelivery: order.ShippingPaidByCustomerOnDelivery,
            SalePaymentMethodLabel: dto.SalePaymentMethodLabel,
            CommissionAmount: order.CommissionAmount,
            CommissionPercent: order.CommissionPercent,
            FeeAddedToCustomer: order.FeeAddedToCustomer);
    }

    private T ExecuteInTransaction<T>(Func<T> work) =>
        _unitOfWork != null ? _unitOfWork.ExecuteInTransaction(work) : work();

    private void EnsureLinkedStoreCreditNotCancelled(DispatchOrder order, string actionVerb)
    {
        if (_storeCreditRepository == null || order.SalePaymentMethod != PaymentMethodType.StoreCredit)
            return;

        var account = _storeCreditRepository.GetAccountByDispatchId(order.Id);
        if (account != null && account.Status == StoreCreditStatus.Cancelled)
        {
            throw new InvalidOperationException(
                $"No se puede {actionVerb} el envío #ENV-{order.Id:0000} porque su crédito propio vinculado (#CR-{account.Id:0000}) ya fue anulado.");
        }
    }

    private void CancelLinkedStoreCredit(DispatchOrder order, string reason, Guid? actorGuid, string actorName)
    {
        if (_storeCreditRepository == null || order.SalePaymentMethod != PaymentMethodType.StoreCredit)
            return;

        var account = _storeCreditRepository.GetAccountByDispatchId(order.Id);
        if (account == null || account.Status == StoreCreditStatus.Cancelled)
            return;

        var previousBalance = account.RemainingBalance;
        var previousStatus = account.Status;
        var refundedAmount = account.RefundAndCancel(reason, order.UpdatedAt);
        var refundCurrency = string.IsNullOrWhiteSpace(account.CurrencyCode)
            ? (string.IsNullOrWhiteSpace(order.CurrencyCode) ? _settingsService.GetSettings().CurrencyCode : order.CurrencyCode)
            : account.CurrencyCode;

        StoreCreditPayment? refundEntry = null;
        if (refundedAmount > 0m)
        {
            refundEntry = StoreCreditPayment.CreateRefund(
                storeCreditAccountId: account.Id,
                refundAmount: refundedAmount,
                paymentMethod: PaymentMethodType.Cash,
                referenceCode: $"REF-ENV-{order.Id:0000}",
                notes: $"Reembolso/nota crédito automático: {reason}",
                receivedByGuid: actorGuid,
                receivedByName: actorName,
                date: order.UpdatedAt,
                currencyCode: refundCurrency);
            _storeCreditRepository.AddPayment(refundEntry);
        }

        _storeCreditRepository.UpdateAccount(account);
        _storeCreditRepository.AddAuditEntry(new StoreCreditAuditEntry(
            transactionId: $"OP-ENVREF-{order.Id}-{Guid.NewGuid():N}",
            storeCreditAccountId: account.Id,
            paymentId: refundEntry?.Id,
            eventType: refundedAmount > 0m ? "Refund" : "Cancellation",
            occurredAt: order.UpdatedAt,
            actorGuid: actorGuid,
            actorName: actorName,
            previousBalance: previousBalance,
            newBalance: account.RemainingBalance,
            amount: refundedAmount > 0m ? -refundedAmount : 0m,
            paymentMethod: refundedAmount > 0m ? PaymentMethodType.Cash : null,
            previousStatus: previousStatus,
            newStatus: account.Status,
            receiptReference: refundEntry?.ReferenceCode ?? $"#ENV-{order.Id:0000}",
            notes: $"Envío #ENV-{order.Id:0000}: {reason}",
            currencyCode: refundCurrency));
    }

    private DispatchOrder GetRequiredOrder(int dispatchId)
    {
        if (dispatchId <= 0)
            throw new ArgumentOutOfRangeException(nameof(dispatchId), "El identificador del envío debe ser mayor a cero.");

        return _dispatchRepository.GetById(dispatchId)
            ?? throw new ArgumentException("El envío especificado no existe.", nameof(dispatchId));
    }

    private void EnsureAdministrator(string actionDescription)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanApproveDispatches, actionDescription);
    }

    private int CalculateProductStock(int productId) =>
        _movementRepository.GetStockSumByProductId(productId);

    private (Guid? ActorGuid, string ActorName) ResolveCurrentActorIdentity()
    {
        var user = _authService?.CurrentUser;
        if (user == null)
            return (null, "Sistema");

        var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName;
        return (user.UserGuid, name);
    }

    private void RecordModification(
        int productId,
        string sku,
        string name,
        string actionType,
        int delta,
        int previousStock,
        int newStock,
        string actor,
        string notes,
        DateTime date,
        Guid? actorGuid = null)
    {
        _modificationRepository?.Add(new ProductModification(
            productId,
            sku,
            name,
            actionType,
            delta,
            previousStock,
            newStock,
            actor,
            notes,
            date,
            actorGuid));
    }

    private static DispatchOrderDto ToDto(DispatchOrder order)
    {
        return new DispatchOrderDto(
            order.Id,
            order.CreatedAt,
            order.UpdatedAt,
            order.MovementId,
            order.ProductId,
            order.ProductSku,
            order.ProductName,
            order.Quantity,
            order.UnitPrice,
            order.SubtotalAmount,
            order.DistanceKm,
            order.EstimatedMinutes,
            order.ShippingFee,
            order.TotalAmount,
            order.PaymentMethod,
            order.Status,
            order.RecipientName,
            order.DestinationAddress,
            order.ReferenceCode,
            order.Notes,
            order.CreatedBy,
            order.ReviewedBy,
            order.ReviewNotes,
            order.StockRestored,
            order.OriginChannel,
            order.PaymentPlatform,
            order.ProofFilePath,
            order.CourierName,
            order.ShippingPaidByCustomerOnDelivery,
            order.CreatedByGuid,
            order.ReviewedByGuid,
            order.SalePaymentMethod,
            order.CommissionPercent,
            order.CommissionAmount,
            order.FeeAddedToCustomer,
            order.CollectedAt,
            order.CollectedByGuid,
            order.CollectedByName,
            order.CollectedAmount,
            order.CollectedPaymentMethod,
            order.RefundedAt,
            order.RefundedByGuid,
            order.RefundedByName,
            order.RefundedPaymentMethod,
            order.IsLegacyPreV29);
    }
}
