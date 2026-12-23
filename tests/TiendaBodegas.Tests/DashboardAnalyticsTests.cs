using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.UI;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Unit and integration tests for E7.1 dashboard analytics aggregation in <see cref="IInventoryService"/>.
/// </summary>
public sealed class DashboardAnalyticsTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary SQLite directory for each test execution.
    /// </summary>
    public DashboardAnalyticsTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE71Tests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies daily trend bucketing, net payment mix, top-5 product ranking, baseline delta,
    /// and exclusion of quick adjustments and stock entries.
    /// </summary>
    [Fact]
    public void GetDashboardAnalytics_AggregatesDailyTrendPaymentMixTopProductsAndBaselineDelta()
    {
        using var provider = BuildEmptyProvider();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var products = Enumerable.Range(1, 6)
            .Select(i =>
            {
                var product = new Product($"Producto {i}", $"SKU-E71-{i:00}", "General", null, 5m, 10m * i, minStock: 5);
                productRepo.Add(product);
                return product;
            })
            .ToList();

        var referenceDate = new DateTime(2026, 12, 14, 15, 30, 0);

        // Prior 7-day window (2026-12-01..2026-12-07): 1 sale of 100.00 net.
        movementRepo.Add(new StockMovement(
            products[0].Id, 10, MovementType.Exit, "Venta previa",
            new DateTime(2026, 12, 4, 11, 0, 0),
            paymentMethod: PaymentMethodType.Cash,
            unitPrice: 10m,
            netAmount: 100m,
            currencyCode: "USD",
            productSku: products[0].SKU,
            originType: MovementOriginType.Standard));

        // Current 7-day window (2026-12-08..2026-12-14): 6 valid sales across Cash and Addi (with commission deducted).
        movementRepo.Add(new StockMovement(
            products[5].Id, 2, MovementType.Exit, "Venta top 1",
            new DateTime(2026, 12, 14, 10, 0, 0),
            paymentMethod: PaymentMethodType.Cash,
            unitPrice: 60m,
            netAmount: 120m,
            currencyCode: "USD",
            productSku: products[5].SKU,
            originType: MovementOriginType.Standard));

        movementRepo.Add(new StockMovement(
            products[4].Id, 2, MovementType.Exit, "Venta Addi",
            new DateTime(2026, 12, 14, 12, 0, 0),
            paymentMethod: PaymentMethodType.Addi,
            paymentReference: "ADDI-100",
            commissionPercent: 6m,
            commissionAmount: 6m,
            netAmount: 94m,
            feeAddedToCustomer: false,
            unitPrice: 50m,
            currencyCode: "USD",
            productSku: products[4].SKU,
            originType: MovementOriginType.Standard));

        movementRepo.Add(new StockMovement(
            products[3].Id, 1, MovementType.Exit, "Venta 3",
            new DateTime(2026, 12, 10, 9, 0, 0),
            paymentMethod: PaymentMethodType.Transfer,
            unitPrice: 40m,
            netAmount: 40m,
            currencyCode: "USD",
            productSku: products[3].SKU,
            originType: MovementOriginType.Standard));

        movementRepo.Add(new StockMovement(
            products[2].Id, 1, MovementType.Exit, "Venta 4",
            new DateTime(2026, 12, 9, 9, 0, 0),
            paymentMethod: PaymentMethodType.Cash,
            unitPrice: 30m,
            netAmount: 30m,
            currencyCode: "USD",
            productSku: products[2].SKU,
            originType: MovementOriginType.Standard));

        movementRepo.Add(new StockMovement(
            products[1].Id, 1, MovementType.Exit, "Venta 5",
            new DateTime(2026, 12, 8, 9, 0, 0),
            paymentMethod: PaymentMethodType.Cash,
            unitPrice: 20m,
            netAmount: 20m,
            currencyCode: "USD",
            productSku: products[1].SKU,
            originType: MovementOriginType.Standard));

        movementRepo.Add(new StockMovement(
            products[0].Id, 1, MovementType.Exit, "Venta 6 fuera de top 5",
            new DateTime(2026, 12, 8, 10, 0, 0),
            paymentMethod: PaymentMethodType.Cash,
            unitPrice: 10m,
            netAmount: 10m,
            currencyCode: "USD",
            productSku: products[0].SKU,
            originType: MovementOriginType.Standard));

        // Non-sales inside the window that must be excluded.
        movementRepo.Add(new StockMovement(
            products[0].Id, 5, MovementType.Exit, "Merma",
            new DateTime(2026, 12, 12, 10, 0, 0),
            unitPrice: 10m,
            netAmount: 50m,
            currencyCode: "USD",
            productSku: products[0].SKU,
            originType: MovementOriginType.QuickAdjustment));

        movementRepo.Add(new StockMovement(
            products[0].Id, 20, MovementType.Entry, "Compra",
            new DateTime(2026, 12, 12, 11, 0, 0),
            unitPrice: 5m,
            netAmount: 100m,
            currencyCode: "USD",
            productSku: products[0].SKU,
            originType: MovementOriginType.Standard));

        var result = inventory.GetDashboardAnalytics(days: 7, referenceDate: referenceDate);

        Assert.Equal(7, result.WindowDays);
        Assert.False(result.IsWeeklyGrouped);
        Assert.Equal(7, result.SalesTrend.Count);
        Assert.Equal(new DateTime(2026, 12, 8), result.WindowStart);
        Assert.Equal(new DateTime(2026, 12, 14), result.WindowEnd);

        // 120 + 94 + 40 + 30 + 20 + 10 = 314 net across 6 sales, 8 units.
        Assert.Equal(314m, result.TotalNetSales);
        Assert.Equal(6, result.TotalSalesCount);
        Assert.Equal(8, result.TotalUnitsSold);
        Assert.Equal(52.33m, result.AverageTicket);
        Assert.Equal(100m, result.PreviousPeriodNetSales);
        Assert.Equal(214.0m, result.PeriodChangePercent);

        // Last daily bucket (14/12) combines Cash 120 + Addi 94 = 214.
        var lastBucket = result.SalesTrend[^1];
        Assert.Equal("14/12", lastBucket.Label);
        Assert.Equal(214m, lastBucket.NetSalesAmount);
        Assert.Equal(2, lastBucket.SalesCount);

        // Payment mix ordered by net amount: Cash (180), Addi (94), Transfer (40).
        Assert.Equal(3, result.PaymentMix.Count);
        Assert.Equal(PaymentMethodType.Cash, result.PaymentMix[0].PaymentMethod);
        Assert.Equal(180m, result.PaymentMix[0].NetAmount);
        Assert.Equal(PaymentMethodType.Addi, result.PaymentMix[1].PaymentMethod);
        Assert.Equal(94m, result.PaymentMix[1].NetAmount);
        Assert.Equal(PaymentMethodType.Transfer, result.PaymentMix[2].PaymentMethod);
        Assert.Equal(40m, result.PaymentMix[2].NetAmount);

        // Top products capped at 5, ranked descending by net sales.
        Assert.Equal(5, result.TopProducts.Count);
        Assert.Equal(products[5].Id, result.TopProducts[0].ProductId);
        Assert.Equal(100.0, result.TopProducts[0].ShareOfTopPercentage);
        Assert.Equal(products[1].Id, result.TopProducts[4].ProductId);
        Assert.DoesNotContain(result.TopProducts, p => p.ProductId == products[0].Id);
    }

    /// <summary>
    /// Verifies weekly grouping for 90-day windows, null baseline delta when prior sales are zero,
    /// empty-state safety, and positive-days argument validation.
    /// </summary>
    [Fact]
    public void GetDashboardAnalytics_UsesWeeklyBucketsFor90Days_AndReturnsNullDeltaWithoutBaseline()
    {
        using var provider = BuildEmptyProvider();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var referenceDate = new DateTime(2026, 12, 14, 10, 0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.GetDashboardAnalytics(0, referenceDate));

        var emptyResult = inventory.GetDashboardAnalytics(90, referenceDate);
        Assert.True(emptyResult.IsWeeklyGrouped);
        Assert.Equal(13, emptyResult.SalesTrend.Count);
        Assert.Equal(0m, emptyResult.TotalNetSales);
        Assert.Equal(0, emptyResult.TotalSalesCount);
        Assert.Equal(0m, emptyResult.AverageTicket);
        Assert.Null(emptyResult.PeriodChangePercent);
        Assert.Empty(emptyResult.PaymentMix);
        Assert.Empty(emptyResult.TopProducts);

        var product = new Product("Café 500g", "SKU-90D", "Alimentos", null, 5m, 15m, minStock: 5);
        productRepo.Add(product);
        movementRepo.Add(new StockMovement(
            product.Id, 2, MovementType.Exit, "Venta reciente",
            referenceDate.AddDays(-3),
            paymentMethod: PaymentMethodType.Card,
            unitPrice: 15m,
            netAmount: 30m,
            currencyCode: "USD",
            productSku: product.SKU,
            originType: MovementOriginType.Standard));

        var populatedResult = inventory.GetDashboardAnalytics(90, referenceDate);
        Assert.Equal(30m, populatedResult.TotalNetSales);
        Assert.Equal(0m, populatedResult.PreviousPeriodNetSales);
        Assert.Null(populatedResult.PeriodChangePercent);
        Assert.Equal(30m, populatedResult.SalesTrend.Sum(b => b.NetSalesAmount));
    }

    /// <summary>
    /// Verifies that stopped dispatches and cancelled store credits are excluded from net sales totals.
    /// </summary>
    [Fact]
    public void GetDashboardAnalytics_ExcludesStoppedDispatchesAndCancelledStoreCredits()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");

        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        var product = new Product("Aceite 1L", "SKU-EXCL", "Alimentos", null, 8m, 20m, minStock: 2);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 50, "Stock inicial");

        // 1. Valid approved dispatch: 2 * 20 = 40 (included).
        var validDispatch = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 2, "Cliente Valido", "Calle 1", DispatchPaymentMethod.Prepaid,
            ReferenceCode: "TRF-001",
            SalePaymentMethod: PaymentMethodType.Transfer));
        dispatches.ApproveDispatch(validDispatch.Id, "Comprobante OK");

        // 2. Unapproved pending dispatch: 1 * 20 = 20 (excluded until approved).
        _ = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Cliente Pendiente", "Calle 1B", DispatchPaymentMethod.Prepaid,
            ReferenceCode: "TRF-PEND",
            SalePaymentMethod: PaymentMethodType.Transfer));

        // 3. Stopped dispatch: 3 * 20 = 60 (excluded).
        var stoppedDispatch = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 3, "Cliente Falso", "Calle 2", DispatchPaymentMethod.Prepaid,
            ReferenceCode: "TRF-002",
            SalePaymentMethod: PaymentMethodType.Transfer));
        dispatches.StopDispatch(stoppedDispatch.Id, "Comprobante falso");

        // 4. Cancelled store credit sale: 4 * 20 = 80 (excluded).
        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 1020304050", "Cliente Anulado", 10_000m);
        inventory.RegisterMovement(new StockMovementRequest(
            product.Id, MovementType.Exit, 4, "Venta a crédito",
            PaymentMethod: PaymentMethodType.StoreCredit,
            CustomerName: "Cliente Anulado",
            CustomerDocument: "CC 1020304050"));
        var creditAccount = storeCredits.GetAccounts().Single();
        storeCredits.CancelCredit(creditAccount.Id, "Anulación de prueba");

        var analytics = inventory.GetDashboardAnalytics(days: 7);

        Assert.Equal(1, analytics.TotalSalesCount);
        Assert.Equal(2, analytics.TotalUnitsSold);
        Assert.Equal(40m, analytics.TotalNetSales);
        Assert.Single(analytics.PaymentMix);
        Assert.Equal(PaymentMethodType.Transfer, analytics.PaymentMix[0].PaymentMethod);
    }

    /// <summary>
    /// Verifies that sellers only see their own sales with an honest scope label while administrators see store totals.
    /// </summary>
    [Fact]
    public void GetDashboardAnalytics_ScopesSellerToOwnSales_AndAdminSeesStoreTotal()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        users.CreateUser("vendedor1", "Ana Vendedora", "VendeSegura1!", UserRole.Seller);

        var product = new Product("Azúcar 1kg", "SKU-RBAC", "Alimentos", null, 2m, 10m, minStock: 5);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 40, "Stock inicial");

        // Admin records a 30.00 sale.
        inventory.RegisterMovement(new StockMovementRequest(
            product.Id, MovementType.Exit, 3, "Venta admin",
            PaymentMethod: PaymentMethodType.Cash));

        // Seller logs in and records a 20.00 sale.
        auth.Logout();
        auth.Login("vendedor1", "VendeSegura1!");
        inventory.RegisterMovement(new StockMovementRequest(
            product.Id, MovementType.Exit, 2, "Venta empleada",
            PaymentMethod: PaymentMethodType.Transfer));

        var sellerAnalytics = inventory.GetDashboardAnalytics(days: 7);
        Assert.True(sellerAnalytics.IsScopedToCurrentEmployee);
        Assert.Equal("Tus ventas", sellerAnalytics.ScopeLabel);
        Assert.Equal(1, sellerAnalytics.TotalSalesCount);
        Assert.Equal(20m, sellerAnalytics.TotalNetSales);

        // Admin logs back in and sees both sales (50.00).
        auth.Logout();
        auth.Login("admin", "AdminSegura1!");
        var adminAnalytics = inventory.GetDashboardAnalytics(days: 7);
        Assert.False(adminAnalytics.IsScopedToCurrentEmployee);
        Assert.Equal("Ventas de la tienda", adminAnalytics.ScopeLabel);
        Assert.Equal(2, adminAnalytics.TotalSalesCount);
        Assert.Equal(50m, adminAnalytics.TotalNetSales);
    }

    /// <summary>
    /// Verifies period switching (7D/30D/90D), role-aware headings, empty-state sales navigation,
    /// and complete cleanup on <see cref="DashboardViewModel.ResetSessionState"/>.
    /// </summary>
    [Fact]
    public void DashboardViewModel_SwitchesPeriods_NavigatesToSales_AndResetsSessionState()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();

        auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        users.CreateUser("vendedor1", "Ana Vendedora", "VendeSegura1!", UserRole.Seller);

        var mainVm = provider.GetRequiredService<MainViewModel>();
        var dashboardVm = provider.GetRequiredService<DashboardViewModel>();

        // Empty store shows actionable empty state and navigates to Sales.
        mainVm.ShowDashboardCommand.Execute(null);
        Assert.False(dashboardVm.IsLoading);
        Assert.False(dashboardVm.HasError);
        Assert.True(dashboardVm.HasNoSalesData);
        Assert.Equal("Sin base en periodo previo", dashboardVm.PeriodChangeLabel);
        Assert.Contains("últimos 30 días", dashboardVm.EmptySalesMessage);

        dashboardVm.GoToSalesCommand.Execute(null);
        Assert.IsType<MovementsViewModel>(mainVm.CurrentViewModel);
        Assert.True(mainVm.IsSalesActive);

        // Add one recent sale and one older sale inside 90D (outside 7D).
        var product = new Product("Café 1kg", "SKU-VM-01", "Alimentos", null, 5m, 25m, minStock: 3);
        productRepo.Add(product);
        var now = DateTime.Now;
        movementRepo.Add(new StockMovement(
            product.Id, 2, MovementType.Exit, "Venta hoy", now.AddHours(-1),
            performedByGuid: auth.CurrentUser!.UserGuid,
            performedByName: auth.CurrentUser.DisplayName,
            paymentMethod: PaymentMethodType.Cash,
            unitPrice: 25m, netAmount: 50m, currencyCode: "USD", productSku: product.SKU));
        movementRepo.Add(new StockMovement(
            product.Id, 3, MovementType.Exit, "Venta hace 45 días", now.AddDays(-45),
            performedByGuid: auth.CurrentUser.UserGuid,
            performedByName: auth.CurrentUser.DisplayName,
            paymentMethod: PaymentMethodType.Transfer,
            unitPrice: 25m, netAmount: 75m, currencyCode: "USD", productSku: product.SKU));

        dashboardVm.SelectPeriodCommand.Execute("7");
        Assert.True(dashboardVm.Is7DaysSelected);
        Assert.False(dashboardVm.IsWeeklyTrend);
        Assert.Equal(7, dashboardVm.SalesTrendBars.Count);
        Assert.Equal(50m, dashboardVm.PeriodNetSales);
        Assert.Single(dashboardVm.PaymentMixItems);
        Assert.Single(dashboardVm.TopSellingProducts);
        Assert.Equal("Ventas netas de la tienda (últimos 7 días)", dashboardVm.SalesTrendHeading);

        dashboardVm.SelectPeriodCommand.Execute("90");
        Assert.True(dashboardVm.Is90DaysSelected);
        Assert.True(dashboardVm.IsWeeklyTrend);
        Assert.Equal(13, dashboardVm.SalesTrendBars.Count);
        Assert.Equal(125m, dashboardVm.PeriodNetSales);
        Assert.Equal(2, dashboardVm.PaymentMixItems.Count);

        // Unsupported period values are ignored.
        dashboardVm.SelectPeriodCommand.Execute("15");
        Assert.Equal(90, dashboardVm.SelectedPeriodDays);

        // Seller sees role-honest heading and only their own sales.
        auth.Logout();
        auth.Login("vendedor1", "VendeSegura1!");
        dashboardVm.LoadData();
        Assert.True(dashboardVm.IsScopedToCurrentEmployee);
        Assert.Equal("Tus ventas netas (últimos 90 días)", dashboardVm.SalesTrendHeading);
        Assert.Equal(0m, dashboardVm.PeriodNetSales);

        // ResetSessionState clears analytics state and returns period to default 30D.
        dashboardVm.ResetSessionState();
        Assert.Equal(30, dashboardVm.SelectedPeriodDays);
        Assert.Empty(dashboardVm.SalesTrendBars);
        Assert.Empty(dashboardVm.PaymentMixItems);
        Assert.Empty(dashboardVm.TopSellingProducts);
        Assert.Equal(0m, dashboardVm.PeriodNetSales);
        Assert.False(dashboardVm.HasError);
    }

    /// <summary>
    /// Verifies pre-login construction does not fail when users exist without an active session,
    /// and verifies error-state capture plus recovery via <see cref="DashboardViewModel.RetryLoadCommand"/>.
    /// </summary>
    [Fact]
    public void DashboardViewModel_HandlesUnauthenticatedStartupAndErrorRecovery()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        auth.Logout();

        // Resolving DashboardViewModel with users configured and no signed-in user must not throw.
        var unauthenticatedVm = new DashboardViewModel(
            provider.GetRequiredService<IInventoryService>(),
            provider.GetRequiredService<IStoreCreditService>(),
            provider.GetRequiredService<ISettingsService>(),
            auth);
        Assert.False(unauthenticatedVm.HasError);
        Assert.Empty(unauthenticatedVm.SalesTrendBars);

        // Simulated analytics failure surfaces an explicit error state and recovers on retry.
        var faultyInventory = new FaultyDashboardInventoryService(failAnalytics: true);
        var resilientVm = new DashboardViewModel(faultyInventory);
        Assert.True(resilientVm.HasError);
        Assert.False(resilientVm.HasNoSalesData);
        Assert.Contains("Error simulado", resilientVm.ErrorMessage);

        faultyInventory.FailAnalytics = false;
        resilientVm.RetryLoadCommand.Execute(null);
        Assert.False(resilientVm.HasError);
        Assert.Equal(1, resilientVm.PeriodSalesCount);
        Assert.Equal(120m, resilientVm.PeriodNetSales);
    }

    private sealed class FaultyDashboardInventoryService : IInventoryService
    {
        public bool FailAnalytics { get; set; }

        public FaultyDashboardInventoryService(bool failAnalytics) => FailAnalytics = failAnalytics;

        public DashboardAnalyticsDto GetDashboardAnalytics(int days = 30, DateTime? referenceDate = null)
        {
            if (FailAnalytics)
                throw new InvalidOperationException("Error simulado de lectura");

            var today = (referenceDate ?? DateTime.Now).Date;
            return new DashboardAnalyticsDto(
                days,
                today.AddDays(-(days - 1)),
                today,
                days > 31,
                "USD",
                false,
                "Ventas de la tienda",
                120m,
                1,
                2,
                120m,
                100m,
                20m,
                new[] { new DashboardSalesBucketDto(today, today, today.ToString("dd/MM"), today.ToString("dd/MM/yyyy"), 120m, 1, 2) },
                new[] { new DashboardPaymentMixItemDto(PaymentMethodType.Cash, "Efectivo", 120m, 1, 100.0) },
                new[] { new DashboardTopProductDto(1, "SKU-1", "Café", 2, 120m, 100.0) });
        }

        public IEnumerable<ProductStockSummaryDto> GetProductStockSummary() => Array.Empty<ProductStockSummaryDto>();
        public void RegisterMovement(StockMovementRequest request) => throw new NotImplementedException();
        public void RegisterEntry(int productId, int quantity, string notes) => throw new NotImplementedException();
        public void RegisterExit(int productId, int quantity, string notes) => throw new NotImplementedException();
        public IEnumerable<StockMovement> GetMovements(StockMovementFilter? filter = null) => Array.Empty<StockMovement>();
        public IEnumerable<StockMovementDisplayDto> GetMovementDetails(StockMovementFilter? filter = null) => Array.Empty<StockMovementDisplayDto>();
        public int GetTotalStockByProduct(int productId) => 0;
        public IEnumerable<CategoryValuationDto> GetCategoryValuationReport() => Array.Empty<CategoryValuationDto>();
        public IEnumerable<LowRotationProductDto> GetLowRotationProducts(int days = 30, DateTime? referenceDate = null) => Array.Empty<LowRotationProductDto>();
        public ProductModificationDto AdjustStockQuick(int productId, int quantityDelta, string notes = "") => throw new NotImplementedException();
        public IEnumerable<ProductModificationDto> GetProductModifications(ProductModificationFilter? filter = null) => Array.Empty<ProductModificationDto>();
    }

    private ServiceProvider BuildEmptyProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteDataContext>().InitializeSchema();
        return provider;
    }

    /// <summary>
    /// Releases SQLite pools and deletes the isolated test directory.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
