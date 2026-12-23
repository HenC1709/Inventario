using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Coordinates per-employee shift cash reconciliation across POS sales, approved dispatches,
/// and store credit collections/refunds with fail-closed RBAC and atomic persistence.
/// </summary>
public sealed class CashClosureManager : ICashClosureService
{
    private readonly ICashClosureRepository _closureRepository;
    private readonly IStockMovementRepository _movementRepository;
    private readonly IProductRepository _productRepository;
    private readonly IUserRepository _userRepository;
    private readonly IDispatchRepository? _dispatchRepository;
    private readonly IStoreCreditRepository? _storeCreditRepository;
    private readonly ISettingsService? _settingsService;
    private readonly IAuthService? _authService;
    private readonly IUnitOfWork? _unitOfWork;

    /// <summary>Initializes a new instance of <see cref="CashClosureManager"/>.</summary>
    public CashClosureManager(
        ICashClosureRepository closureRepository,
        IStockMovementRepository movementRepository,
        IProductRepository productRepository,
        IUserRepository userRepository,
        IDispatchRepository? dispatchRepository = null,
        IStoreCreditRepository? storeCreditRepository = null,
        ISettingsService? settingsService = null,
        IAuthService? authService = null,
        IUnitOfWork? unitOfWork = null)
    {
        _closureRepository = closureRepository ?? throw new ArgumentNullException(nameof(closureRepository));
        _movementRepository = movementRepository ?? throw new ArgumentNullException(nameof(movementRepository));
        _productRepository = productRepository ?? throw new ArgumentNullException(nameof(productRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _dispatchRepository = dispatchRepository;
        _storeCreditRepository = storeCreditRepository;
        _settingsService = settingsService;
        _authService = authService;
        _unitOfWork = unitOfWork;
    }

    /// <inheritdoc />
    public DateTime GetSuggestedPeriodStart(Guid? employeeGuid = null, DateTime? referenceDate = null)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar el horario de cierre de caja");
        var (targetGuid, _) = ResolveTargetEmployee(employeeGuid);
        var now = referenceDate ?? DateTime.Now;
        var startOfDay = now.Date;

        var latest = _closureRepository.GetLatestByEmployee(targetGuid);
        if (latest == null || latest.PeriodEnd < startOfDay)
            return startOfDay;

        // Add 1 tick so consecutive shifts never overlap or double-count boundary sales.
        var nextStart = latest.PeriodEnd.AddTicks(1);
        return nextStart <= now ? nextStart : now;
    }

    /// <inheritdoc />
    public CashClosureSummaryDto PreviewClosure(CashClosurePreviewRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "previsualizar el cierre de caja");

        if (request.OpeningFloat < 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "La base inicial de caja no puede ser negativa.");

        if (request.CountedCash.HasValue && request.CountedCash.Value < 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "El efectivo contado no puede ser negativo.");

        var (targetGuid, targetName) = ResolveTargetEmployee(request.EmployeeGuid);
        var now = DateTime.Now;
        var periodEnd = request.PeriodEnd ?? now;
        var periodStart = request.PeriodStart ?? GetSuggestedPeriodStart(targetGuid, periodEnd);

        if (periodEnd < periodStart)
            throw new ArgumentException("La fecha de fin del turno no puede ser anterior al inicio.", nameof(request));

        var breakdown = ComputeShiftBreakdown(targetGuid, periodStart, periodEnd);
        var currencyCode = ResolveCurrencyCode();
        var expectedCash = request.OpeningFloat + breakdown.CashSales + breakdown.CashCreditPayments - breakdown.CashRefunds;
        var countedCash = request.CountedCash ?? expectedCash;
        var (actorGuid, actorName) = ResolveCurrentActor();

        var preview = new CashClosure(
            employeeGuid: targetGuid,
            employeeName: targetName,
            periodStart: periodStart,
            periodEnd: periodEnd,
            currencyCode: currencyCode,
            openingFloat: request.OpeningFloat,
            cashSalesAmount: breakdown.CashSales,
            cashCreditPaymentsAmount: breakdown.CashCreditPayments,
            cashRefundsAmount: breakdown.CashRefunds,
            countedCash: countedCash,
            transferAmount: breakdown.TransferNet,
            cardAmount: breakdown.CardNet,
            addiAmount: breakdown.AddiNet,
            sistecreditoAmount: breakdown.SistecreditoNet,
            storeCreditSalesAmount: breakdown.StoreCreditSales,
            salesCount: breakdown.SalesCount,
            creditPaymentsCount: breakdown.CreditPaymentsCount,
            notes: string.Empty,
            closedByGuid: actorGuid,
            closedByName: actorName,
            closedAt: now);

        return MapToDto(preview);
    }

    /// <inheritdoc />
    public CashClosureSummaryDto RegisterClosure(RegisterCashClosureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RolePermissions.EnsureAuthenticated(_authService, "registrar un cierre de caja");

        if (request.PeriodEnd < request.PeriodStart)
            throw new ArgumentException("La fecha de fin del turno no puede ser anterior al inicio.", nameof(request));

        if (request.OpeningFloat < 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "La base inicial de caja no puede ser negativa.");

        if (request.CountedCash < 0m)
            throw new ArgumentOutOfRangeException(nameof(request), "El efectivo contado no puede ser negativo.");

        return ExecuteInTransaction(() =>
        {
            var (targetGuid, targetName) = ResolveTargetEmployee(request.EmployeeGuid);

            if (_closureRepository.HasOverlappingPeriod(targetGuid, request.PeriodStart, request.PeriodEnd))
            {
                throw new InvalidOperationException(
                    "Ya existe un cierre de caja registrado que se solapa con el horario seleccionado para este empleado.");
            }

            var breakdown = ComputeShiftBreakdown(targetGuid, request.PeriodStart, request.PeriodEnd);
            var currencyCode = ResolveCurrencyCode();
            var (actorGuid, actorName) = ResolveCurrentActor();

            var closure = new CashClosure(
                employeeGuid: targetGuid,
                employeeName: targetName,
                periodStart: request.PeriodStart,
                periodEnd: request.PeriodEnd,
                currencyCode: currencyCode,
                openingFloat: request.OpeningFloat,
                cashSalesAmount: breakdown.CashSales,
                cashCreditPaymentsAmount: breakdown.CashCreditPayments,
                cashRefundsAmount: breakdown.CashRefunds,
                countedCash: request.CountedCash,
                transferAmount: breakdown.TransferNet,
                cardAmount: breakdown.CardNet,
                addiAmount: breakdown.AddiNet,
                sistecreditoAmount: breakdown.SistecreditoNet,
                storeCreditSalesAmount: breakdown.StoreCreditSales,
                salesCount: breakdown.SalesCount,
                creditPaymentsCount: breakdown.CreditPaymentsCount,
                notes: request.Notes,
                closedByGuid: actorGuid,
                closedByName: actorName,
                closedAt: DateTime.Now);

            _closureRepository.Add(closure);
            return MapToDto(closure);
        });
    }

    /// <inheritdoc />
    public IReadOnlyList<CashClosureSummaryDto> GetClosures(
        Guid? employeeGuid = null,
        DateTime? fromDate = null,
        DateTime? toDate = null)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar el historial de cierres de caja");

        var scopedGuid = employeeGuid;
        if (_authService?.CurrentUser is { } currentUser && !RolePermissions.CanViewAllEmployeeActivity(currentUser.Role))
        {
            if (employeeGuid.HasValue && employeeGuid.Value != currentUser.UserGuid)
                throw new InvalidOperationException("Solo el empleador (administrador) puede consultar cierres de caja de otros empleados.");

            scopedGuid = currentUser.UserGuid;
        }

        return _closureRepository
            .GetAll(scopedGuid, fromDate, toDate)
            .Select(MapToDto)
            .ToList();
    }

    /// <inheritdoc />
    public CashClosureSummaryDto? GetClosureById(int id)
    {
        RolePermissions.EnsureAuthenticated(_authService, "consultar un cierre de caja");
        var closure = _closureRepository.GetById(id);
        if (closure == null)
            return null;

        if (_authService?.CurrentUser is { } currentUser
            && !RolePermissions.CanViewAllEmployeeActivity(currentUser.Role)
            && closure.EmployeeGuid != currentUser.UserGuid)
        {
            throw new InvalidOperationException("Solo el empleador (administrador) puede consultar cierres de caja de otros empleados.");
        }

        return MapToDto(closure);
    }

    private ShiftBreakdown ComputeShiftBreakdown(Guid employeeGuid, DateTime periodStart, DateTime periodEnd)
    {
        var candidateMovements = _movementRepository
            .GetByMovementType(MovementType.Exit)
            .Where(m => m.PerformedByGuid == employeeGuid
                && m.Date >= periodStart
                && m.Date <= periodEnd
                && m.OriginType is MovementOriginType.Standard or MovementOriginType.Dispatch)
            .ToList();

        var excludedIds = new HashSet<int>();
        if (_dispatchRepository != null && candidateMovements.Any(m => m.OriginType == MovementOriginType.Dispatch))
        {
            excludedIds.UnionWith(_dispatchRepository.GetMovementIdsByStatuses(
                DispatchStatus.PendingReview,
                DispatchStatus.Stopped,
                DispatchStatus.Returned));
        }

        if (_storeCreditRepository != null && candidateMovements.Any(m => m.PaymentMethod == PaymentMethodType.StoreCredit))
        {
            excludedIds.UnionWith(_storeCreditRepository.GetCancelledSaleMovementIds());
        }

        var validSales = candidateMovements.Where(m => !excludedIds.Contains(m.Id)).ToList();
        Dictionary<int, Product>? productsById = null;
        if (validSales.Any(m => m.NetAmount <= 0m && !m.UnitPrice.HasValue))
            productsById = _productRepository.GetAll().ToDictionary(p => p.Id);

        decimal cashSales = 0m;
        decimal transferNet = 0m;
        decimal cardNet = 0m;
        decimal addiNet = 0m;
        decimal sistecreditoNet = 0m;
        decimal storeCreditSales = 0m;

        foreach (var sale in validSales)
        {
            var amount = ResolveSaleNetAmount(sale, productsById);
            switch (sale.PaymentMethod)
            {
                case PaymentMethodType.Cash:
                    cashSales += amount;
                    break;
                case PaymentMethodType.Transfer:
                    transferNet += amount;
                    break;
                case PaymentMethodType.Card:
                    cardNet += amount;
                    break;
                case PaymentMethodType.Addi:
                    addiNet += amount;
                    break;
                case PaymentMethodType.Sistecredito:
                    sistecreditoNet += amount;
                    break;
                case PaymentMethodType.StoreCredit:
                    storeCreditSales += amount;
                    break;
            }
        }

        decimal cashCreditPayments = 0m;
        decimal cashRefunds = 0m;
        var creditPaymentsCount = 0;

        if (_storeCreditRepository != null)
        {
            var shiftPayments = _storeCreditRepository
                .GetAllPayments()
                .Where(p => p.ReceivedByGuid == employeeGuid
                    && p.Date >= periodStart
                    && p.Date <= periodEnd
                    && !p.IsCreditBalanceTransfer)
                .ToList();

            foreach (var payment in shiftPayments)
            {
                creditPaymentsCount++;
                switch (payment.PaymentMethod)
                {
                    case PaymentMethodType.Cash:
                        if (payment.Amount >= 0m)
                            cashCreditPayments += payment.Amount;
                        else
                            cashRefunds += Math.Abs(payment.Amount);
                        break;
                    case PaymentMethodType.Transfer:
                        transferNet += payment.Amount;
                        break;
                    case PaymentMethodType.Card:
                        cardNet += payment.Amount;
                        break;
                    case PaymentMethodType.Addi:
                        addiNet += payment.Amount;
                        break;
                    case PaymentMethodType.Sistecredito:
                        sistecreditoNet += payment.Amount;
                        break;
                }
            }
        }

        return new ShiftBreakdown(
            CashSales: cashSales,
            CashCreditPayments: cashCreditPayments,
            CashRefunds: cashRefunds,
            TransferNet: transferNet,
            CardNet: cardNet,
            AddiNet: addiNet,
            SistecreditoNet: sistecreditoNet,
            StoreCreditSales: storeCreditSales,
            SalesCount: validSales.Count,
            CreditPaymentsCount: creditPaymentsCount);
    }

    private static decimal ResolveSaleNetAmount(StockMovement movement, IReadOnlyDictionary<int, Product>? productsById)
    {
        if (movement.NetAmount > 0m)
            return movement.NetAmount;

        var unitPrice = movement.UnitPrice
            ?? (productsById != null && productsById.TryGetValue(movement.ProductId, out var product) ? product.SalePrice : 0m);
        var baseAmount = (unitPrice * movement.Quantity) + movement.ShippingFee;
        return movement.FeeAddedToCustomer
            ? baseAmount
            : Math.Max(0m, baseAmount - movement.CommissionAmount);
    }

    private (Guid EmployeeGuid, string EmployeeName) ResolveTargetEmployee(Guid? requestedGuid)
    {
        var currentUser = _authService?.CurrentUser;
        if (currentUser != null && !RolePermissions.CanViewAllEmployeeActivity(currentUser.Role))
        {
            if (requestedGuid.HasValue && requestedGuid.Value != Guid.Empty && requestedGuid.Value != currentUser.UserGuid)
                throw new InvalidOperationException("Solo el empleador (administrador) puede realizar cierres de caja de otros empleados.");

            return (currentUser.UserGuid, currentUser.DisplayName);
        }

        var targetGuid = requestedGuid.HasValue && requestedGuid.Value != Guid.Empty
            ? requestedGuid.Value
            : currentUser?.UserGuid ?? Guid.Empty;

        if (targetGuid == Guid.Empty)
            throw new InvalidOperationException("Seleccione un empleado válido con GUID asignado para generar el cierre de caja.");

        var matchedUser = _userRepository.GetAll().FirstOrDefault(u => u.UserGuid == targetGuid);
        if (matchedUser != null)
            return (matchedUser.UserGuid, matchedUser.DisplayName);

        if (currentUser != null && currentUser.UserGuid == targetGuid)
            return (currentUser.UserGuid, currentUser.DisplayName);

        throw new ArgumentException("El empleado seleccionado no existe en el sistema.", nameof(requestedGuid));
    }

    private (Guid? ActorGuid, string ActorName) ResolveCurrentActor()
    {
        var user = _authService?.CurrentUser;
        return user != null ? (user.UserGuid, user.DisplayName) : (null, "Sistema");
    }

    private string ResolveCurrencyCode() =>
        CurrencyFormatter.NormalizeCurrencyCode(_settingsService?.GetSettings().CurrencyCode);

    private T ExecuteInTransaction<T>(Func<T> action) =>
        _unitOfWork != null ? _unitOfWork.ExecuteInTransaction(action) : action();

    private static CashClosureSummaryDto MapToDto(CashClosure closure) => new(
        Id: closure.Id,
        FolioCode: closure.FolioCode,
        EmployeeGuid: closure.EmployeeGuid,
        ShortEmployeeGuid: closure.ShortEmployeeGuid,
        EmployeeName: closure.EmployeeName,
        PeriodStart: closure.PeriodStart,
        PeriodEnd: closure.PeriodEnd,
        ClosedAt: closure.ClosedAt,
        CurrencyCode: closure.CurrencyCode,
        OpeningFloat: closure.OpeningFloat,
        CashSalesAmount: closure.CashSalesAmount,
        CashCreditPaymentsAmount: closure.CashCreditPaymentsAmount,
        CashRefundsAmount: closure.CashRefundsAmount,
        ExpectedCash: closure.ExpectedCash,
        CountedCash: closure.CountedCash,
        CashDifference: closure.CashDifference,
        TransferAmount: closure.TransferAmount,
        CardAmount: closure.CardAmount,
        AddiAmount: closure.AddiAmount,
        SistecreditoAmount: closure.SistecreditoAmount,
        StoreCreditSalesAmount: closure.StoreCreditSalesAmount,
        SalesCount: closure.SalesCount,
        CreditPaymentsCount: closure.CreditPaymentsCount,
        Notes: closure.Notes,
        ClosedByGuid: closure.ClosedByGuid,
        ClosedByName: closure.ClosedByName);

    private sealed record ShiftBreakdown(
        decimal CashSales,
        decimal CashCreditPayments,
        decimal CashRefunds,
        decimal TransferNet,
        decimal CardNet,
        decimal AddiNet,
        decimal SistecreditoNet,
        decimal StoreCreditSales,
        int SalesCount,
        int CreditPaymentsCount);
}
