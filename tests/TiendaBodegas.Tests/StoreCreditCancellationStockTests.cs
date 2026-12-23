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
/// Regression tests for PR 2 covering transactional stock restoration on manual store credit cancellation,
/// combo handling, rollback atomicity, RBAC, v23 migration backfill, and manual credit form pricing/browsing.
/// </summary>
public class StoreCreditCancellationStockTests : IDisposable
{
    private readonly string _tempDirectory;

    public StoreCreditCancellationStockTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasCreditCancelStockTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void CancelManualCredit_RestoresExactDeductedUnitsForNormalProducts_PreservesHistory_AndBlocksDuplicateRestore()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();

        var productA = catalog.CreateProduct("Café Molido 500g", "CAF-CAN-01", "Alimentos", null, 3m, 6m, minStock: 2);
        var productB = catalog.CreateProduct("Azúcar Morena 1kg", "AZU-CAN-02", "Alimentos", null, 2m, 4m, minStock: 2);
        inventory.RegisterInitialStock(productA.Id, 10);
        inventory.RegisterInitialStock(productB.Id, 8);

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Carlos Méndez",
            OriginalAmount: 26m,
            ProductSummary: "Café Molido 500g (x3) + Azúcar Morena 1kg (x2)",
            CustomerDocument: "1011223344",
            Items:
            [
                new StoreCreditProductItem(productA.Id, 3),
                new StoreCreditProductItem(productB.Id, 2)
            ]));

        Assert.Equal(7, inventory.GetTotalStockByProduct(productA.Id));
        Assert.Equal(6, inventory.GetTotalStockByProduct(productB.Id));

        var linksBefore = creditRepo.GetStockMovementLinksByAccountId(created.Id);
        Assert.Equal(2, linksBefore.Count);
        Assert.All(linksBefore, l => Assert.Null(l.RestoredMovementId));

        var cancelled = credits.CancelCredit(created.Id, "Cliente desistió de la compra");
        Assert.Equal(StoreCreditStatus.Cancelled, cancelled.Status);

        // Exact deducted quantities are restored.
        Assert.Equal(10, inventory.GetTotalStockByProduct(productA.Id));
        Assert.Equal(8, inventory.GetTotalStockByProduct(productB.Id));

        // Original exits are preserved and compensating restore entries are traceable.
        var movementsA = movementRepo.GetByProductId(productA.Id).ToList();
        var exitA = Assert.Single(movementsA, m => m.MovementType == MovementType.Exit && m.PaymentReference == created.FolioCode);
        var restoreA = Assert.Single(movementsA, m => m.MovementType == MovementType.Entry && m.OriginType == MovementOriginType.DispatchRestore && m.PaymentReference == created.FolioCode);
        Assert.Equal(3, exitA.Quantity);
        Assert.Equal(3, restoreA.Quantity);
        Assert.Contains("Reintegro por anulación", restoreA.Notes);
        Assert.Contains("Cliente desistió de la compra", restoreA.Notes);

        var movementsB = movementRepo.GetByProductId(productB.Id).ToList();
        var exitB = Assert.Single(movementsB, m => m.MovementType == MovementType.Exit && m.PaymentReference == created.FolioCode);
        var restoreB = Assert.Single(movementsB, m => m.MovementType == MovementType.Entry && m.OriginType == MovementOriginType.DispatchRestore && m.PaymentReference == created.FolioCode);
        Assert.Equal(2, exitB.Quantity);
        Assert.Equal(2, restoreB.Quantity);

        // Links are marked restored and cannot be restored a second time.
        var linksAfter = creditRepo.GetStockMovementLinksByAccountId(created.Id);
        Assert.All(linksAfter, l =>
        {
            Assert.NotNull(l.RestoredMovementId);
            Assert.NotNull(l.RestoredAt);
            Assert.False(creditRepo.TryMarkStockMovementRestored(l.Id, l.RestoredMovementId!.Value, DateTime.Now));
        });

        // Audit records the cancellation with restored units summary.
        var audit = credits.GetAuditHistory(created.Id);
        Assert.Contains(audit, e => e.EventType == "Cancellation" && e.Notes.Contains("Stock reintegrado (5 u.)"));

        // Second cancellation attempt fails cleanly without creating duplicate movements.
        Assert.Throws<InvalidOperationException>(() => credits.CancelCredit(created.Id, "Reintento"));
        Assert.Equal(10, inventory.GetTotalStockByProduct(productA.Id));
        Assert.Equal(8, inventory.GetTotalStockByProduct(productB.Id));
    }

    [Fact]
    public void CancelManualCredit_WithPreassembledCombo_RestoresComboUnitsWithoutTouchingComponents()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        var rice = catalog.CreateProduct("Arroz Combo Test", "CMB-RICE-1", "Alimentos", null, 2m, 4m);
        var oil = catalog.CreateProduct("Aceite Combo Test", "CMB-OIL-1", "Alimentos", null, 3m, 6m);
        inventory.RegisterInitialStock(rice.Id, 10);
        inventory.RegisterInitialStock(oil.Id, 10);

        // Assemble 3 combos (consumes 3 rice + 6 oil -> rice=7, oil=4, combo=3).
        var combo = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            "Combo Canasta",
            "CMB-CAN-01",
            "Combos",
            15m,
            3,
            [new MarketComboComponentRequest(rice.Id, 1), new MarketComboComponentRequest(oil.Id, 2)]));

        Assert.Equal(3, inventory.GetTotalStockByProduct(combo.ComboProductId));
        Assert.Equal(7, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(4, inventory.GetTotalStockByProduct(oil.Id));

        var credit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Sofía Morales",
            OriginalAmount: 30m,
            ProductSummary: "Combo Canasta (x2)",
            CustomerDocument: "1022334455",
            Items: [new StoreCreditProductItem(combo.ComboProductId, 2)]));

        Assert.Equal(1, inventory.GetTotalStockByProduct(combo.ComboProductId));
        Assert.Equal(7, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(4, inventory.GetTotalStockByProduct(oil.Id));

        credits.CancelCredit(credit.Id, "Devolución de combo sin abrir");

        // Pre-assembled combo units return to combo stock; component stocks stay untouched.
        Assert.Equal(3, inventory.GetTotalStockByProduct(combo.ComboProductId));
        Assert.Equal(7, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(4, inventory.GetTotalStockByProduct(oil.Id));
    }

    [Fact]
    public void CancelManualCredit_WithoutDeductedItems_CreatesNoStockMovements()
    {
        using var provider = BuildAuthenticatedProvider();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();

        var countBefore = movementRepo.GetAll().Count();
        var credit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Saldo Migrado",
            OriginalAmount: 150m,
            ProductSummary: "Saldo anterior",
            CustomerDocument: "1033445566"));

        credits.CancelCredit(credit.Id, "Registro duplicado");

        Assert.Equal(countBefore, movementRepo.GetAll().Count());
    }

    [Fact]
    public void CancelManualCredit_PreservesRbacAndRestrictionsForPaidCreditsAndActiveDispatches()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();

        users.CreateUser("vendedor_can", "Vendedor", "clave123", UserRole.Seller);
        var product = catalog.CreateProduct("Leche Entera", "LEC-CAN-01", "Lácteos", null, 2m, 5m);
        inventory.RegisterInitialStock(product.Id, 10);

        var manualCredit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Pedro Ruiz",
            OriginalAmount: 15m,
            ProductSummary: "Leche Entera (x3)",
            CustomerDocument: "1044556677",
            Items: [new StoreCreditProductItem(product.Id, 3)]));

        // 1. Seller cannot cancel or trigger stock restore.
        auth.Logout();
        auth.Login("vendedor_can", "clave123");
        Assert.Throws<InvalidOperationException>(() => credits.CancelCredit(manualCredit.Id, "Intento vendedor"));
        Assert.Equal(7, inventory.GetTotalStockByProduct(product.Id));

        // 2. Credit with recorded payment cannot be cancelled directly.
        auth.Logout();
        auth.Login("admin", "admin1234");
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            manualCredit.Id, 5m, PaymentMethodType.Cash, OperationId: "OP-CAN-PAID"));
        Assert.Throws<InvalidOperationException>(() => credits.CancelCredit(manualCredit.Id, "Ya tiene abono"));
        Assert.Equal(7, inventory.GetTotalStockByProduct(product.Id));

        // 3. Credit linked to an active dispatch cannot be cancelled from Cartera.
        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 1055667788", "Cliente Envío", 10_000m);
        var dispatch = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            ProductId: product.Id,
            Quantity: 2,
            RecipientName: "Cliente Envío",
            DestinationAddress: "Calle 10 #20-30",
            PaymentMethod: DispatchPaymentMethod.Prepaid,
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "1055667788"));
        var linkedCredit = Assert.Single(credits.GetAccounts(), a => a.DispatchId == dispatch.Id);

        Assert.Throws<InvalidOperationException>(() => credits.CancelCredit(linkedCredit.Id, "Envío activo"));
        Assert.Equal(5, inventory.GetTotalStockByProduct(product.Id));
    }

    [Fact]
    public void CancelManualCredit_RollsBackAtomicallyWhenStockRestoreFails()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var unitOfWork = provider.GetRequiredService<IUnitOfWork>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        var product = catalog.CreateProduct("Harina Maíz", "HAR-RB-01", "Alimentos", null, 2m, 4m);
        inventory.RegisterInitialStock(product.Id, 10);

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Elena Rollback",
            OriginalAmount: 16m,
            ProductSummary: "Harina Maíz (x4)",
            CustomerDocument: "1066778899",
            Items: [new StoreCreditProductItem(product.Id, 4)]));

        Assert.Equal(6, inventory.GetTotalStockByProduct(product.Id));

        var failingMovements = new FailingOnRestoreMovementRepository(movementRepo);
        var managerWithFailure = new StoreCreditManager(
            creditRepo,
            auth,
            unitOfWork,
            settings,
            productRepository: productRepo,
            movementRepository: failingMovements);

        Assert.Throws<IOException>(() => managerWithFailure.CancelCredit(created.Id, "Fallo simulado"));

        // Full rollback: credit remains Open, link remains un-restored, no Cancellation audit, stock unchanged.
        var reloaded = creditRepo.GetAccountById(created.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(StoreCreditStatus.Open, reloaded!.Status);

        var link = Assert.Single(creditRepo.GetStockMovementLinksByAccountId(created.Id));
        Assert.Null(link.RestoredMovementId);
        Assert.DoesNotContain(credits.GetAuditHistory(created.Id), e => e.EventType == "Cancellation");
        Assert.Equal(6, inventory.GetTotalStockByProduct(product.Id));
    }

    [Fact]
    public void MigrationV23_BackfillsPreV23ManualCreditExits_IdempotentlyAndRestoresOnCancel()
    {
        using var provider = BuildAuthenticatedProvider();
        var sqliteContext = provider.GetRequiredService<SqliteDataContext>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();

        var product = catalog.CreateProduct("Chocolate Mesa", "CHO-V23-01", "Alimentos", null, 3m, 5m);
        inventory.RegisterInitialStock(product.Id, 12);

        var legacyCredit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente PreV23",
            OriginalAmount: 25m,
            ProductSummary: "Chocolate Mesa (x5)",
            CustomerDocument: "1077889900",
            Items: [new StoreCreditProductItem(product.Id, 5)]));

        Assert.Equal(7, inventory.GetTotalStockByProduct(product.Id));

        // Simulate a pre-v23 database that already has the manual credit and its StockMovement exit, without the link table.
        using (var conn = sqliteContext.CreateOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                DROP TABLE StoreCreditStockMovements;
                DELETE FROM SchemaVersions WHERE Version = 23;
                """;
            cmd.ExecuteNonQuery();
        }

        SqliteSchemaMigrator.Migrate(sqliteContext);
        SqliteSchemaMigrator.Migrate(sqliteContext);

        var backfilled = Assert.Single(creditRepo.GetStockMovementLinksByAccountId(legacyCredit.Id));
        Assert.Equal(product.Id, backfilled.ProductId);
        Assert.Equal(5, backfilled.Quantity);
        Assert.Null(backfilled.RestoredMovementId);

        credits.CancelCredit(legacyCredit.Id, "Anulación tras migración v23");
        Assert.Equal(12, inventory.GetTotalStockByProduct(product.Id));
    }

    [Fact]
    public async Task ManualStoreCreditForm_ShowsAllCatalogProductsAndRecalculatesPriceOnEditedQuantity()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        await settings.UpdateSettingsAsync("Bodega COP", "COP", 5);

        // Seed more than 12 catalog products to verify the browse dropdown is no longer truncated at 12.
        var createdProducts = new List<Product>();
        for (var i = 1; i <= 16; i++)
        {
            var prod = catalog.CreateProduct($"Producto Catálogo {i:00}", $"CAT-COP-{i:00}", "General", null, 3000m, 6000m);
            inventory.RegisterInitialStock(prod.Id, 60);
            createdProducts.Add(prod);
        }

        var bonusProduct = catalog.CreateProduct("Aceite Extra 1L", "ACE-COP-99", "Alimentos", null, 5000m, 10000m);
        inventory.RegisterInitialStock(bonusProduct.Id, 20);

        var allProducts = catalog.GetAllProducts().ToList();
        var stockByProductId = inventory.GetProductStockSummary().ToDictionary(s => s.ProductId, s => s.TotalStock);

        var form = new ManualStoreCreditFormViewModel(credits, "COP", allProducts, stockByProductId);

        // 1. Opening browse dropdown shows ALL catalog products without truncation.
        form.ToggleProductDropdown();
        Assert.True(form.IsProductDropdownOpen);
        Assert.Equal(allProducts.Count, form.FilteredProductSuggestions.Count);
        Assert.True(form.FilteredProductSuggestions.Count > 12);

        // 2. Selecting 1 unit sets price to 6.000; editing quantity to (x45) multiplies price to 270.000.
        var firstItem = Assert.Single(form.FilteredProductSuggestions, s => s.ProductId == createdProducts[0].Id);
        form.SelectProductSuggestion(firstItem);
        Assert.Equal($"{firstItem.CompactName} (x1)", form.ProductSummary);
        Assert.Equal("6.000", form.AmountText);

        form.ProductSummary = $"{firstItem.CompactName} (x45)";
        Assert.Equal("270.000", form.AmountText);

        // 3. Adding a second product with quantity sums both totals accurately (270.000 + 30.000 = 300.000).
        var oilItem = Assert.Single(allProducts, p => p.Id == bonusProduct.Id);
        form.ProductSummary = $"{firstItem.CompactName} (x45) + {oilItem.Name} (x3)";
        Assert.Equal("300.000", form.AmountText);

        // 4. Saving persists the true multiplied amount (300.000) and deducts 45 + 3 units.
        form.CustomerName = "Cliente Mayorista";
        form.CustomerDocument = "1088990011";
        form.SaveCommand.Execute(null);

        Assert.NotNull(form.CreatedAccount);
        Assert.Equal(300000m, form.CreatedAccount!.OriginalAmount);
        Assert.Equal(15, inventory.GetTotalStockByProduct(createdProducts[0].Id));
        Assert.Equal(17, inventory.GetTotalStockByProduct(bonusProduct.Id));

        // 5. Explicit manual amount override is respected when editing concept text afterwards.
        var overrideForm = new ManualStoreCreditFormViewModel(credits, "COP", allProducts, stockByProductId);
        overrideForm.SelectProductSuggestion(firstItem);
        overrideForm.AmountText = "350.000";
        overrideForm.ProductSummary = $"{firstItem.CompactName} (x45)";
        Assert.Equal("350.000", overrideForm.AmountText);
    }

    private ServiceProvider BuildAuthenticatedProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Administrador", "admin1234");
        return provider;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class FailingOnRestoreMovementRepository(IStockMovementRepository inner) : IStockMovementRepository
    {
        public StockMovement? GetById(int id) => inner.GetById(id);
        public IEnumerable<StockMovement> GetAll() => inner.GetAll();
        public IEnumerable<StockMovement> GetByProductId(int productId) => inner.GetByProductId(productId);
        public IEnumerable<StockMovement> GetByMovementType(MovementType movementType) => inner.GetByMovementType(movementType);
        public void UpdateCurrencyAmountsRange(IEnumerable<StockMovement> movements) => inner.UpdateCurrencyAmountsRange(movements);

        public void Add(StockMovement movement)
        {
            if (movement.OriginType == MovementOriginType.DispatchRestore)
                throw new IOException("Fallo simulado al persistir movimiento de reintegro.");

            inner.Add(movement);
        }
    }
}
