using System.Globalization;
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
    private readonly IMarketComboRepository? _marketComboRepository;
    private readonly IDispatchRepository? _dispatchRepository;
    private readonly ICustomerCreditService? _customerCreditService;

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
        IUnitOfWork? unitOfWork = null,
        IMarketComboRepository? marketComboRepository = null,
        IDispatchRepository? dispatchRepository = null,
        ICustomerCreditService? customerCreditService = null)
    {
        _movementRepository = movementRepository;
        _productRepository = productRepository;
        _supplierRepository = supplierRepository;
        _modificationRepository = modificationRepository;
        _authService = authService;
        _settingsService = settingsService;
        _storeCreditRepository = storeCreditRepository;
        _unitOfWork = unitOfWork;
        _marketComboRepository = marketComboRepository;
        _dispatchRepository = dispatchRepository;
        _customerCreditService = customerCreditService;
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
            AuthorizedCreditValidationResult? authorizedCredit = null;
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

                if (_customerCreditService != null)
                {
                    authorizedCredit = _customerCreditService.ValidateAndReserveForExternalCredit(
                        validatedCreditDocument,
                        grossAmount,
                        request.CreditInstallmentCount,
                        request.CreditInstallmentFrequency,
                        activeCurrency,
                        "InventoryMovement");
                }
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
                    customerName: authorizedCredit?.CustomerName ?? customerName,
                    originalAmount: authorizedCredit?.TotalFinancedAmount ?? grossAmount,
                    productSummary: $"{request.Quantity} x {product.Name}",
                    movementId: newMovement.Id,
                    dispatchId: null,
                    customerDocument: authorizedCredit?.CanonicalDocument ?? validatedCreditDocument,
                    customerPhone: !string.IsNullOrWhiteSpace(request.CustomerPhone)
                        ? request.CustomerPhone
                        : (authorizedCredit?.CustomerPhone ?? string.Empty),
                    dueDate: null,
                    notes: request.Notes ?? string.Empty,
                    createdByGuid: actorGuid,
                    createdByName: actorName,
                    createdAt: now,
                    currencyCode: activeCurrency,
                    installmentCount: request.CreditInstallmentCount,
                    installmentFrequency: request.CreditInstallmentFrequency,
                    customerId: authorizedCredit?.CustomerId,
                    subtotalAmount: authorizedCredit?.SubtotalAmount,
                    financingPercent: authorizedCredit?.AppliedFinancingPercent ?? 0m,
                    financingAmount: authorizedCredit?.FinancingAmount ?? 0m);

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
        RegisterEntryInternal(productId, quantity, notes, MovementOriginType.Standard, requireNoPriorMovements: false);
    }

    /// <summary>
    /// Registers the initial stock entry for a newly created product with no prior movements.
    /// </summary>
    public void RegisterInitialStock(int productId, int quantity, string notes = "Stock inicial")
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanManageCatalog, "registrar el stock inicial de un producto");
        var normalizedNotes = string.IsNullOrWhiteSpace(notes) ? "Stock inicial" : notes.Trim();
        RegisterEntryInternal(productId, quantity, normalizedNotes, MovementOriginType.InitialStock, requireNoPriorMovements: true);
    }

    private void RegisterEntryInternal(
        int productId,
        int quantity,
        string notes,
        MovementOriginType originType,
        bool requireNoPriorMovements)
    {
        ValidateQuantity(quantity);

        ExecuteInTransaction(() =>
        {
            var product = GetRequiredProduct(productId);
            if (requireNoPriorMovements && _movementRepository.GetByProductId(productId).Any())
            {
                throw new InvalidOperationException(
                    "El stock inicial solo puede registrarse en productos sin movimientos previos.");
            }

            var now = DateTime.Now;
            var activeCurrency = ResolveActiveCurrency();
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();

            if (originType == MovementOriginType.Standard
                && TryGetComboComponents(productId, out var comboComponents))
            {
                DeductComboComponentsForAdditionalAssembly(
                    product,
                    comboComponents,
                    quantity,
                    activeCurrency,
                    now,
                    actorGuid,
                    actorName);
            }

            var newMovement = new StockMovement(
                productId,
                quantity,
                MovementType.Entry,
                notes ?? string.Empty,
                now,
                actorGuid,
                actorName,
                unitPrice: product.PurchasePrice,
                currencyCode: activeCurrency,
                productSku: product.SKU,
                originType: originType);

            _movementRepository.Add(newMovement);
        });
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
        return _movementRepository.GetStockSumByProductId(productId);
    }

    /// <summary>
    /// Builds a global stock summary per product including supplier info, pricing, and semantic stock status labels.
    /// </summary>
    public IEnumerable<ProductStockSummaryDto> GetProductStockSummary()
    {
        var products = _productRepository.GetAll().ToList();
        var suppliersById = (_supplierRepository?.GetAll() ?? Enumerable.Empty<Supplier>())
            .ToDictionary(s => s.Id);

        var stockByProduct = _movementRepository.GetStockSumsByProduct();
        var comboProductIds = _marketComboRepository?.GetAllComboProductIds();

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
                statusLabel,
                IsMarketCombo: comboProductIds?.Contains(product.Id) == true);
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

        var lastMovementByProduct = _movementRepository.GetLastMovementDateByProduct();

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
    /// Aggregates net sales trend, payment method mix, and top-selling products for the trailing <paramref name="days"/> window.
    /// Automatically scopes results to the active employee when the user lacks store-wide visibility.
    /// </summary>
    public DashboardAnalyticsDto GetDashboardAnalytics(int days = 30, DateTime? referenceDate = null)
    {
        if (days <= 0)
            throw new ArgumentOutOfRangeException(nameof(days), "El periodo de días debe ser mayor a cero.");

        var endDate = (referenceDate ?? DateTime.Now).Date;
        var windowStart = endDate.AddDays(-(days - 1));
        var previousStart = windowStart.AddDays(-days);

        // One query covers both the active window and the prior baseline while preserving RBAC scoping.
        var candidateMovements = GetMovementDetails(new StockMovementFilter(
            FromDate: previousStart,
            ToDate: endDate,
            MovementType: MovementType.Exit)).ToList();

        var hasDispatchCandidates = candidateMovements.Any(m => m.OriginType == MovementOriginType.Dispatch);
        var hasStoreCreditCandidates = candidateMovements.Any(m => m.PaymentMethod == PaymentMethodType.StoreCredit);
        var excludedMovementIds = GetExcludedSaleMovementIds(hasDispatchCandidates, hasStoreCreditCandidates);
        var validSales = candidateMovements
            .Where(m => m.OriginType is MovementOriginType.Standard or MovementOriginType.Dispatch
                && !excludedMovementIds.Contains(m.Id))
            .ToList();

        var currentSales = validSales.Where(m => m.Date >= windowStart).ToList();
        var previousSales = validSales.Where(m => m.Date < windowStart).ToList();

        var totalNetSales = currentSales.Sum(m => m.ResolvedNetAmount);
        var totalSalesCount = currentSales.Count;
        var totalUnitsSold = currentSales.Sum(m => m.Quantity);
        var averageTicket = totalSalesCount > 0
            ? Math.Round(totalNetSales / totalSalesCount, 2, MidpointRounding.AwayFromZero)
            : 0m;

        var previousNetSales = previousSales.Sum(m => m.ResolvedNetAmount);
        decimal? periodChangePercent = previousNetSales > 0m
            ? Math.Round(((totalNetSales - previousNetSales) / previousNetSales) * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

        var isWeeklyGrouped = days > 31;
        var salesTrend = BuildSalesTrendBuckets(currentSales, windowStart, endDate, days, isWeeklyGrouped);
        var paymentMix = BuildPaymentMix(currentSales, totalNetSales);
        var topProducts = BuildTopProducts(currentSales);

        var isScopedToEmployee = _authService?.CurrentUser is { } currentUser
            && !RolePermissions.CanViewAllEmployeeActivity(currentUser.Role);

        return new DashboardAnalyticsDto(
            WindowDays: days,
            WindowStart: windowStart,
            WindowEnd: endDate,
            IsWeeklyGrouped: isWeeklyGrouped,
            CurrencyCode: ResolveActiveCurrency(),
            IsScopedToCurrentEmployee: isScopedToEmployee,
            ScopeLabel: isScopedToEmployee ? "Tus ventas" : "Ventas de la tienda",
            TotalNetSales: totalNetSales,
            TotalSalesCount: totalSalesCount,
            TotalUnitsSold: totalUnitsSold,
            AverageTicket: averageTicket,
            PreviousPeriodNetSales: previousNetSales,
            PeriodChangePercent: periodChangePercent,
            SalesTrend: salesTrend,
            PaymentMix: paymentMix,
            TopProducts: topProducts);
    }

    private HashSet<int> GetExcludedSaleMovementIds(bool includeDispatches, bool includeStoreCredits)
    {
        var excluded = new HashSet<int>();

        if (includeDispatches && _dispatchRepository != null)
        {
            // PendingReview dispatches reserve stock but have not been approved as confirmed sales yet.
            excluded.UnionWith(_dispatchRepository.GetMovementIdsByStatuses(
                DispatchStatus.PendingReview,
                DispatchStatus.Stopped,
                DispatchStatus.Returned));
        }

        if (includeStoreCredits && _storeCreditRepository != null)
        {
            excluded.UnionWith(_storeCreditRepository.GetCancelledSaleMovementIds());
        }

        return excluded;
    }

    private static IReadOnlyList<DashboardSalesBucketDto> BuildSalesTrendBuckets(
        IReadOnlyList<StockMovementDisplayDto> sales,
        DateTime windowStart,
        DateTime endDate,
        int days,
        bool isWeeklyGrouped)
    {
        var bucketSizeDays = isWeeklyGrouped ? 7 : 1;
        var bucketCount = isWeeklyGrouped ? (int)Math.Ceiling(days / 7.0) : days;

        var amounts = new decimal[bucketCount];
        var counts = new int[bucketCount];
        var units = new int[bucketCount];

        foreach (var sale in sales)
        {
            var dayOffset = (int)(sale.Date.Date - windowStart).TotalDays;
            if (dayOffset < 0)
                continue;

            var index = Math.Min(bucketCount - 1, dayOffset / bucketSizeDays);
            amounts[index] += sale.ResolvedNetAmount;
            counts[index]++;
            units[index] += sale.Quantity;
        }

        var buckets = new List<DashboardSalesBucketDto>(bucketCount);
        for (var i = 0; i < bucketCount; i++)
        {
            var bucketStart = windowStart.AddDays(i * bucketSizeDays);
            var bucketEnd = isWeeklyGrouped
                ? (bucketStart.AddDays(6) <= endDate ? bucketStart.AddDays(6) : endDate)
                : bucketStart;

            var label = bucketStart.ToString("dd/MM", CultureInfo.InvariantCulture);
            var rangeLabel = isWeeklyGrouped && bucketEnd != bucketStart
                ? $"{bucketStart.ToString("dd/MM", CultureInfo.InvariantCulture)} - {bucketEnd.ToString("dd/MM", CultureInfo.InvariantCulture)}"
                : bucketStart.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

            buckets.Add(new DashboardSalesBucketDto(
                bucketStart,
                bucketEnd,
                label,
                rangeLabel,
                amounts[i],
                counts[i],
                units[i]));
        }

        return buckets;
    }

    private static IReadOnlyList<DashboardPaymentMixItemDto> BuildPaymentMix(
        IReadOnlyList<StockMovementDisplayDto> sales,
        decimal totalNetSales)
    {
        return sales
            .GroupBy(s => s.PaymentMethod)
            .Select(group =>
            {
                var netAmount = group.Sum(s => s.ResolvedNetAmount);
                var share = totalNetSales > 0m
                    ? Math.Round((double)(netAmount / totalNetSales * 100m), 1)
                    : 0.0;

                return new DashboardPaymentMixItemDto(
                    group.Key,
                    PaymentMethodCatalog.GetLabel(group.Key),
                    netAmount,
                    group.Count(),
                    share);
            })
            .OrderByDescending(item => item.NetAmount)
            .ThenByDescending(item => item.SalesCount)
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<DashboardTopProductDto> BuildTopProducts(
        IReadOnlyList<StockMovementDisplayDto> sales)
    {
        const int maxTopProducts = 5;

        var ranked = sales
            .GroupBy(s => s.ProductId)
            .Select(group =>
            {
                var latest = group.First();
                return (
                    ProductId: group.Key,
                    ProductSku: latest.ProductSku,
                    ProductName: latest.ProductName,
                    UnitsSold: group.Sum(s => s.Quantity),
                    NetSalesAmount: group.Sum(s => s.ResolvedNetAmount));
            })
            .OrderByDescending(entry => entry.NetSalesAmount)
            .ThenByDescending(entry => entry.UnitsSold)
            .ThenBy(entry => entry.ProductName, StringComparer.OrdinalIgnoreCase)
            .Take(maxTopProducts)
            .ToList();

        if (ranked.Count == 0)
            return Array.Empty<DashboardTopProductDto>();

        var topAmount = ranked[0].NetSalesAmount;
        return ranked
            .Select(entry =>
            {
                var shareOfTop = topAmount > 0m
                    ? Math.Round((double)(entry.NetSalesAmount / topAmount * 100m), 1)
                    : 0.0;

                return new DashboardTopProductDto(
                    entry.ProductId,
                    entry.ProductSku,
                    entry.ProductName,
                    entry.UnitsSold,
                    entry.NetSalesAmount,
                    shareOfTop);
            })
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

            var now = DateTime.Now;
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var activeCurrency = ResolveActiveCurrency();
            var isCombo = TryGetComboComponents(productId, out var comboComponents);

            if (quantityDelta > 0)
            {
                if (isCombo)
                {
                    DeductComboComponentsForAdditionalAssembly(
                        product,
                        comboComponents,
                        quantityDelta,
                        activeCurrency,
                        now,
                        actorGuid,
                        actorName);
                }

                var movementNote = string.IsNullOrEmpty(cleanNotes)
                    ? "Suma rápida desde inventario"
                    : $"Suma rápida: {cleanNotes}";
                _movementRepository.Add(new StockMovement(
                    productId,
                    quantityDelta,
                    MovementType.Entry,
                    movementNote,
                    now,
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

                if (isCombo)
                {
                    RestoreComboComponentsForDisassembly(
                        product,
                        comboComponents,
                        reduction,
                        activeCurrency,
                        now,
                        actorGuid,
                        actorName);
                }

                var movementNote = string.IsNullOrEmpty(cleanNotes)
                    ? "Reducción rápida desde inventario"
                    : $"Reducción rápida: {cleanNotes}";
                _movementRepository.Add(new StockMovement(
                    productId,
                    reduction,
                    MovementType.Exit,
                    movementNote,
                    now,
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
    /// Atomically creates an independent market combo product and deducts component stock inside a single transaction.
    /// </summary>
    public AssembleMarketComboResultDto AssembleMarketCombo(AssembleMarketComboRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanManageCatalog, "crear combos de mercado");

        var comboName = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(comboName))
            throw new ArgumentException("El nombre del combo de mercado es obligatorio.", nameof(request));

        if (request.SalePrice <= 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "El precio de venta del combo debe ser mayor a cero.");

        if (request.ComboQuantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "La cantidad de combos a armar debe ser mayor a cero.");

        if (request.MinStock < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "El stock mínimo del combo no puede ser negativo.");

        if (request.Components == null || request.Components.Count == 0)
            throw new ArgumentException("Debe agregar al menos un producto componente para armar el combo.", nameof(request));

        foreach (var component in request.Components)
        {
            if (component.ProductId <= 0)
                throw new ArgumentException("Todos los componentes del combo deben corresponder a productos válidos.", nameof(request));
            if (component.QuantityPerCombo <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "La cantidad por combo de cada componente debe ser mayor a cero.");
        }

        var category = string.IsNullOrWhiteSpace(request.Category) ? "Combos" : request.Category.Trim();

        return ExecuteInTransaction(() =>
        {
            var aggregatedComponents = request.Components
                .GroupBy(c => c.ProductId)
                .Select(g => (ProductId: g.Key, QuantityPerCombo: g.Sum(x => x.QuantityPerCombo)))
                .ToList();

            var resolvedLines = new List<(Product Product, int QuantityPerCombo, int RequiredTotal, int AvailableStock)>(aggregatedComponents.Count);
            foreach (var (productId, qtyPerCombo) in aggregatedComponents)
            {
                var component = _productRepository.GetById(productId)
                    ?? throw new ArgumentException($"El producto componente Id={productId} no existe.", nameof(request));

                if (_marketComboRepository != null && _marketComboRepository.IsComboProduct(component.Id))
                {
                    throw new InvalidOperationException(
                        $"\"{component.Name}\" ya es un combo de mercado y no puede usarse como componente de otro combo.");
                }

                var requiredTotal = checked(qtyPerCombo * request.ComboQuantity);
                var available = _movementRepository.GetStockSumByProductId(component.Id);
                if (available < requiredTotal)
                {
                    throw new InvalidOperationException(
                        $"Stock insuficiente para \"{component.Name}\". Disponible: {available}, requerido para {request.ComboQuantity} combo(s): {requiredTotal}.");
                }

                resolvedLines.Add((component, qtyPerCombo, requiredTotal, available));
            }

            var sku = string.IsNullOrWhiteSpace(request.Sku)
                ? GenerateUniqueComboSku(comboName, resolvedLines)
                : request.Sku.Trim();

            if (_productRepository.GetBySku(sku) != null)
                throw new InvalidOperationException($"Ya existe un producto registrado con el SKU '{sku}'.");

            var activeCurrency = ResolveActiveCurrency();
            var normalizedSalePrice = PaymentMethodCatalog.NormalizeMonetaryAmount(request.SalePrice, activeCurrency);
            var rawPurchasePrice = resolvedLines.Sum(l => l.Product.PurchasePrice * l.QuantityPerCombo);
            var normalizedPurchasePrice = PaymentMethodCatalog.NormalizeMonetaryAmount(rawPurchasePrice, activeCurrency);

            var comboProduct = new Product(
                comboName,
                sku,
                category,
                supplierId: null,
                purchasePrice: normalizedPurchasePrice,
                salePrice: normalizedSalePrice,
                minStock: request.MinStock);
            _productRepository.Add(comboProduct);

            _marketComboRepository?.ReplaceComponents(
                comboProduct.Id,
                resolvedLines.Select(l => new MarketComboComponent(comboProduct.Id, l.Product.Id, l.QuantityPerCombo)));

            var now = DateTime.Now;
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();
            var deductions = new List<MarketComboDeductionDto>(resolvedLines.Count);

            foreach (var line in resolvedLines)
            {
                var exitNote = $"Descuento por armado de {request.ComboQuantity}x {comboName} ({sku})";
                _movementRepository.Add(new StockMovement(
                    line.Product.Id,
                    line.RequiredTotal,
                    MovementType.Exit,
                    exitNote,
                    now,
                    actorGuid,
                    actorName,
                    unitPrice: line.Product.PurchasePrice,
                    currencyCode: activeCurrency,
                    productSku: line.Product.SKU,
                    originType: MovementOriginType.QuickAdjustment));

                var remaining = line.AvailableStock - line.RequiredTotal;
                _modificationRepository?.Add(new ProductModification(
                    line.Product.Id,
                    line.Product.SKU,
                    line.Product.Name,
                    "Armado de combo",
                    -line.RequiredTotal,
                    line.AvailableStock,
                    remaining,
                    actorName,
                    exitNote,
                    now,
                    actorGuid));

                deductions.Add(new MarketComboDeductionDto(
                    line.Product.Id,
                    line.Product.SKU,
                    line.Product.Name,
                    line.RequiredTotal,
                    line.AvailableStock,
                    remaining));
            }

            var componentsSummary = string.Join(
                " + ",
                resolvedLines.Select(l => $"{l.QuantityPerCombo}x {l.Product.Name}"));
            var entryNote = $"Armado de combo {comboName} ({sku}): {componentsSummary}";

            _movementRepository.Add(new StockMovement(
                comboProduct.Id,
                request.ComboQuantity,
                MovementType.Entry,
                entryNote,
                now,
                actorGuid,
                actorName,
                unitPrice: normalizedPurchasePrice,
                currencyCode: activeCurrency,
                productSku: comboProduct.SKU,
                originType: MovementOriginType.QuickAdjustment));

            _modificationRepository?.Add(new ProductModification(
                comboProduct.Id,
                comboProduct.SKU,
                comboProduct.Name,
                "Armado de combo",
                request.ComboQuantity,
                0,
                request.ComboQuantity,
                actorName,
                entryNote,
                now,
                actorGuid));

            return new AssembleMarketComboResultDto(
                comboProduct.Id,
                comboProduct.SKU,
                comboProduct.Name,
                normalizedPurchasePrice,
                normalizedSalePrice,
                request.ComboQuantity,
                deductions);
        });
    }

    /// <summary>
    /// Returns whether the specified product identifier has a persisted market combo recipe.
    /// </summary>
    public bool IsMarketCombo(int productId) =>
        productId > 0 && _marketComboRepository?.IsComboProduct(productId) == true;

    /// <summary>
    /// Retrieves persisted metadata, component recipe, live component stocks, and additional assembly capacity for a combo.
    /// </summary>
    public MarketComboDetailDto? GetMarketComboDetails(int comboProductId)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar los detalles de combos de mercado");

        if (comboProductId <= 0 || _marketComboRepository == null)
            return null;

        var components = _marketComboRepository.GetByComboProductId(comboProductId);
        if (components.Count == 0)
            return null;

        var comboProduct = _productRepository.GetById(comboProductId);
        if (comboProduct == null)
            return null;

        var stockByProduct = _movementRepository.GetStockSumsByProduct();
        var currentComboStock = stockByProduct.GetValueOrDefault(comboProduct.Id, 0);
        var componentDetails = new List<MarketComboComponentDetailDto>(components.Count);

        foreach (var line in components)
        {
            var component = _productRepository.GetById(line.ComponentProductId);
            if (component == null)
                continue;

            var componentStock = stockByProduct.GetValueOrDefault(component.Id, 0);
            componentDetails.Add(new MarketComboComponentDetailDto(
                component.Id,
                component.SKU,
                component.Name,
                line.QuantityPerCombo,
                component.PurchasePrice,
                component.SalePrice,
                componentStock));
        }

        if (componentDetails.Count == 0)
            return null;

        var maxAdditional = componentDetails.Min(c => c.QuantityPerCombo > 0
            ? Math.Max(0, c.CurrentComponentStock) / c.QuantityPerCombo
            : 0);

        return new MarketComboDetailDto(
            comboProduct.Id,
            comboProduct.Name,
            comboProduct.SKU,
            comboProduct.Category,
            comboProduct.PurchasePrice,
            comboProduct.SalePrice,
            comboProduct.MinStock,
            currentComboStock,
            maxAdditional,
            componentDetails);
    }

    /// <summary>
    /// Atomically updates an existing market combo's metadata, component recipe, and assembled quantity,
    /// validating net additional component requirements and restoring removed or reduced component units.
    /// </summary>
    public UpdateMarketComboResultDto UpdateMarketCombo(UpdateMarketComboRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanManageCatalog, "editar combos de mercado");

        if (_marketComboRepository == null)
            throw new InvalidOperationException("La persistencia de componentes de combos no está configurada.");

        if (request.ComboProductId <= 0)
            throw new ArgumentException("El combo especificado no es válido.", nameof(request));

        var comboName = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(comboName))
            throw new ArgumentException("El nombre del combo de mercado es obligatorio.", nameof(request));

        var comboSku = (request.Sku ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(comboSku))
            throw new ArgumentException("El SKU del combo de mercado es obligatorio.", nameof(request));

        if (request.SalePrice <= 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "El precio de venta del combo debe ser mayor a cero.");

        if (request.TargetComboStock < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "La cantidad de combos armados no puede ser negativa.");

        if (request.MinStock < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "El stock mínimo del combo no puede ser negativo.");

        if (request.Components == null || request.Components.Count == 0)
            throw new ArgumentException("El combo debe mantener al menos un producto componente.", nameof(request));

        foreach (var component in request.Components)
        {
            if (component.ProductId <= 0)
                throw new ArgumentException("Todos los componentes del combo deben corresponder a productos válidos.", nameof(request));
            if (component.ProductId == request.ComboProductId)
                throw new ArgumentException("Un combo no puede incluirse a sí mismo como componente.", nameof(request));
            if (component.QuantityPerCombo <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "La cantidad por combo de cada componente debe ser mayor a cero.");
        }

        var category = string.IsNullOrWhiteSpace(request.Category) ? "Combos" : request.Category.Trim();

        return ExecuteInTransaction(() =>
        {
            var existingProduct = GetRequiredProduct(request.ComboProductId);
            var oldComponents = _marketComboRepository.GetByComboProductId(existingProduct.Id);
            if (oldComponents.Count == 0)
            {
                throw new InvalidOperationException(
                    "El producto especificado no tiene una receta de combo registrada.");
            }

            var skuCollision = _productRepository.GetBySku(comboSku);
            if (skuCollision != null && skuCollision.Id != existingProduct.Id)
                throw new InvalidOperationException($"Ya existe un producto registrado con el SKU '{comboSku}'.");

            var aggregatedNew = request.Components
                .GroupBy(c => c.ProductId)
                .Select(g => (ProductId: g.Key, QuantityPerCombo: g.Sum(x => x.QuantityPerCombo)))
                .ToList();

            var newComponentProducts = new Dictionary<int, (Product Product, int QuantityPerCombo)>(aggregatedNew.Count);
            foreach (var (productId, qtyPerCombo) in aggregatedNew)
            {
                var compProduct = _productRepository.GetById(productId)
                    ?? throw new ArgumentException($"El producto componente Id={productId} no existe.", nameof(request));

                if (_marketComboRepository.IsComboProduct(compProduct.Id))
                {
                    throw new InvalidOperationException(
                        $"\"{compProduct.Name}\" ya es un combo de mercado y no puede usarse como componente de otro combo.");
                }

                newComponentProducts[productId] = (compProduct, qtyPerCombo);
            }

            var previousComboStock = _movementRepository.GetStockSumByProductId(existingProduct.Id);
            var oldQtyByProduct = oldComponents.ToDictionary(c => c.ComponentProductId, c => c.QuantityPerCombo);
            var allInvolvedIds = oldQtyByProduct.Keys
                .Union(newComponentProducts.Keys)
                .OrderBy(id => id)
                .ToList();

            var plannedDeltas = new List<(Product Product, int NetDeltaToDeduct, int AvailableStock)>();
            foreach (var componentId in allInvolvedIds)
            {
                var oldQty = oldQtyByProduct.GetValueOrDefault(componentId, 0);
                var newQty = newComponentProducts.TryGetValue(componentId, out var entry) ? entry.QuantityPerCombo : 0;
                var oldCommitted = checked(previousComboStock * oldQty);
                var newRequired = checked(request.TargetComboStock * newQty);
                var netDelta = checked(newRequired - oldCommitted);

                if (netDelta == 0)
                    continue;

                var compProduct = newComponentProducts.TryGetValue(componentId, out var newEntry)
                    ? newEntry.Product
                    : GetRequiredProduct(componentId);

                var available = _movementRepository.GetStockSumByProductId(componentId);
                if (netDelta > 0 && available < netDelta)
                {
                    throw new InvalidOperationException(
                        $"Stock insuficiente para el componente \"{compProduct.Name}\" del combo \"{comboName}\". Disponible: {available}, requerido adicional: {netDelta}.");
                }

                plannedDeltas.Add((compProduct, netDelta, available));
            }

            var activeCurrency = ResolveActiveCurrency();
            var normalizedSalePrice = PaymentMethodCatalog.NormalizeMonetaryAmount(request.SalePrice, activeCurrency);
            var rawPurchasePrice = newComponentProducts.Values.Sum(v => v.Product.PurchasePrice * v.QuantityPerCombo);
            var normalizedPurchasePrice = PaymentMethodCatalog.NormalizeMonetaryAmount(rawPurchasePrice, activeCurrency);
            var now = DateTime.Now;
            var (actorGuid, actorName) = ResolveCurrentActorIdentity();

            var changes = new List<MarketComboDeductionDto>(plannedDeltas.Count);
            foreach (var (compProduct, netDelta, available) in plannedDeltas)
            {
                if (netDelta > 0)
                {
                    var note = $"Ajuste de componente por edición del combo {comboName} ({comboSku})";
                    _movementRepository.Add(new StockMovement(
                        compProduct.Id,
                        netDelta,
                        MovementType.Exit,
                        note,
                        now,
                        actorGuid,
                        actorName,
                        unitPrice: compProduct.PurchasePrice,
                        currencyCode: activeCurrency,
                        productSku: compProduct.SKU,
                        originType: MovementOriginType.QuickAdjustment));

                    var remaining = available - netDelta;
                    _modificationRepository?.Add(new ProductModification(
                        compProduct.Id,
                        compProduct.SKU,
                        compProduct.Name,
                        "Edición de combo",
                        -netDelta,
                        available,
                        remaining,
                        actorName,
                        note,
                        now,
                        actorGuid));

                    changes.Add(new MarketComboDeductionDto(
                        compProduct.Id,
                        compProduct.SKU,
                        compProduct.Name,
                        netDelta,
                        available,
                        remaining));
                }
                else
                {
                    var restored = -netDelta;
                    var note = $"Reintegro de componente por edición del combo {comboName} ({comboSku})";
                    _movementRepository.Add(new StockMovement(
                        compProduct.Id,
                        restored,
                        MovementType.Entry,
                        note,
                        now,
                        actorGuid,
                        actorName,
                        unitPrice: compProduct.PurchasePrice,
                        currencyCode: activeCurrency,
                        productSku: compProduct.SKU,
                        originType: MovementOriginType.QuickAdjustment));

                    var remaining = available + restored;
                    _modificationRepository?.Add(new ProductModification(
                        compProduct.Id,
                        compProduct.SKU,
                        compProduct.Name,
                        "Edición de combo",
                        restored,
                        available,
                        remaining,
                        actorName,
                        note,
                        now,
                        actorGuid));

                    changes.Add(new MarketComboDeductionDto(
                        compProduct.Id,
                        compProduct.SKU,
                        compProduct.Name,
                        -restored,
                        available,
                        remaining));
                }
            }

            existingProduct.Update(
                comboName,
                comboSku,
                category,
                supplierId: null,
                normalizedPurchasePrice,
                normalizedSalePrice,
                request.MinStock);
            _productRepository.Update(existingProduct);

            _marketComboRepository.ReplaceComponents(
                existingProduct.Id,
                aggregatedNew.Select(item => new MarketComboComponent(existingProduct.Id, item.ProductId, item.QuantityPerCombo)));

            var stockDelta = request.TargetComboStock - previousComboStock;
            var componentsSummary = string.Join(
                " + ",
                aggregatedNew.Select(item => $"{item.QuantityPerCombo}x {newComponentProducts[item.ProductId].Product.Name}"));
            var comboNote = $"Edición de combo {comboName} ({comboSku}): {componentsSummary}";

            if (stockDelta > 0)
            {
                _movementRepository.Add(new StockMovement(
                    existingProduct.Id,
                    stockDelta,
                    MovementType.Entry,
                    comboNote,
                    now,
                    actorGuid,
                    actorName,
                    unitPrice: normalizedPurchasePrice,
                    currencyCode: activeCurrency,
                    productSku: existingProduct.SKU,
                    originType: MovementOriginType.QuickAdjustment));
            }
            else if (stockDelta < 0)
            {
                _movementRepository.Add(new StockMovement(
                    existingProduct.Id,
                    -stockDelta,
                    MovementType.Exit,
                    comboNote,
                    now,
                    actorGuid,
                    actorName,
                    unitPrice: normalizedPurchasePrice,
                    currencyCode: activeCurrency,
                    productSku: existingProduct.SKU,
                    originType: MovementOriginType.QuickAdjustment));
            }

            _modificationRepository?.Add(new ProductModification(
                existingProduct.Id,
                existingProduct.SKU,
                existingProduct.Name,
                "Edición de combo",
                stockDelta,
                previousComboStock,
                request.TargetComboStock,
                actorName,
                comboNote,
                now,
                actorGuid));

            return new UpdateMarketComboResultDto(
                existingProduct.Id,
                existingProduct.SKU,
                existingProduct.Name,
                normalizedPurchasePrice,
                normalizedSalePrice,
                previousComboStock,
                request.TargetComboStock,
                changes);
        });
    }

    private bool TryGetComboComponents(int productId, out IReadOnlyList<MarketComboComponent> components)
    {
        if (_marketComboRepository == null)
        {
            components = Array.Empty<MarketComboComponent>();
            return false;
        }

        components = _marketComboRepository.GetByComboProductId(productId);
        return components.Count > 0;
    }

    private void DeductComboComponentsForAdditionalAssembly(
        Product comboProduct,
        IReadOnlyList<MarketComboComponent> components,
        int additionalComboQuantity,
        string activeCurrency,
        DateTime timestamp,
        Guid? actorGuid,
        string actorName)
    {
        var planned = new List<(Product Component, int Required, int Available)>(components.Count);

        foreach (var line in components)
        {
            var component = GetRequiredProduct(line.ComponentProductId);
            var required = checked(line.QuantityPerCombo * additionalComboQuantity);
            var available = _movementRepository.GetStockSumByProductId(component.Id);
            if (available < required)
            {
                throw new InvalidOperationException(
                    $"Stock insuficiente para el componente \"{component.Name}\" del combo \"{comboProduct.Name}\". Disponible: {available}, requerido para armar {additionalComboQuantity} combo(s): {required}.");
            }

            planned.Add((component, required, available));
        }

        foreach (var (component, required, available) in planned)
        {
            var exitNote = $"Descuento por armado de {additionalComboQuantity}x {comboProduct.Name} ({comboProduct.SKU})";
            _movementRepository.Add(new StockMovement(
                component.Id,
                required,
                MovementType.Exit,
                exitNote,
                timestamp,
                actorGuid,
                actorName,
                unitPrice: component.PurchasePrice,
                currencyCode: activeCurrency,
                productSku: component.SKU,
                originType: MovementOriginType.QuickAdjustment));

            _modificationRepository?.Add(new ProductModification(
                component.Id,
                component.SKU,
                component.Name,
                "Armado de combo",
                -required,
                available,
                available - required,
                actorName,
                exitNote,
                timestamp,
                actorGuid));
        }
    }

    private void RestoreComboComponentsForDisassembly(
        Product comboProduct,
        IReadOnlyList<MarketComboComponent> components,
        int disassembledComboQuantity,
        string activeCurrency,
        DateTime timestamp,
        Guid? actorGuid,
        string actorName)
    {
        foreach (var line in components)
        {
            var component = GetRequiredProduct(line.ComponentProductId);
            var restored = checked(line.QuantityPerCombo * disassembledComboQuantity);
            var available = _movementRepository.GetStockSumByProductId(component.Id);
            var entryNote = $"Reintegro por desarme de {disassembledComboQuantity}x {comboProduct.Name} ({comboProduct.SKU})";

            _movementRepository.Add(new StockMovement(
                component.Id,
                restored,
                MovementType.Entry,
                entryNote,
                timestamp,
                actorGuid,
                actorName,
                unitPrice: component.PurchasePrice,
                currencyCode: activeCurrency,
                productSku: component.SKU,
                originType: MovementOriginType.QuickAdjustment));

            _modificationRepository?.Add(new ProductModification(
                component.Id,
                component.SKU,
                component.Name,
                "Desarme de combo",
                restored,
                available,
                available + restored,
                actorName,
                entryNote,
                timestamp,
                actorGuid));
        }
    }

    private string GenerateUniqueComboSku(
        string comboName,
        IReadOnlyList<(Product Product, int QuantityPerCombo, int RequiredTotal, int AvailableStock)> lines)
    {
        var signature = new System.Text.StringBuilder();
        signature.Append(comboName.ToUpperInvariant());
        foreach (var line in lines.OrderBy(l => l.Product.Id))
            signature.Append('|').Append(line.Product.Id).Append(':').Append(line.QuantityPerCombo);

        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(signature.ToString()));
        var baseSku = $"CMB-{Convert.ToHexString(hash, 0, 4)}";
        if (_productRepository.GetBySku(baseSku) == null)
            return baseSku;

        for (var suffix = 2; suffix < 1000; suffix++)
        {
            var candidate = $"{baseSku}-{suffix}";
            if (_productRepository.GetBySku(candidate) == null)
                return candidate;
        }

        return $"CMB-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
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
