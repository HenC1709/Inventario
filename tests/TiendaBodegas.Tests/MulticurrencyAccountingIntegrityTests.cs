using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.UI;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Integration tests verifying AUD-003: immutable historical unit-price snapshots,
/// full atomic multicurrency ledger conversion, protection against silent synchronous currency drift,
/// and low-purchase-price rounding floor.
/// </summary>
public sealed class MulticurrencyAccountingIntegrityTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>Initializes an isolated temporary directory for multicurrency tests.</summary>
    public MulticurrencyAccountingIntegrityTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"StockFlowMultiCurrencyTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);
    }

    /// <summary>
    /// Verifies editing a product's purchase or sale price in the catalog never rewrites historical
    /// movement valuations or employee audit totals.
    /// </summary>
    [Fact]
    public void EditingProductPrice_DoesNotAlterHistoricalMovementsOrEmployeeAudit()
    {
        using var provider = BuildProvider(4000m);
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Titular", "clave123");

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();

        var product = catalog.CreateProduct("Termo Acero", "SKU-SNAP-1", "Hogar", null, 5m, 10m, 2);
        inventory.RegisterEntry(product.Id, 10, "Compra inicial");
        inventory.RegisterMovement(new StockMovementRequest(
            ProductId: product.Id,
            MovementType: MovementType.Exit,
            Quantity: 2,
            Notes: "Venta original",
            PaymentMethod: PaymentMethodType.Cash));

        // Update product prices to completely different values.
        catalog.UpdateProduct(product.Id, "Termo Acero", "SKU-SNAP-1", "Hogar", null, 12m, 25m, 2);

        var details = inventory.GetMovementDetails(new StockMovementFilter(ProductId: product.Id)).ToList();
        var exitDetail = details.Single(m => m.MovementType == MovementType.Exit);
        var entryDetail = details.Single(m => m.MovementType == MovementType.Entry);

        Assert.Equal(10m, exitDetail.UnitPrice);
        Assert.Equal(20m, exitDetail.TotalAmount);
        Assert.Equal(5m, entryDetail.UnitPrice);
        Assert.Equal(50m, entryDetail.TotalAmount);

        var adminSummary = audit.GetEmployeeAuditSummaries().Single(s => s.Username == "admin");
        Assert.Equal(20m, adminSummary.SalesTotalAmount);

        var auditSale = audit.GetEmployeeAuditEvents(category: "Venta").Single(e => e.ProductSku == "SKU-SNAP-1");
        Assert.Equal(20m, auditSale.MonetaryAmount);
    }

    /// <summary>
    /// Verifies changing the operating currency via <see cref="ISettingsService.UpdateSettingsAsync"/>
    /// atomically re-denominates products, movements (unit price, commission, net), dispatches,
    /// store credit accounts/payments, and shipping fees without mixing currencies.
    /// </summary>
    [Fact]
    public async Task CurrencyChange_ConvertsProductsMovementsDispatchesCreditsAndShippingFeesAtomically()
    {
        using var provider = BuildProvider(4000m);
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Titular", "clave123");

        var settingsService = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var creditService = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();

        // Configure USD shipping fees and Addi 6% (AddToCustomer).
        settingsService.UpdateSettings(
            "Tienda Multimoneda",
            "USD",
            10,
            shippingBaseFee: 5m,
            shippingRatePerKm: 1m,
            shippingRatePerMinute: 0.5m,
            addiCommissionPercent: 6m,
            creditFeeMode: CreditFeeMode.AddToCustomer);

        var product = catalog.CreateProduct("Cafetera", "SKU-FX-1", "Hogar", null, 5m, 10m, 2);
        inventory.RegisterEntry(product.Id, 20, "Stock inicial");

        // 1. Addi 6% sale: 1 unit @ $10 USD -> Commission $0.60, Customer Total $10.60, Net $10.00.
        inventory.RegisterMovement(new StockMovementRequest(
            ProductId: product.Id,
            MovementType: MovementType.Exit,
            Quantity: 1,
            Notes: "Venta Addi",
            PaymentMethod: PaymentMethodType.Addi,
            PaymentReference: "ADDI-100"));

        // 2. Store credit sale: 2 units @ $10 USD = $20 USD, with $5 USD partial payment -> $15 USD remaining.
        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 1020304050", "Lucía Pérez", 10_000m);
        inventory.RegisterMovement(new StockMovementRequest(
            ProductId: product.Id,
            MovementType: MovementType.Exit,
            Quantity: 2,
            Notes: "Venta crédito",
            PaymentMethod: PaymentMethodType.StoreCredit,
            CustomerName: "Lucía Pérez",
            CustomerDocument: "1020304050"));
        var creditAccount = creditService.GetAccounts().Single();
        creditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(creditAccount.Id, 5m, PaymentMethodType.Cash));

        // 3. Prepaid dispatch: 1 unit @ $10 USD + $5 USD shipping = $15 USD.
        var dispatch = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            ProductId: product.Id,
            Quantity: 1,
            DistanceKm: 0m,
            EstimatedMinutes: 0,
            PaymentMethod: DispatchPaymentMethod.Prepaid,
            RecipientName: "Andrés Mora",
            DestinationAddress: "Carrera 7 #12-30",
            ReferenceCode: "TRF-01",
            SalePaymentMethod: PaymentMethodType.Transfer));

        // Switch USD -> COP at 4,000 COP/USD (passing unchanged USD shipping fees as SettingsViewModel does).
        var result = await settingsService.UpdateSettingsAsync(
            "Tienda Multimoneda",
            "COP",
            10,
            shippingBaseFee: 5m,
            shippingRatePerKm: 1m,
            shippingRatePerMinute: 0.5m,
            addiCommissionPercent: 6m,
            creditFeeMode: CreditFeeMode.AddToCustomer);

        Assert.True(result.CurrencyConverted);
        Assert.Equal("COP", result.Settings.CurrencyCode);
        Assert.Equal(20000m, result.Settings.ShippingBaseFee);
        Assert.Equal(4000m, result.Settings.ShippingRatePerKm);
        Assert.Equal(2000m, result.Settings.ShippingRatePerMinute);

        // Product converted cleanly.
        var convertedProduct = catalog.GetAllProducts().Single(p => p.Id == product.Id);
        Assert.Equal(20000m, convertedProduct.PurchasePrice);
        Assert.Equal(40000m, convertedProduct.SalePrice);

        // Addi sale: 40,000 + 2,400 = 42,400 COP; net = 40,000 COP (never mixed 40,000.60).
        var addiDetail = inventory.GetMovementDetails(new StockMovementFilter(PaymentMethod: PaymentMethodType.Addi)).Single();
        Assert.Equal(40000m, addiDetail.UnitPrice);
        Assert.Equal(2400m, addiDetail.CommissionAmount);
        Assert.Equal(42400m, addiDetail.TotalAmount);
        Assert.Equal(40000m, addiDetail.ResolvedNetAmount);

        // Store credit & payment converted cleanly.
        var convertedCredit = creditService.GetAccounts().Single(a => a.Id == creditAccount.Id);
        Assert.Equal(80000m, convertedCredit.OriginalAmount);
        Assert.Equal(20000m, convertedCredit.PaidAmount);
        Assert.Equal(60000m, convertedCredit.RemainingBalance);
        var convertedPayment = creditService.GetPayments(creditAccount.Id).Single();
        Assert.Equal(20000m, convertedPayment.Amount);

        // Dispatch converted cleanly.
        var convertedDispatch = dispatchService.GetDispatches().Single(d => d.Id == dispatch.Id);
        Assert.Equal(40000m, convertedDispatch.UnitPrice);
        Assert.Equal(40000m, convertedDispatch.SubtotalAmount);
        Assert.Equal(20000m, convertedDispatch.ShippingFee);
        Assert.Equal(60000m, convertedDispatch.TotalAmount);

        // Employee audit reflects exact COP totals (Addi 42,400 + StoreCredit 80,000 = 122,400 COP).
        var adminSummary = audit.GetEmployeeAuditSummaries().Single(s => s.Username == "admin");
        Assert.Equal(122400m, adminSummary.SalesTotalAmount);

        // Verify persisted CurrencyCode = "COP" directly in SQLite repositories.
        var movRepo = provider.GetRequiredService<IStockMovementRepository>();
        Assert.All(movRepo.GetByProductId(product.Id), m => Assert.Equal("COP", m.CurrencyCode));
        var dispRepo = provider.GetRequiredService<IDispatchRepository>();
        Assert.Equal("COP", dispRepo.GetById(dispatch.Id)!.CurrencyCode);
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        Assert.Equal("COP", creditRepo.GetAccountById(creditAccount.Id)!.CurrencyCode);
        Assert.Equal("COP", creditRepo.GetPaymentsByAccountId(creditAccount.Id).Single().CurrencyCode);
    }

    /// <summary>
    /// Verifies synchronous <see cref="ISettingsService.UpdateSettings"/> blocks silent currency changes
    /// when exchange-rate conversion is configured, and <see cref="Product.ConvertPrices"/> prevents
    /// positive purchase prices from rounding down to zero.
    /// </summary>
    [Fact]
    public void SynchronousUpdateSettings_RejectsUnconvertedCurrencyChange_AndConvertPricesProtectsPurchasePrice()
    {
        using var provider = BuildProvider(4000m);
        DependencyInjection.InitializeDatabase(provider);

        var settingsService = provider.GetRequiredService<ISettingsService>();
        Assert.Throws<InvalidOperationException>(() =>
            settingsService.UpdateSettings("Bodega", "COP", 10));
        Assert.Equal("USD", settingsService.GetSettings().CurrencyCode);

        var cheapProduct = new Product("Sobre", "SKU-CHEAP", "Papelería", null, 10m, 20m, 1);
        cheapProduct.ConvertPrices(0.00025m, decimalPlaces: 2);
        Assert.Equal(0.01m, cheapProduct.PurchasePrice);
        Assert.Equal(0.01m, cheapProduct.SalePrice);
    }

    /// <summary>
    /// Verifies ViewModels reload converted monetary figures when the operating currency changes.
    /// </summary>
    [Fact]
    public async Task ViewModels_ReloadConvertedAmountsWhenCurrencyChanges()
    {
        using var provider = BuildProvider(4000m);
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Titular", "clave123");

        var creditService = provider.GetRequiredService<IStoreCreditService>();
        creditService.CreateManualCredit(new CreateStoreCreditRequest("Cliente Prueba", 10m, "Saldo", CustomerDocument: "1020304050"));

        var creditsVm = provider.GetRequiredService<StoreCreditsViewModel>();
        creditsVm.LoadData();
        Assert.Equal(10m, creditsVm.Accounts.Single().OriginalAmount);

        var settingsService = provider.GetRequiredService<ISettingsService>();
        await settingsService.UpdateSettingsAsync("Almacén Central", "COP", 10);

        Assert.Equal("COP", creditsVm.CurrencyCode);
        Assert.Equal(40000m, creditsVm.Accounts.Single().OriginalAmount);
    }

    private ServiceProvider BuildProvider(decimal fixedRate)
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddSingleton<IExchangeRateService>(new StubFixedExchangeRateService(fixedRate));
        return services.BuildServiceProvider();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class StubFixedExchangeRateService : IExchangeRateService
    {
        private readonly decimal _rate;

        public StubFixedExchangeRateService(decimal rate) => _rate = rate;

        public Task<ExchangeRateQuote> GetExchangeRateAsync(
            string fromCurrency,
            string toCurrency,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExchangeRateQuote(
                fromCurrency,
                toCurrency,
                _rate,
                DateOnly.FromDateTime(DateTime.UtcNow),
                "Stub",
                IsFallback: false));
    }
}
