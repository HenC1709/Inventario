using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Manages single-warehouse inventory entries, exits, stock summary projections, and valuation/rotation reports.
/// </summary>
public class InventoryManager : IInventoryService
{
    private readonly IStockMovementRepository _movementRepository;
    private readonly IProductRepository _productRepository;
    private readonly ISupplierRepository? _supplierRepository;
    private readonly IProductModificationRepository? _modificationRepository;
    private readonly IAuthService? _authService;
    private readonly ISettingsService? _settingsService;
    private readonly IStoreCreditRepository? _storeCreditRepository;
    private readonly IUnitOfWork? _unitOfWork;

    /// <summary>
    /// Initializes a new instance of <see cref="InventoryManager"/>.
    /// </summary>
    public InventoryManager(
        IStockMovementRepository movementRepository,
        IProductRepository productRepository,
        ISupplierRepository? supplierRepository = null,
        IProductModificationRepository? modificationRepository = null,
        IAuthService? authService = null,
        ISettingsService? settingsService = null,
        IStoreCreditRepository? storeCreditRepository = null,
        IUnitOfWork? unitOfWork = null)
    {
        _movementRepository = movementRepository;
        _productRepository = productRepository;
        _supplierRepository = supplierRepository;
        _modificationRepository = modificationRepository;
        _authService = authService;
        _settingsService = settingsService;
        _storeCreditRepository = storeCreditRepository;
        _unitOfWork = unitOfWork;
    }

    /// <summary>
    /// Registers an entry or exit movement from a unified request object.
    /// </summary>
    public void RegisterMovement(StockMovementRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        switch (request.MovementType)
        {
            case MovementType.Entry:
                RegisterEntry(request.ProductId, request.Quantity, request.Notes);
                break;

            case MovementType.Exit:
                RegisterSaleExit(request);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(request), "El tipo de movimiento especificado no es válido.");
        }
    }

    private void RegisterSaleExit(StockMovementRequest request)
    {
        RolePermissions.EnsureAuthenticated(_authService, "registrar ventas o salidas de inventario");
        ValidateQuantity(request.Quantity);

        ExecuteInTransaction(() =>
        {
            var product = GetRequiredProduct(request.ProductId);

            var availableStock = GetTotalStockByProduct(request.ProductId);
            if (availableStock < request.Quantity)
            {
                throw new InvalidOperationException(
                    $"Stock insuficiente. Disponible: {availableStock}, solicitado: {request.Quantity}.");
            }

            var settings = _settingsService?.GetSettings();
            if (settings != null && !settings.IsPaymentMethodEnabled(request.PaymentMethod))
            {
                throw new InvalidOperationException(
                    $"El medio de pago {PaymentMethodCatalog.GetLabel(request.PaymentMethod)} está desactivado en Ajustes.");
            }

            var reference = (request.PaymentReference ?? string.Empty).Trim();
            if (PaymentMethodCatalog.RequiresApprovalReference(request.PaymentMethod) && string.IsNullOrWhiteSpace(reference))
            {
                throw new ArgumentException(
                    $"En ventas por {PaymentMethodCatalog.GetLabel(request.PaymentMethod)}, el código de aprobación o referencia es obligatorio.",
                    nameof(request));
            }

            var customerName = (request.CustomerName ?? string.Empty).Trim();
            if (PaymentMethodCatalog.RequiresCustomerName(request.PaymentMethod) && string.IsNullOrWhiteSpace(customerName))
            {
                throw new ArgumentException(
                    "Para registrar una venta a Crédito propio, indique el nombre del cliente.",
                    nameof(request));
            }

            var activeCurrency = ResolveActiveCurrency();
            var grossAmount = product.SalePrice * request.Quantity;
            var validatedCreditDocument = string.Empty;
            if (request.PaymentMethod == PaymentMethodType.StoreCredit)
            {
                validatedCreditDocument = CustomerDocumentId.Parse(request.CustomerDocument, nameof(request)).CanonicalValue;

                if (grossAmount <= 0m)
                {
                    throw new InvalidOperationException(
                        "No se puede registrar una venta a Crédito propio para un producto con precio de venta cero o negativo.");
                }

                if (string.Equals(activeCurrency, "COP", StringComparison.OrdinalIgnoreCase)
                    && grossAmount < StoreCreditAccount.MinimumCopAmount)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(request),
                        "El monto mínimo para crédito propio es de $300.000 COP.");
                }

                InstallmentScheduleCatalog.Validate(request.CreditInstallmentCount, request.CreditInstallmentFrequency);
            }

            var commissionPercent = settings?.GetCommissionPercent(request.PaymentMethod) ?? 0m;
            var feeMode = settings?.CreditFeeMode ?? CreditFeeMode.AddToCustomer;
            var breakdown = PaymentMethodCatalog.CalculateFeeBreakdown(
                grossAmount,
                commissionPercent,
                feeMode,
                settings?.CurrencyCode);

            var now = DateTime.Now;
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var newMovement = new StockMovement(
                request.ProductId,
                request.Quantity,
                MovementType.Exit,
                request.Notes ?? string.Empty,
                now,
                actorGuid,
                actorName,
                request.PaymentMethod,
                reference,
                customerName,
                commissionPercent,
                breakdown.FeeAmount,
                breakdown.StoreNetAmount,
                breakdown.AddedToCustomer,
                unitPrice: product.SalePrice,
                currencyCode: activeCurrency,
                productSku: product.SKU);

            _movementRepository.Add(newMovement);

            if (request.PaymentMethod == PaymentMethodType.StoreCredit && _storeCreditRepository != null)
            {
                var account = new StoreCreditAccount(
                    customerName: customerName,
                    originalAmount: grossAmount,
                    productSummary: $"{request.Quantity} x {product.Name}",
                    movementId: newMovement.Id,
                    dispatchId: null,
                    customerDocument: validatedCreditDocument,
                    customerPhone: request.CustomerPhone,
                    dueDate: null,
                    notes: request.Notes ?? string.Empty,
                    createdByGuid: actorGuid,
                    createdByName: actorName,
                    createdAt: now,
                    currencyCode: activeCurrency,
                    installmentCount: request.CreditInstallmentCount,
                    installmentFrequency: request.CreditInstallmentFrequency);

                _storeCreditRepository.AddAccount(account);
            }
        });
    }

    /// <summary>
    /// Registers a positive stock entry for a valid product attributed to the active user GUID when signed in.
    /// </summary>
    public void RegisterEntry(int productId, int quantity, string notes)
    {
        RolePermissions.EnsureAuthenticated(_authService, "registrar entradas de inventario");
        ValidateQuantity(quantity);
        var product = GetRequiredProduct(productId);

        var (actorGuid, actorName) = ResolveCurrentActorIdentity();
        var newMovement = new StockMovement(
            productId,
            quantity,
            MovementType.Entry,
            notes ?? string.Empty,
            DateTime.Now,
            actorGuid,
            actorName,
            unitPrice: product.PurchasePrice,
            currencyCode: ResolveActiveCurrency(),
            productSku: product.SKU);

        _movementRepository.Add(newMovement);
    }

    /// <summary>
    /// Registers a positive stock exit for a valid product after verifying sufficient available stock,
    /// attributed to the active user GUID when signed in.
    /// </summary>
    public void RegisterExit(int productId, int quantity, string notes)
    {
        RolePermissions.EnsureAuthenticated(_authService, "registrar salidas de inventario");
        ValidateQuantity(quantity);

        ExecuteInTransaction(() =>
        {
            var product = GetRequiredProduct(productId);

            var availableStock = GetTotalStockByProduct(productId);
            if (availableStock < quantity)
            {
                throw new InvalidOperationException(
                    $"Stock insuficiente. Disponible: {availableStock}, solicitado: {quantity}.");
            }

            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var newMovement = new StockMovement(
                productId,
                quantity,
                MovementType.Exit,
                notes ?? string.Empty,
                DateTime.Now,
                actorGuid,
                actorName,
                unitPrice: product.SalePrice,
                currencyCode: ResolveActiveCurrency(),
                productSku: product.SKU);

            _movementRepository.Add(newMovement);
        });
    }

    /// <summary>
    /// Retrieves stock movements matching optional filter criteria, ordered from newest to oldest.
    /// </summary>
    public IEnumerable<StockMovement> GetMovements(StockMovementFilter? filter = null)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar movimientos de inventario");

        IEnumerable<StockMovement> query = _movementRepository.GetAll();

        if (_authService?.CurrentUser is { } currentUser && !RolePermissions.CanViewAllEmployeeActivity(currentUser.Role))
        {
            var scopedGuid = currentUser.UserGuid;
            query = query.Where(m => m.PerformedByGuid == scopedGuid);
        }

        if (filter != null)
        {
            if (filter.FromDate.HasValue)
            {
                var fromDate = filter.FromDate.Value;
                query = query.Where(m => m.Date >= fromDate);
            }

            if (filter.ToDate.HasValue)
            {
                var toDate = filter.ToDate.Value;
                query = toDate.TimeOfDay == TimeSpan.Zero
                    ? query.Where(m => m.Date < toDate.Date.AddDays(1))
                    : query.Where(m => m.Date <= toDate);
            }

            if (filter.MovementType.HasValue)
            {
                var movementType = filter.MovementType.Value;
                query = query.Where(m => m.MovementType == movementType);
            }

            if (filter.ProductId.HasValue)
            {
                var productId = filter.ProductId.Value;
                query = query.Where(m => m.ProductId == productId);
            }

            if (filter.PerformedByGuid.HasValue)
            {
                var actorGuid = filter.PerformedByGuid.Value;
                query = query.Where(m => m.PerformedByGuid == actorGuid);
            }

            if (filter.PaymentMethod.HasValue)
            {
                var paymentMethod = filter.PaymentMethod.Value;
                query = query.Where(m =>
                    m.MovementType == MovementType.Exit
                    && m.OriginType is MovementOriginType.Standard or MovementOriginType.Dispatch
                    && m.PaymentMethod == paymentMethod);
            }
        }

        return query
            .OrderByDescending(m => m.Date)
            .ThenByDescending(m => m.Id)
            .ToList();
    }

    /// <summary>
    /// Retrieves enriched stock movements with product labels and valuation matching optional filters.
    /// </summary>
    public IEnumerable<StockMovementDisplayDto> GetMovementDetails(StockMovementFilter? filter = null)
    {
        var movements = GetMovements(filter);
        var productsById = _productRepository.GetAll()
            .ToDictionary(p => p.Id);

        return movements.Select(m =>
        {
            var hasProduct = productsById.TryGetValue(m.ProductId, out var product);
            var productName = hasProduct ? product!.Name : $"Producto #{m.ProductId}";
            var productSku = !string.IsNullOrWhiteSpace(m.ProductSku)
                ? m.ProductSku
                : (hasProduct ? product!.SKU : string.Empty);
            var unitPrice = m.UnitPrice ?? (hasProduct
                ? (m.MovementType == MovementType.Exit ? product!.SalePrice : product!.PurchasePrice)
                : 0m);
            var baseAmount = (unitPrice * m.Quantity) + m.ShippingFee;
            var totalAmount = m.MovementType == MovementType.Exit && m.FeeAddedToCustomer
                ? baseAmount + m.CommissionAmount
                : baseAmount;

            var movementTypeLabel = m.MovementType switch
            {
                MovementType.Entry => "Entrada",
                MovementType.Exit => "Salida",
                _ => m.MovementType.ToString()
            };

            var resolvedNet = m.NetAmount > 0m
                ? m.NetAmount
                : (m.FeeAddedToCustomer ? baseAmount : Math.Max(0m, baseAmount - m.CommissionAmount));

            return new StockMovementDisplayDto(
                m.Id,
                m.Date,
                m.MovementType,
                movementTypeLabel,
                m.ProductId,
                productSku,
                productName,
                $"#{m.ProductId} — {productName}",
                m.Quantity,
                unitPrice,
                totalAmount,
                m.Notes,
                m.PerformedByGuid,
                m.PerformedByName,
                m.PaymentMethod,
                m.PaymentReference,
                m.CustomerName,
                m.CommissionPercent,
                m.CommissionAmount,
                resolvedNet,
                m.FeeAddedToCustomer,
                m.OriginType,
                m.ShippingFee);
        }).ToList();
    }

    /// <summary>
    /// Calculates the net global stock for a product (entries minus exits).
    /// </summary>
    public int GetTotalStockByProduct(int productId)
    {
        return _movementRepository.GetByProductId(productId)
            .Sum(GetSignedQuantity);
    }

    /// <summary>
    /// Builds a global stock summary per product including supplier info, pricing, and semantic stock status labels.
    /// </summary>
    public IEnumerable<ProductStockSummaryDto> GetProductStockSummary()
    {
        var products = _productRepository.GetAll().ToList();
        var suppliersById = (_supplierRepository?.GetAll() ?? Enumerable.Empty<Supplier>())
            .ToDictionary(s => s.Id);

        var stockByProduct = _movementRepository.GetAll()
            .Where(m => m.MovementType is MovementType.Entry or MovementType.Exit)
            .GroupBy(m => m.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(GetSignedQuantity));

        return products.Select(product =>
        {
            var totalStock = stockByProduct.GetValueOrDefault(product.Id, 0);
            var isOutOfStock = totalStock <= 0;
            var isLowStock = totalStock <= product.MinStock;
            var statusLabel = isOutOfStock
                ? "Sin Stock"
                : (isLowStock ? "Bajo Stock" : "En Stock");

            var supplierName = product.SupplierId.HasValue
                && suppliersById.TryGetValue(product.SupplierId.Value, out var supplier)
                    ? supplier.Name
                    : "Sin proveedor";

            return new ProductStockSummaryDto(
                product.Id,
                product.SKU,
                product.Name,
                product.Category,
                product.SupplierId,
                supplierName,
                product.PurchasePrice,
                product.SalePrice,
                product.MinStock,
                totalStock,
                isOutOfStock,
                isLowStock,
                statusLabel);
        })
        .OrderBy(p => p.ProductName, StringComparer.OrdinalIgnoreCase)
        .ToList();
    }

    /// <summary>
    /// Builds an inventory valuation summary grouped by category comparing purchase cost and sale valuation.
    /// </summary>
    public IEnumerable<CategoryValuationDto> GetCategoryValuationReport()
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanViewReports, "generar reportes de valoración de inventario");

        return GetProductStockSummary()
            .GroupBy(item => string.IsNullOrWhiteSpace(item.Category) ? "Sin categoría" : item.Category.Trim(),
                StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var purchaseCost = group.Sum(item => item.PurchasePrice * item.TotalStock);
                var saleValue = group.Sum(item => item.SalePrice * item.TotalStock);
                return new CategoryValuationDto(
                    group.Key,
                    group.Count(),
                    group.Sum(item => item.TotalStock),
                    purchaseCost,
                    saleValue,
                    saleValue - purchaseCost);
            })
            .OrderByDescending(row => row.TotalSaleValue)
            .ThenBy(row => row.Category, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Finds products that have had no inventory movements within the trailing <paramref name="days"/> window.
    /// </summary>
    public IEnumerable<LowRotationProductDto> GetLowRotationProducts(int days = 30, DateTime? referenceDate = null)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanViewReports, "generar reportes de baja rotación");

        if (days <= 0)
            throw new ArgumentOutOfRangeException(nameof(days), "El periodo de días debe ser mayor a cero.");

        var now = referenceDate ?? DateTime.Now;
        var cutoff = now.AddDays(-days);

        var lastMovementByProduct = _movementRepository.GetAll()
            .Where(m => m.MovementType is MovementType.Entry or MovementType.Exit)
            .GroupBy(m => m.ProductId)
            .ToDictionary(g => g.Key, g => g.Max(m => m.Date));

        return GetProductStockSummary()
            .Select(item =>
            {
                var hasMovement = lastMovementByProduct.TryGetValue(item.ProductId, out var lastDate);
                DateTime? lastMovementDate = hasMovement ? lastDate : null;
                return (Summary: item, LastMovementDate: lastMovementDate);
            })
            .Where(entry => !entry.LastMovementDate.HasValue || entry.LastMovementDate.Value < cutoff)
            .Select(entry =>
            {
                int? daysWithoutMovement = entry.LastMovementDate.HasValue
                    ? Math.Max(0, (int)Math.Floor((now - entry.LastMovementDate.Value).TotalDays))
                    : null;

                return new LowRotationProductDto(
                    entry.Summary.ProductId,
                    entry.Summary.ProductSku,
                    entry.Summary.ProductName,
                    entry.Summary.Category,
                    entry.Summary.TotalStock,
                    entry.LastMovementDate,
                    daysWithoutMovement);
            })
            .OrderBy(row => row.LastMovementDate.HasValue)
            .ThenBy(row => row.LastMovementDate)
            .ThenBy(row => row.ProductName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Applies a signed quick stock adjustment (+N or -N) without editing product catalog metadata
    /// and persists an auditable modification entry.
    /// </summary>
    public ProductModificationDto AdjustStockQuick(int productId, int quantityDelta, string notes = "")
    {
        RolePermissions.EnsureAuthenticated(_authService, "realizar ajustes rápidos de stock");

        if (quantityDelta == 0)
            throw new ArgumentOutOfRangeException(nameof(quantityDelta), "La cantidad de ajuste debe ser distinta de cero.");

        return ExecuteInTransaction(() =>
        {
            var product = GetRequiredProduct(productId);
            var previousStock = GetTotalStockByProduct(productId);
            var cleanNotes = (notes ?? string.Empty).Trim();

            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var activeCurrency = ResolveActiveCurrency();

            if (quantityDelta > 0)
            {
                var movementNote = string.IsNullOrEmpty(cleanNotes)
                    ? "Suma rápida desde inventario"
                    : $"Suma rápida: {cleanNotes}";
                _movementRepository.Add(new StockMovement(
                    productId,
                    quantityDelta,
                    MovementType.Entry,
                    movementNote,
                    DateTime.Now,
                    actorGuid,
                    actorName,
                    unitPrice: product.PurchasePrice,
                    currencyCode: activeCurrency,
                    productSku: product.SKU,
                    originType: MovementOriginType.QuickAdjustment));
            }
            else
            {
                var reduction = -quantityDelta;
                if (previousStock < reduction)
                {
                    throw new InvalidOperationException(
                        $"Stock insuficiente. Disponible: {previousStock}, solicitado: {reduction}.");
                }

                var movementNote = string.IsNullOrEmpty(cleanNotes)
                    ? "Reducción rápida desde inventario"
                    : $"Reducción rápida: {cleanNotes}";
                _movementRepository.Add(new StockMovement(
                    productId,
                    reduction,
                    MovementType.Exit,
                    movementNote,
                    DateTime.Now,
                    actorGuid,
                    actorName,
                    unitPrice: product.SalePrice,
                    currencyCode: activeCurrency,
                    productSku: product.SKU,
                    originType: MovementOriginType.QuickAdjustment));
            }

            var newStock = previousStock + quantityDelta;
            var actionType = quantityDelta > 0 ? "Suma rápida" : "Reducción rápida";
            var detailNotes = string.IsNullOrEmpty(cleanNotes)
                ? (quantityDelta > 0 ? "Incremento directo desde fila de inventario" : "Reducción directa desde fila de inventario")
                : cleanNotes;

            var record = new ProductModification(
                product.Id,
                product.SKU,
                product.Name,
                actionType,
                quantityDelta,
                previousStock,
                newStock,
                actorName,
                detailNotes,
                performedByGuid: actorGuid);

            _modificationRepository?.Add(record);
            return ToModificationDto(record);
        });
    }

    /// <summary>
    /// Registers a stock dispatch exit with recipient/destination metadata, persists an audit modification,
    /// and returns a <see cref="DispatchTicketDto"/> for thermal 80 mm printing.
    /// </summary>
    public DispatchTicketDto RegisterDispatch(
        int productId,
        int quantity,
        string recipientName,
        string destinationAddress,
        string referenceCode = "",
        string notes = "")
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanApproveDispatches, "registrar envíos directos sin revisión previa");
        ValidateQuantity(quantity);

        var recipient = (recipientName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(recipient))
            throw new ArgumentException("El destinatario del envío es obligatorio.", nameof(recipientName));

        var destination = (destinationAddress ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(destination))
            throw new ArgumentException("La dirección o destino de envío es obligatorio.", nameof(destinationAddress));

        return ExecuteInTransaction(() =>
        {
            var product = GetRequiredProduct(productId);

            var previousStock = GetTotalStockByProduct(productId);
            if (previousStock < quantity)
            {
                throw new InvalidOperationException(
                    $"Stock insuficiente para envío. Disponible: {previousStock}, solicitado: {quantity}.");
            }

            var cleanReference = (referenceCode ?? string.Empty).Trim();
            var cleanNotes = (notes ?? string.Empty).Trim();

            var summaryParts = new List<string>
            {
                $"Envío a {recipient} ({destination})"
            };
            if (!string.IsNullOrEmpty(cleanReference))
                summaryParts.Add($"Ref: {cleanReference}");
            if (!string.IsNullOrEmpty(cleanNotes))
                summaryParts.Add(cleanNotes);

            var (actorGuid, actor) = ResolveCurrentActorIdentity();
            var combinedNote = string.Join(" · ", summaryParts);
            var movement = new StockMovement(
                productId,
                quantity,
                MovementType.Exit,
                combinedNote,
                DateTime.Now,
                actorGuid,
                actor,
                unitPrice: product.SalePrice,
                currencyCode: ResolveActiveCurrency(),
                productSku: product.SKU);
            _movementRepository.Add(movement);

            var newStock = previousStock - quantity;
            var modification = new ProductModification(
                product.Id,
                product.SKU,
                product.Name,
                "Envío",
                -quantity,
                previousStock,
                newStock,
                actor,
                combinedNote,
                movement.Date,
                actorGuid);

            _modificationRepository?.Add(modification);

            return new DispatchTicketDto(
                movement.Id,
                movement.Date,
                product.Id,
                product.SKU,
                product.Name,
                quantity,
                product.SalePrice,
                product.SalePrice * quantity,
                recipient,
                destination,
                cleanReference,
                cleanNotes,
                actor);
        });
    }

    private string ResolveActiveCurrency() =>
        _settingsService?.GetSettings().CurrencyCode ?? "USD";

    private void ExecuteInTransaction(Action work)
    {
        if (_unitOfWork != null)
            _unitOfWork.ExecuteInTransaction(work);
        else
            work();
    }

    private T ExecuteInTransaction<T>(Func<T> work) =>
        _unitOfWork != null ? _unitOfWork.ExecuteInTransaction(work) : work();

    /// <summary>
    /// Retrieves audited product modifications matching optional filter criteria, ordered from newest to oldest.
    /// </summary>
    public IEnumerable<ProductModificationDto> GetProductModifications(ProductModificationFilter? filter = null)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanViewEmployeeAudits, "consultar el historial de modificaciones de productos");

        if (_modificationRepository == null)
            return Enumerable.Empty<ProductModificationDto>();

        IEnumerable<ProductModification> query = _modificationRepository.GetAll();

        if (filter != null)
        {
            if (filter.FromDate.HasValue)
            {
                var fromDate = filter.FromDate.Value;
                query = query.Where(m => m.Date >= fromDate);
            }

            if (filter.ToDate.HasValue)
            {
                var toDate = filter.ToDate.Value;
                query = toDate.TimeOfDay == TimeSpan.Zero
                    ? query.Where(m => m.Date < toDate.Date.AddDays(1))
                    : query.Where(m => m.Date <= toDate);
            }

            if (!string.IsNullOrWhiteSpace(filter.ActionType))
            {
                var actionType = filter.ActionType.Trim();
                query = query.Where(m => string.Equals(m.ActionType, actionType, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
            {
                var term = filter.SearchTerm.Trim();
                query = query.Where(m =>
                    m.ProductName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || m.ProductSku.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || m.Notes.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || m.PerformedBy.Contains(term, StringComparison.OrdinalIgnoreCase));
            }

            if (filter.PerformedByGuid.HasValue)
            {
                var actorGuid = filter.PerformedByGuid.Value;
                query = query.Where(m => m.PerformedByGuid == actorGuid);
            }
        }

        return query
            .OrderByDescending(m => m.Date)
            .ThenByDescending(m => m.Id)
            .Select(ToModificationDto)
            .ToList();
    }

    private Product GetRequiredProduct(int productId)
    {
        if (productId <= 0)
            throw new ArgumentOutOfRangeException(nameof(productId), "El identificador del producto debe ser mayor a cero.");

        return _productRepository.GetById(productId)
            ?? throw new ArgumentException("El producto especificado no existe.", nameof(productId));
    }

    private (Guid? ActorGuid, string ActorName) ResolveCurrentActorIdentity()
    {
        var user = _authService?.CurrentUser;
        if (user == null)
            return (null, "Sistema");

        var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName;
        return (user.UserGuid, name);
    }

    private static ProductModificationDto ToModificationDto(ProductModification record)
    {
        return new ProductModificationDto(
            record.Id,
            record.Date,
            record.ProductId,
            record.ProductSku,
            record.ProductName,
            record.ActionType,
            record.QuantityDelta,
            record.PreviousStock,
            record.NewStock,
            record.PerformedBy,
            record.Notes,
            record.PerformedByGuid);
    }

    /// <summary>
    /// Ensures that the movement quantity is strictly positive.
    /// </summary>
    private static void ValidateQuantity(int quantity)
    {
        if (quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity), "La cantidad debe ser mayor a cero.");
    }

    /// <summary>
    /// Validates the product identifier and checks that the referenced product exists.
    /// </summary>
    private void ValidateProduct(int productId)
    {
        if (productId <= 0)
            throw new ArgumentOutOfRangeException(nameof(productId), "El identificador del producto debe ser mayor a cero.");

        if (_productRepository.GetById(productId) == null)
            throw new ArgumentException("El producto especificado no existe.", nameof(productId));
    }

    /// <summary>
    /// Computes the signed stock delta of a single-warehouse movement.
    /// </summary>
    private static int GetSignedQuantity(StockMovement movement)
    {
        return movement.MovementType switch
        {
            MovementType.Entry => movement.Quantity,
            MovementType.Exit => -movement.Quantity,
            _ => 0
        };
    }
}
