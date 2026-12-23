using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Json;
using TiendaBodegas.Infrastructure.Persistence.Repositories;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Services;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Converters;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Unit and integration tests covering R7 (Dashboard), R8 (Reports & CSV exports), and R9 (Settings persistence).
/// </summary>
public class DashboardReportsSettingsTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary directory for each test execution.
    /// </summary>
    public DashboardReportsSettingsTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasR7R9Tests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies that <see cref="DashboardViewModel"/> computes category percentages and critical alerts and navigates to filtered inventory.
    /// </summary>
    [Fact]
    public void DashboardViewModel_ComputesCategoryBarsAndAlerts_AndNavigatesToInventory()
    {
        using var provider = BuildSeededProvider();
        var mainVm = provider.GetRequiredService<MainViewModel>();
        var dashboardVm = provider.GetRequiredService<DashboardViewModel>();
        var inventoryVm = provider.GetRequiredService<InventoryViewModel>();

        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var allItems = inventoryService.GetProductStockSummary().ToList();
        var expectedAlertsCount = allItems.Count(item => item.IsLowStock || item.IsOutOfStock);
        var expectedTopCategory = allItems
            .GroupBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Category: group.Key, TotalUnits: group.Sum(i => i.TotalStock)))
            .OrderByDescending(entry => entry.TotalUnits)
            .ThenBy(entry => entry.Category, StringComparer.OrdinalIgnoreCase)
            .First();

        mainVm.ShowDashboardCommand.Execute(null);

        Assert.IsType<DashboardViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(4, dashboardVm.CategoryDistributions.Count);
        Assert.False(dashboardVm.HasNoCategories);
        Assert.False(dashboardVm.HasNoAlerts);
        Assert.Equal(expectedAlertsCount, dashboardVm.TotalAlertsCount);
        Assert.Equal(Math.Min(5, expectedAlertsCount), dashboardVm.CriticalAlerts.Count);

        var topCategory = dashboardVm.CategoryDistributions[0];
        Assert.Equal(expectedTopCategory.Category, topCategory.Category);
        Assert.Equal(expectedTopCategory.TotalUnits, topCategory.TotalUnits);
        Assert.Equal(100.0, topCategory.Percentage);
        Assert.Equal($"{expectedTopCategory.TotalUnits} uds.", topCategory.UnitsLabel);

        Assert.Equal(0, dashboardVm.CriticalAlerts[0].TotalStock);

        dashboardVm.ReviewCriticalProductsCommand.Execute(null);
        Assert.IsType<InventoryViewModel>(mainVm.CurrentViewModel);
        Assert.True(mainVm.IsInventoryActive);
        Assert.Equal(expectedAlertsCount, inventoryVm.FilteredItemsCount);

        mainVm.ShowDashboardCommand.Execute(null);
        dashboardVm.GoToInventoryCommand.Execute(null);
        Assert.IsType<InventoryViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(allItems.Count, inventoryVm.TotalProductsCount);
    }

    /// <summary>
    /// Verifies category valuation aggregation and 30-day low-rotation product detection in <see cref="InventoryManager"/>.
    /// </summary>
    [Fact]
    public void InventoryManager_ComputesCategoryValuationAndLowRotationAudit()
    {
        Directory.CreateDirectory(_tempDirectory);
        var referenceDate = new DateTime(2026, 11, 21, 12, 0, 0);

        var context = new JsonDataContext(_tempDirectory);
        var supplierRepo = new SupplierRepository(context);
        var productRepo = new ProductRepository(context);
        var movementRepo = new StockMovementRepository(context);

        var pOld = new Product("Café Antiguo", "OLD-01", "Alimentos", null, 5.00m, 8.00m, 5);
        var pRecent = new Product("Café Reciente", "REC-01", "Alimentos", null, 4.00m, 7.00m, 5);
        var pNeverMoved = new Product("Té Nuevo", "NEV-01", "Bebidas", null, 3.00m, 5.00m, 5);
        productRepo.Add(pOld);
        productRepo.Add(pRecent);
        productRepo.Add(pNeverMoved);

        var ticketsJson = $$"""
        [
          { "Id": 1, "Fecha": "{{referenceDate.AddDays(-45):O}}", "ProductoId": {{pOld.Id}}, "Cantidad": 10, "Tipo": 0, "Observaciones": "Compra antigua" },
          { "Id": 2, "Fecha": "{{referenceDate.AddDays(-5):O}}", "ProductoId": {{pRecent.Id}}, "Cantidad": 20, "Tipo": 0, "Observaciones": "Compra reciente" }
        ]
        """;
        File.WriteAllText(Path.Combine(_tempDirectory, "tickets.json"), ticketsJson);

        var reloadedContext = new JsonDataContext(_tempDirectory);
        reloadedContext.LoadJson();
        var reloadedProductRepo = new ProductRepository(reloadedContext);
        var reloadedMovementRepo = new StockMovementRepository(reloadedContext);
        var reloadedSupplierRepo = new SupplierRepository(reloadedContext);
        var inventoryManager = new InventoryManager(reloadedMovementRepo, reloadedProductRepo, reloadedSupplierRepo);

        var valuation = inventoryManager.GetCategoryValuationReport().ToList();
        Assert.Equal(2, valuation.Count);

        var foodValuation = valuation.First(v => v.Category == "Alimentos");
        Assert.Equal(2, foodValuation.ProductCount);
        Assert.Equal(30, foodValuation.TotalUnits);
        Assert.Equal(130.00m, foodValuation.TotalPurchaseCost);
        Assert.Equal(220.00m, foodValuation.TotalSaleValue);
        Assert.Equal(90.00m, foodValuation.EstimatedMargin);

        var lowRotation = inventoryManager.GetLowRotationProducts(30, referenceDate).ToList();
        Assert.Equal(2, lowRotation.Count);
        Assert.Equal("NEV-01", lowRotation[0].ProductSku);
        Assert.Null(lowRotation[0].LastMovementDate);
        Assert.Null(lowRotation[0].DaysWithoutMovement);

        Assert.Equal("OLD-01", lowRotation[1].ProductSku);
        Assert.Equal(45, lowRotation[1].DaysWithoutMovement);

        Assert.Throws<ArgumentOutOfRangeException>(() => inventoryManager.GetLowRotationProducts(0, referenceDate));
    }

    /// <summary>
    /// Verifies valuation CSV and low-rotation CSV generation and file export from <see cref="ReportsViewModel"/>.
    /// </summary>
    [Fact]
    public void ReportsViewModel_AndCsvExporter_GenerateValuationAndLowRotationExports()
    {
        using var provider = BuildSeededProvider();
        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var exportService = provider.GetRequiredService<IInventoryExportService>();

        var valuationCsv = exportService.GenerateValuationCsv(new[]
        {
            new CategoryValuationDto("Alimentos", 4, 208, 1200.00m, 1850.50m, 650.50m)
        });
        Assert.Contains("Categoría,Productos,Stock Total,Costo Compra Total,Valor Venta Total,Margen Estimado", valuationCsv);
        Assert.Contains("Alimentos,4,208,1200.00,1850.50,650.50", valuationCsv);
        Assert.Contains("TOTAL,4,208,1200.00,1850.50,650.50", valuationCsv);

        var lowRotCsv = exportService.GenerateLowRotationCsv(new[]
        {
            new LowRotationProductDto(1, "SKU-X", "Producto Sin Mov", "Limpieza", 0, null, null)
        });
        Assert.Contains("SKU-X,Producto Sin Mov,Limpieza,0,Sin movimientos,—", lowRotCsv);

        var valuationPath = Path.Combine(_tempDirectory, "valoracion.csv");
        var auditPath = Path.Combine(_tempDirectory, "rotacion.csv");
        var dialogStub = new StubReportsDialogService();
        var reportsVm = new ReportsViewModel(inventoryService, exportService, dialogStub);

        dialogStub.NextSavePath = valuationPath;
        reportsVm.ExportValuationCsvCommand.Execute(null);
        Assert.False(reportsVm.IsErrorMessage);
        Assert.True(File.Exists(valuationPath));
        Assert.Contains("TOTAL", File.ReadAllText(valuationPath));

        reportsVm.GenerateLowRotationReportCommand.Execute(null);
        Assert.True(reportsVm.HasGeneratedAudit);
        Assert.Equal(4, reportsVm.LowRotationItems.Count);
        Assert.False(reportsVm.HasNoLowRotationItems);

        dialogStub.NextSavePath = auditPath;
        reportsVm.ExportLowRotationCsvCommand.Execute(null);
        Assert.False(reportsVm.IsErrorMessage);
        Assert.True(File.Exists(auditPath));
        Assert.Contains("Sin movimientos", File.ReadAllText(auditPath));
    }

    /// <summary>
    /// Verifies <see cref="SettingsViewModel"/> validation, daily exchange-rate conversion on currency change,
    /// JSON persistence across reloads, and live propagation to inventory and movements.
    /// </summary>
    [Fact]
    public async Task SettingsViewModel_ValidatesPersistsAndConvertsPricesOnCurrencyChange()
    {
        var stubRates = new StubExchangeRateService(new Dictionary<(string From, string To), decimal>
        {
            [("USD", "COP")] = 4000m,
            [("COP", "EUR")] = 0.00025m
        });

        using (var provider = BuildSeededProvider(stubRates))
        {
            var settingsVm = provider.GetRequiredService<SettingsViewModel>();
            var inventoryVm = provider.GetRequiredService<InventoryViewModel>();
            var movementsVm = provider.GetRequiredService<MovementsViewModel>();
            var catalog = provider.GetRequiredService<ICatalogService>();
            var inventory = provider.GetRequiredService<IInventoryService>();

            settingsVm.BusinessName = "";
            settingsVm.LowStockThresholdText = "-2";
            await settingsVm.SaveSettingsCommand.ExecuteAsync(null);

            Assert.True(settingsVm.HasErrors);
            Assert.NotEmpty(settingsVm.GetErrors(nameof(SettingsViewModel.BusinessName)).Cast<string>());
            Assert.NotEmpty(settingsVm.GetErrors(nameof(SettingsViewModel.LowStockThresholdText)).Cast<string>());

            var expectedUsdTotal = inventory.GetProductStockSummary().Sum(item => item.SalePrice * item.TotalStock);
            var expectedCopFormatted = CurrencyFormatter.Format(expectedUsdTotal * 4000m, "COP", includeCodePrefix: false);
            var expectedEurFormatted = CurrencyFormatter.Format(expectedUsdTotal, "EUR", includeCodePrefix: false);

            // Switch USD -> COP at 1 USD = 4,000 COP
            settingsVm.BusinessName = "Bodega Central Norte";
            settingsVm.SelectedCurrencyCode = "COP";
            settingsVm.LowStockThresholdText = "12";
            await settingsVm.SaveSettingsCommand.ExecuteAsync(null);

            Assert.False(settingsVm.HasErrors);
            Assert.False(settingsVm.IsErrorMessage);
            Assert.Contains("4,000.00 COP", settingsVm.StatusMessage);
            Assert.Equal("COP", inventoryVm.CurrencyCode);
            Assert.Equal("$", inventoryVm.CurrencySymbol);
            Assert.Equal("PRECIO COMPRA (COP)", inventoryVm.PurchasePriceHeader);
            Assert.Equal("PRECIO VENTA (COP)", inventoryVm.SalePriceHeader);
            Assert.Equal(expectedCopFormatted, inventoryVm.FormattedEstimatedValue);

            var coffeeInCop = catalog.GetAllProducts().First(p => p.SKU == "SKU-10482");
            Assert.Equal(34000m, coffeeInCop.PurchasePrice);
            Assert.Equal(48000m, coffeeInCop.SalePrice);

            var coffeeExitInCop = movementsVm.Movements.First(m => m.ProductSku == "SKU-10482" && m.Quantity == 5);
            Assert.Equal(240000m, coffeeExitInCop.TotalAmount);
            Assert.Equal("COP", movementsVm.CurrencyCode);
            Assert.Equal("$", movementsVm.CurrencySymbol);

            // Colombian thousands-separator parsing in ProductFormViewModel while in COP
            var copProductForm = new ProductFormViewModel(
                catalog,
                inventory,
                defaultMinStock: 10,
                currencySymbol: "$",
                currencyCode: "COP");
            Assert.Equal("PRECIO COMPRA (COP $)", copProductForm.PurchasePriceLabel);
            Assert.Equal("PRECIO VENTA (COP $)", copProductForm.SalePriceLabel);
            copProductForm.Sku = "SKU-COP-1";
            copProductForm.Name = "Café Premium";
            copProductForm.Category = "Bebidas";
            copProductForm.PurchasePriceText = "18.000";
            copProductForm.SalePriceText = "24,500";
            copProductForm.StockText = "0";
            copProductForm.SaveCommand.Execute(null);
            Assert.False(copProductForm.HasErrors);
            var savedCopProduct = catalog.GetAllProducts().First(p => p.SKU == "SKU-COP-1");
            Assert.Equal(18000m, savedCopProduct.PurchasePrice);
            Assert.Equal(24500m, savedCopProduct.SalePrice);
            catalog.DeleteProduct(savedCopProduct.Id);

            // Switch COP -> EUR at 1 COP = 0.00025 EUR (back to 1:1 numeric scale for deterministic assertion)
            settingsVm.SelectedCurrencyCode = "EUR";
            settingsVm.LowStockThresholdText = "15";
            await settingsVm.SaveSettingsCommand.ExecuteAsync(null);

            Assert.False(settingsVm.HasErrors);
            Assert.False(settingsVm.IsErrorMessage);
            Assert.Equal("EUR", inventoryVm.CurrencyCode);
            Assert.Equal("€", inventoryVm.CurrencySymbol);
            Assert.Equal("PRECIO COMPRA (EUR)", inventoryVm.PurchasePriceHeader);
            Assert.Equal("PRECIO VENTA (EUR)", inventoryVm.SalePriceHeader);
            Assert.Equal(expectedEurFormatted, inventoryVm.FormattedEstimatedValue);
            Assert.Equal("EUR", movementsVm.CurrencyCode);
            Assert.Equal("€", movementsVm.CurrencySymbol);

            var productForm = new ProductFormViewModel(
                catalog,
                inventory,
                defaultMinStock: int.Parse(settingsVm.LowStockThresholdText),
                currencySymbol: inventoryVm.CurrencySymbol,
                currencyCode: inventoryVm.CurrencyCode);
            Assert.Equal("15", productForm.MinStockText);
            Assert.Equal("PRECIO COMPRA (EUR €)", productForm.PurchasePriceLabel);
            Assert.Equal("PRECIO VENTA (EUR €)", productForm.SalePriceLabel);

            var settingsService = provider.GetRequiredService<ISettingsService>();
            Assert.Throws<ArgumentException>(() => settingsService.UpdateSettings("Negocio", "MXN", 10));
            Assert.Throws<ArgumentException>(() => settingsService.UpdateSettings("Negocio", "GBP", 10));
        }

        using (var reloadedProvider = BuildServiceProviderOnly(stubRates))
        {
            DependencyInjection.InitializeDatabase(reloadedProvider);
            var reloadedSettingsVm = reloadedProvider.GetRequiredService<SettingsViewModel>();
            var reloadedInventoryVm = reloadedProvider.GetRequiredService<InventoryViewModel>();
            var reloadedCatalog = reloadedProvider.GetRequiredService<ICatalogService>();

            var reloadedInventory = reloadedProvider.GetRequiredService<IInventoryService>();
            var expectedReloadedEurFormatted = CurrencyFormatter.Format(
                reloadedInventory.GetProductStockSummary().Sum(item => item.SalePrice * item.TotalStock),
                "EUR",
                includeCodePrefix: false);

            Assert.Equal("Bodega Central Norte", reloadedSettingsVm.BusinessName);
            Assert.Equal("EUR", reloadedSettingsVm.SelectedCurrencyCode);
            Assert.Equal("15", reloadedSettingsVm.LowStockThresholdText);
            Assert.Equal("EUR", reloadedInventoryVm.CurrencyCode);
            Assert.Equal(expectedReloadedEurFormatted, reloadedInventoryVm.FormattedEstimatedValue);

            var reloadedCoffee = reloadedCatalog.GetAllProducts().First(p => p.SKU == "SKU-10482");
            Assert.Equal(8.50m, reloadedCoffee.PurchasePrice);
            Assert.Equal(12.00m, reloadedCoffee.SalePrice);
        }
    }

    /// <summary>
    /// Verifies <see cref="DailyExchangeRateService"/> primary parsing, daily caching, secondary failover,
    /// offline reference fallback, and same-currency shortcut.
    /// </summary>
    [Fact]
    public async Task DailyExchangeRateService_HandlesPrimaryCacheSecondaryAndOfflineFallback()
    {
        var today = new DateOnly(2026, 11, 21);

        // 1. Primary API succeeds and caches for the same day
        var primaryCalls = 0;
        var primaryHandler = new StubHttpMessageHandler(request =>
        {
            primaryCalls++;
            var json = """
            {
              "result": "success",
              "time_last_update_utc": "Sat, 21 Nov 2026 00:02:31 +0000",
              "rates": { "USD": 1, "COP": 4125.50, "EUR": 0.93 }
            }
            """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var primaryClient = new HttpClient(primaryHandler);
        var primaryService = new DailyExchangeRateService(primaryClient, () => today);

        var sameCurrency = await primaryService.GetExchangeRateAsync("USD", "USD");
        Assert.Equal(1m, sameCurrency.Rate);
        Assert.Equal(0, primaryCalls);

        var firstQuote = await primaryService.GetExchangeRateAsync("USD", "COP");
        var cachedQuote = await primaryService.GetExchangeRateAsync("USD", "COP");
        Assert.Equal(4125.50m, firstQuote.Rate);
        Assert.False(firstQuote.IsFallback);
        Assert.Equal("open.er-api.com", firstQuote.Source);
        Assert.Equal(firstQuote, cachedQuote);
        Assert.Equal(1, primaryCalls);

        // 2. Primary fails -> secondary jsDelivr currency-api succeeds
        var failoverHandler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.Host.Contains("open.er-api.com", StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

            var json = """
            {
              "date": "2026-11-21",
              "usd": { "cop": 4180.75, "eur": 0.94 }
            }
            """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var failoverClient = new HttpClient(failoverHandler);
        var failoverService = new DailyExchangeRateService(failoverClient, () => today);
        var secondaryQuote = await failoverService.GetExchangeRateAsync("USD", "COP");
        Assert.Equal(4180.75m, secondaryQuote.Rate);
        Assert.False(secondaryQuote.IsFallback);
        Assert.Equal("currency-api (jsDelivr)", secondaryQuote.Source);

        // 3. Both endpoints offline -> local reference fallback
        var offlineHandler = new StubHttpMessageHandler(_ => throw new HttpRequestException("Offline"));
        using var offlineClient = new HttpClient(offlineHandler);
        var offlineService = new DailyExchangeRateService(offlineClient, () => today);
        var fallbackQuote = await offlineService.GetExchangeRateAsync("USD", "COP");
        Assert.True(fallbackQuote.IsFallback);
        Assert.Equal(4200m, fallbackQuote.Rate);
    }

    [Fact]
    public async Task DailyExchangeRateService_EnforcesWhitelistSizeCapDatePinnedSecondaryAndSanityBounds()
    {
        var today = new DateOnly(2026, 12, 10);
        var requests = new List<Uri>();

        var handler = new StubHttpMessageHandler(request =>
        {
            requests.Add(request.RequestUri!);
            if (request.RequestUri!.Host.Contains("open.er-api.com", StringComparison.OrdinalIgnoreCase))
            {
                // Oversized body (> 256 KB) must be rejected without crashing.
                var oversizedJson = "{\"result\":\"success\",\"rates\":{\"COP\":4100},\"pad\":\""
                    + new string('A', DailyExchangeRateService.MaxResponseBytes + 1024)
                    + "\"}";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(oversizedJson, Encoding.UTF8, "application/json")
                };
            }

            // Secondary returns an absurd out-of-bounds rate (0.0000001).
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"date":"2026-12-10","usd":{"cop":0.0000001}}""", Encoding.UTF8, "application/json")
            };
        });

        using var client = new HttpClient(handler);
        var service = new DailyExchangeRateService(client, () => today);

        // Unsupported currency is rejected before any HTTP call.
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetExchangeRateAsync("BTC", "COP"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetExchangeRateAsync("USD", "../etc"));
        Assert.Empty(requests);

        // Oversized primary + anomalous secondary fall back cleanly to local reference rate.
        var quote = await service.GetExchangeRateAsync("USD", "COP");
        Assert.True(quote.IsFallback);
        Assert.Equal(4200m, quote.Rate);
        Assert.Equal(2, requests.Count);
        Assert.Contains("@2026-12-10", requests[1].AbsoluteUri, StringComparison.Ordinal);
        Assert.DoesNotContain("@latest", requests[1].AbsoluteUri, StringComparison.Ordinal);

        // Extreme rate (999999999999) is also rejected by sanity bounds.
        var extremeHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"result":"success","rates":{"COP":999999999999}}""", Encoding.UTF8, "application/json")
        });
        using var extremeClient = new HttpClient(extremeHandler);
        var extremeService = new DailyExchangeRateService(extremeClient, () => today);
        var safeQuote = await extremeService.GetExchangeRateAsync("USD", "COP");
        Assert.True(safeQuote.IsFallback);
        Assert.Equal(4200m, safeQuote.Rate);
    }

    [Fact]
    public async Task SettingsManager_RejectsAnomalousRateAndCreatesPreventiveBackupBeforeCurrencyConversion()
    {
        var anomalousRates = new StubExchangeRateService(new Dictionary<(string From, string To), decimal>
        {
            [("USD", "COP")] = 1_000_000_000m
        });

        using (var badProvider = BuildSeededProvider(anomalousRates))
        {
            var settingsService = badProvider.GetRequiredService<ISettingsService>();
            var catalogService = badProvider.GetRequiredService<ICatalogService>();
            var originalPrice = catalogService.GetAllProducts().First().SalePrice;

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                settingsService.UpdateSettingsAsync("Almacén Central", "COP", 10));

            Assert.Equal("USD", settingsService.GetSettings().CurrencyCode);
            Assert.Equal(originalPrice, catalogService.GetAllProducts().First().SalePrice);
        }

        // Valid currency conversion creates a preventive pre-currency-*.db backup before mutating prices.
        var validRates = new StubExchangeRateService(new Dictionary<(string From, string To), decimal>
        {
            [("USD", "COP")] = 4000m
        });
        using var goodProvider = BuildSeededProvider(validRates);
        var goodSettings = goodProvider.GetRequiredService<ISettingsService>();
        var backupService = goodProvider.GetRequiredService<IDatabaseBackupService>();

        var result = await goodSettings.UpdateSettingsAsync("Almacén Central", "COP", 10);
        Assert.True(result.CurrencyConverted);

        var backupDir = Path.Combine(backupService.ActiveDataDirectory, "backups");
        Assert.True(Directory.Exists(backupDir));
        var preventiveBackups = Directory.GetFiles(backupDir, "pre-currency-USD-COP-*.db");
        Assert.Single(preventiveBackups);
    }

    /// <summary>
    /// Verifies <see cref="Product.ConvertPrices"/> rounding/guards and <see cref="CurrencyAmountConverter"/> formatting.
    /// </summary>
    [Fact]
    public void ProductConvertPrices_AndCurrencyAmountConverter_BehaveAsExpected()
    {
        var product = new Product("Café", "SKU-1", "Alimentos", null, 8.50m, 12.00m, 5);
        product.ConvertPrices(4150.25m, decimalPlaces: 0);
        Assert.Equal(35277m, product.PurchasePrice);
        Assert.Equal(49803m, product.SalePrice);

        var tinyProduct = new Product("Bolsa", "SKU-2", "Hogar", null, 0m, 1.00m, 5);
        tinyProduct.ConvertPrices(0.0002m);
        Assert.Equal(0.01m, tinyProduct.SalePrice);

        Assert.Throws<ArgumentOutOfRangeException>(() => product.ConvertPrices(0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => product.ConvertPrices(-1m));

        var converter = new CurrencyAmountConverter();
        Assert.Equal("€2,605.10", converter.Convert(new object[] { 2605.10m, "EUR" }, typeof(string), null, CultureInfo.InvariantCulture));
        Assert.Equal("$49.803", converter.Convert(new object[] { 49803m, "COP" }, typeof(string), null, CultureInfo.InvariantCulture));
        Assert.Equal("COP $49.803", converter.Convert(new object[] { 49803m, "COP" }, typeof(string), "WithPrefix", CultureInfo.InvariantCulture));
        Assert.Equal("$300.000", CurrencyFormatter.Format(300000m, "COP"));
        Assert.Equal("$1.250.000", CurrencyFormatter.Format(1250000m, "COP"));
        Assert.Equal("$0", CurrencyFormatter.Format(0m, "COP"));
        Assert.Equal("$12.00", converter.Convert(new object[] { 12.00m, "USD" }, typeof(string), null, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// End-to-end R10 acceptance test covering suppliers, products, entries/exits, stock-shortage guards,
    /// protected deletions, low-stock alerts, daily currency conversion to COP, and category valuation CSV output.
    /// </summary>
    [Fact]
    public async Task FullInventoryLifecycle_UpdatesStockAlertsCurrencyAndValuationReport()
    {
        var stubRates = new StubExchangeRateService(new Dictionary<(string From, string To), decimal>
        {
            [("USD", "COP")] = 4000m
        });

        using var provider = BuildServiceProviderOnly(stubRates);
        provider.GetRequiredService<SqliteDataContext>().InitializeSchema();

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var exportService = provider.GetRequiredService<IInventoryExportService>();
        var dashboardVm = provider.GetRequiredService<DashboardViewModel>();
        var inventoryVm = provider.GetRequiredService<InventoryViewModel>();
        var settingsVm = provider.GetRequiredService<SettingsViewModel>();

        var supplier = catalog.CreateSupplier("Café de Origen S.A.S.", "ventas@cafeorigen.co", "Bebidas", SupplierStatus.Active);
        Assert.Equal("PRV-01", supplier.Code);

        var product = catalog.CreateProduct("Café Excelso 500g", "CAF-500", "Bebidas", supplier.Id, 6.00m, 10.00m, minStock: 45);

        inventory.RegisterEntry(product.Id, 50, "Compra lote #1");
        inventory.RegisterExit(product.Id, 10, "Venta mostrador");
        Assert.Equal(40, inventory.GetTotalStockByProduct(product.Id));

        var shortageEx = Assert.Throws<InvalidOperationException>(() =>
            inventory.RegisterExit(product.Id, 41, "Exceso"));
        Assert.Contains("Stock insuficiente", shortageEx.Message);

        Assert.Throws<InvalidOperationException>(() => catalog.DeleteSupplier(supplier.Id));
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(product.Id));

        dashboardVm.LoadData();
        inventoryVm.LoadData();

        Assert.Equal(1, dashboardVm.TotalAlertsCount);
        Assert.Equal(1, inventoryVm.LowAndOutOfStockCount);
        Assert.Equal(400.00m, inventoryVm.EstimatedTotalValue);

        settingsVm.BusinessName = "Almacén Andino";
        settingsVm.SelectedCurrencyCode = "COP";
        settingsVm.LowStockThresholdText = "12";
        await settingsVm.SaveSettingsCommand.ExecuteAsync(null);

        var updatedProduct = catalog.GetAllProducts().Single(p => p.Id == product.Id);
        Assert.Equal(24000m, updatedProduct.PurchasePrice);
        Assert.Equal(40000m, updatedProduct.SalePrice);
        Assert.Equal("COP", inventoryVm.CurrencyCode);
        Assert.Equal("$1.600.000", inventoryVm.FormattedEstimatedValue);

        var valuationCsv = exportService.GenerateValuationCsv(inventory.GetCategoryValuationReport());
        Assert.Contains("Bebidas,1,40,960000.00,1600000.00,640000.00", valuationCsv);
    }

    /// <summary>
    /// Verifies Clean Architecture boundaries: UI ViewModels depend only on Application/Domain contracts and dialogs,
    /// never on Infrastructure persistence or repository interfaces.
    /// </summary>
    [Fact]
    public void AllViewModelsAndViews_RespectCleanArchitectureBoundaries()
    {
        var viewModelTypes = typeof(MainViewModel).Assembly
            .GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                        && string.Equals(t.Namespace, "TiendaBodegas.UI.ViewModels", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(viewModelTypes);

        foreach (var vmType in viewModelTypes)
        {
            foreach (var ctor in vmType.GetConstructors())
            {
                foreach (var param in ctor.GetParameters())
                {
                    var ns = param.ParameterType.Namespace ?? string.Empty;
                    Assert.False(
                        ns.StartsWith("TiendaBodegas.Domain.Interfaces", StringComparison.Ordinal)
                        || ns.StartsWith("TiendaBodegas.Infrastructure", StringComparison.Ordinal),
                        $"{vmType.Name} constructor depends on forbidden type {param.ParameterType.FullName}.");
                }
            }

            foreach (var field in vmType.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                var ns = field.FieldType.Namespace ?? string.Empty;
                Assert.False(
                    ns.StartsWith("TiendaBodegas.Domain.Interfaces", StringComparison.Ordinal)
                    || ns.StartsWith("TiendaBodegas.Infrastructure", StringComparison.Ordinal),
                    $"{vmType.Name} field {field.Name} references forbidden type {field.FieldType.FullName}.");
            }
        }
    }

    /// <summary>
    /// Regression test for AUD-031: verifies <see cref="DailyExchangeRateService"/> handles timeouts, malformed JSON,
    /// invalid rates, same-day cache hits, and day-rollover cache invalidation cleanly.
    /// </summary>
    [Fact]
    public async Task DailyExchangeRateService_HandlesTimeoutMalformedJsonInvalidRatesAndDayRollover()
    {
        var currentDay = new DateOnly(2026, 11, 10);
        var mode = "timeout";
        var requestCount = 0;

        using var handler = new DelegateHttpMessageHandler(request =>
        {
            requestCount++;
            return mode switch
            {
                "timeout" => throw new TaskCanceledException("Simulated HTTP timeout"),
                "malformed" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{not valid json", Encoding.UTF8, "application/json")
                },
                "negative" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"result":"success","rates":{"COP":-4100}}""",
                        Encoding.UTF8,
                        "application/json")
                },
                "day1" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"result":"success","rates":{"COP":4100}}""",
                        Encoding.UTF8,
                        "application/json")
                },
                _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"result":"success","rates":{"COP":4150}}""",
                        Encoding.UTF8,
                        "application/json")
                }
            };
        });
        using var httpClient = new HttpClient(handler);
        var service = new DailyExchangeRateService(httpClient, () => currentDay);

        var timeoutQuote = await service.GetExchangeRateAsync("USD", "COP");
        Assert.True(timeoutQuote.IsFallback);
        Assert.True(timeoutQuote.Rate > 0m);

        mode = "malformed";
        var malformedQuote = await service.GetExchangeRateAsync("USD", "COP");
        Assert.True(malformedQuote.IsFallback);

        mode = "negative";
        var negativeQuote = await service.GetExchangeRateAsync("USD", "COP");
        Assert.True(negativeQuote.IsFallback);

        mode = "day1";
        requestCount = 0;
        var day1First = await service.GetExchangeRateAsync("USD", "COP");
        var day1Second = await service.GetExchangeRateAsync("USD", "COP");
        Assert.False(day1First.IsFallback);
        Assert.Equal(4100m, day1First.Rate);
        Assert.Equal(4100m, day1Second.Rate);
        Assert.Equal(1, requestCount);

        currentDay = currentDay.AddDays(1);
        mode = "day2";
        var day2Quote = await service.GetExchangeRateAsync("USD", "COP");
        Assert.False(day2Quote.IsFallback);
        Assert.Equal(4150m, day2Quote.Rate);
        Assert.Equal(2, requestCount);
    }

    /// <summary>
    /// Regression test for AUD-032: offline fallback exchange rates must not rewrite catalog prices silently;
    /// SettingsManager rejects them unless explicitly allowed and SettingsViewModel prompts for confirmation.
    /// </summary>
    [Fact]
    public async Task CurrencyConversion_WithOfflineFallbackRate_RequiresExplicitConfirmation()
    {
        var fallbackRateService = new FallbackOnlyExchangeRateService(4200m);
        using var provider = BuildSeededProvider(fallbackRateService);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Admin", "ClaveAdmin123");

        var settingsService = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var product = catalog.CreateProduct("Aceite 1L", "ACE-032", "Alimentos", null, 5m, 10m);

        // Direct call without explicit allowFallbackRate must fail without mutating currency or prices.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            settingsService.UpdateSettingsAsync("Almacén Central", "COP", 10));
        Assert.Equal("USD", settingsService.GetSettings().CurrencyCode);
        Assert.Equal(10m, catalog.GetAllProducts().Single(p => p.Id == product.Id).SalePrice);

        // SettingsViewModel with user cancelling confirmation must keep USD and original prices.
        var dialog = new StubReportsDialogService { ConfirmResult = false };
        var vm = new SettingsViewModel(settingsService, fallbackRateService, dialogService: dialog);
        vm.SelectedCurrencyCode = "COP";
        await vm.SaveSettingsAsync();

        Assert.True(vm.IsErrorMessage);
        Assert.Contains("cancelado", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("USD", settingsService.GetSettings().CurrencyCode);
        Assert.Equal(10m, catalog.GetAllProducts().Single(p => p.Id == product.Id).SalePrice);

        // SettingsViewModel with explicit user confirmation converts catalog and persists COP.
        dialog.ConfirmResult = true;
        await vm.SaveSettingsAsync();

        Assert.False(vm.IsErrorMessage);
        Assert.Equal("COP", settingsService.GetSettings().CurrencyCode);
        Assert.Equal(42000m, catalog.GetAllProducts().Single(p => p.Id == product.Id).SalePrice);
    }

    /// <summary>
    /// Regression test for AUD-038: invoking ReportsViewModel.LoadData() under a non-admin Seller session must
    /// handle RBAC InvalidOperationException cleanly inside PopulateEmployeeAudit/PopulateModifications instead of crashing.
    /// </summary>
    [Fact]
    public void ReportsViewModel_LoadDataAsSeller_HandlesUnauthorizedEmployeeAuditGracefully()
    {
        using var provider = BuildSeededProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var userService = provider.GetRequiredService<IUserService>();

        auth.RegisterInitialAdministrator("admin", "Admin", "ClaveAdmin123");
        userService.CreateUser("vendedor1", "Vendedor Uno", "ClaveVend123", UserRole.Seller);

        var reportsVm = provider.GetRequiredService<ReportsViewModel>();
        reportsVm.GenerateEmployeeAuditReportCommand.Execute(null);
        Assert.True(reportsVm.HasGeneratedEmployeeAudit);

        auth.Logout();
        auth.Login("vendedor1", "ClaveVend123");

        // Secondary entry points into PopulateEmployeeAudit() must catch RBAC InvalidOperationException cleanly.
        reportsVm.LoadData();

        Assert.True(reportsVm.IsErrorMessage);
        Assert.Empty(reportsVm.EmployeeAuditEvents);
        Assert.Empty(reportsVm.EmployeeAuditSummaries);
        Assert.Empty(reportsVm.ModificationItems);
    }

    private sealed class FallbackOnlyExchangeRateService : IExchangeRateService
    {
        private readonly decimal _rate;
        public FallbackOnlyExchangeRateService(decimal rate) => _rate = rate;

        public Task<ExchangeRateQuote> GetExchangeRateAsync(
            string fromCurrency,
            string toCurrency,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ExchangeRateQuote(
                fromCurrency,
                toCurrency,
                _rate,
                DateOnly.FromDateTime(DateTime.Today),
                "Tasa de referencia local",
                IsFallback: true));
        }
    }

    private sealed class DelegateHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public DelegateHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request));
    }

    private ServiceProvider BuildSeededProvider(IExchangeRateService? exchangeRateService = null)
    {
        var provider = BuildServiceProviderOnly(exchangeRateService);
        DependencyInjection.InitializeDatabase(provider);
        return provider;
    }

    private ServiceProvider BuildServiceProviderOnly(IExchangeRateService? exchangeRateService = null)
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        if (exchangeRateService != null)
            services.AddSingleton(exchangeRateService);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Cleans up the temporary directory after each test.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class StubReportsDialogService : IDialogService
    {
        public string? NextSavePath { get; set; }
        public bool ConfirmResult { get; set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => ConfirmResult;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => NextSavePath;
    }

    private sealed class StubExchangeRateService : IExchangeRateService
    {
        private readonly IReadOnlyDictionary<(string From, string To), decimal> _rates;

        public StubExchangeRateService(IReadOnlyDictionary<(string From, string To), decimal> rates)
        {
            _rates = rates;
        }

        public Task<ExchangeRateQuote> GetExchangeRateAsync(
            string fromCurrency,
            string toCurrency,
            CancellationToken cancellationToken = default)
        {
            var from = fromCurrency.ToUpperInvariant();
            var to = toCurrency.ToUpperInvariant();
            var rate = from == to ? 1m : _rates[(from, to)];
            return Task.FromResult(new ExchangeRateQuote(
                from,
                to,
                rate,
                new DateOnly(2026, 11, 21),
                "Stub",
                IsFallback: false));
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request));
    }
}
