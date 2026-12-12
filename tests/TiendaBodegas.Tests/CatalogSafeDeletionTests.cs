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
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using TiendaBodegas.Infrastructure.Services;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Verifies safe physical deletion of products with zero movements or a single verified initial stock entry,
/// commercial/operational dependency guards, RBAC, transactional rollback, legacy compatibility, and UI confirmation.
/// </summary>
public class CatalogSafeDeletionTests : IDisposable
{
    private readonly string _tempDirectory;

    public CatalogSafeDeletionTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasSafeDelTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void DeleteProduct_WithZeroMovements_DeletesPhysicallyAndPreservesAudit()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var modRepo = provider.GetRequiredService<IProductModificationRepository>();
        var context = provider.GetRequiredService<SqliteDataContext>();

        var product = catalog.CreateProduct("Borrador Cero", "ZERO-001", "Pruebas", null, 5m, 10m, minStock: 1);

        catalog.DeleteProduct(product.Id);

        Assert.Null(productRepo.GetById(product.Id));
        var mods = modRepo.GetByProductId(product.Id).ToList();
        Assert.Contains(mods, m => m.ActionType == "Creación de producto");
        var deletionAudit = Assert.Single(mods, m => m.ActionType == "Eliminación de producto");
        Assert.Equal("ZERO-001", deletionAudit.ProductSku);
        Assert.Equal("Borrador Cero", deletionAudit.ProductName);
        Assert.Equal(0, deletionAudit.PreviousStock);
        Assert.Equal(0, deletionAudit.NewStock);
        Assert.Equal(0, deletionAudit.QuantityDelta);
        AssertForeignKeyCheckClean(context);
    }

    [Fact]
    public void DeleteProduct_WithInitialStockAndMetadataEdits_DeletesProductAndInitialMovementAndPreservesAudit()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var modRepo = provider.GetRequiredService<IProductModificationRepository>();
        var unitOfWork = provider.GetRequiredService<IUnitOfWork>();
        var context = provider.GetRequiredService<SqliteDataContext>();

        var form = new ProductFormViewModel(catalog, inventory, unitOfWork: unitOfWork);
        form.Name = "Producto Error";
        form.Sku = "ERR-INIT-01";
        form.Category = "Abarrotes";
        form.PurchasePriceText = "12.50";
        form.SalePriceText = "20.00";
        form.MinStockText = "2";
        form.StockText = "12";
        form.SaveCommand.Execute(null);

        var created = Assert.Single(catalog.GetAllProducts(), p => p.SKU == "ERR-INIT-01");
        var initialMovement = Assert.Single(movementRepo.GetByProductId(created.Id));
        Assert.Equal(MovementOriginType.InitialStock, initialMovement.OriginType);
        Assert.Equal(12, initialMovement.Quantity);

        catalog.UpdateProduct(created.Id, "Producto Error Editado", "ERR-INIT-01", "Abarrotes", null, 13m, 22m, minStock: 3);

        catalog.DeleteProduct(created.Id);

        Assert.Null(productRepo.GetById(created.Id));
        Assert.Empty(movementRepo.GetByProductId(created.Id));

        var mods = modRepo.GetByProductId(created.Id).ToList();
        Assert.Contains(mods, m => m.ActionType == "Creación de producto");
        Assert.Contains(mods, m => m.ActionType == "Edición de producto");
        var deletionAudit = Assert.Single(mods, m => m.ActionType == "Eliminación de producto");
        Assert.Equal("ERR-INIT-01", deletionAudit.ProductSku);
        Assert.Equal("Producto Error Editado", deletionAudit.ProductName);
        Assert.Equal(12, deletionAudit.PreviousStock);
        Assert.Equal(0, deletionAudit.NewStock);
        Assert.Equal(-12, deletionAudit.QuantityDelta);
        Assert.Contains("Stock inicial revertido: 12 u.", deletionAudit.Notes);
        AssertForeignKeyCheckClean(context);
    }

    [Fact]
    public void DeleteProduct_WithLegacyStandardInitialStock_AllowsDeletionAndBlocksCommercialMetadata()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();

        var legacyProduct = catalog.CreateProduct("Legado Limpio", "LEG-001", "General", null, 4m, 8m);
        inventory.RegisterEntry(legacyProduct.Id, 7, "Stock inicial");

        catalog.DeleteProduct(legacyProduct.Id);
        Assert.Null(productRepo.GetById(legacyProduct.Id));
        Assert.Empty(movementRepo.GetByProductId(legacyProduct.Id));

        var legacyWithMetadata = catalog.CreateProduct("Legado Con Ref", "LEG-002", "General", null, 4m, 8m);
        movementRepo.Add(new StockMovement(
            legacyWithMetadata.Id,
            7,
            MovementType.Entry,
            "Stock inicial",
            DateTime.Now,
            paymentMethod: PaymentMethodType.Transfer,
            paymentReference: "TRF-99",
            originType: MovementOriginType.Standard));

        var ex = Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(legacyWithMetadata.Id));
        Assert.Contains("movimientos", ex.Message);
        Assert.NotNull(productRepo.GetById(legacyWithMetadata.Id));
    }

    [Fact]
    public void DeleteProduct_WithSaleSecondEntryOrQuickAdjustment_BlocksDeletion()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var soldProduct = catalog.CreateProduct("Con Venta", "BLK-SALE", "General", null, 5m, 10m);
        inventory.RegisterInitialStock(soldProduct.Id, 10);
        inventory.RegisterExit(soldProduct.Id, 2, "Venta mostrador");
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(soldProduct.Id));

        var restockedProduct = catalog.CreateProduct("Con Segunda Entrada", "BLK-ENT", "General", null, 5m, 10m);
        inventory.RegisterInitialStock(restockedProduct.Id, 10);
        inventory.RegisterEntry(restockedProduct.Id, 5, "Compra adicional");
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(restockedProduct.Id));

        var adjustedProduct = catalog.CreateProduct("Con Ajuste Rapido", "BLK-ADJ", "General", null, 5m, 10m);
        inventory.RegisterInitialStock(adjustedProduct.Id, 10);
        inventory.AdjustStockQuick(adjustedProduct.Id, 1, "Conteo fisico");
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(adjustedProduct.Id));

        var quickOnlyProduct = catalog.CreateProduct("Solo Ajuste Rapido", "BLK-QONLY", "General", null, 5m, 10m);
        inventory.AdjustStockQuick(quickOnlyProduct.Id, 3, "Ajuste rapido inicial");
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(quickOnlyProduct.Id));
    }

    [Fact]
    public void DeleteProduct_WithDispatchStoreCreditOrComboParticipation_BlocksDeletion()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var storeCreditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();

        var dispatchedProduct = catalog.CreateProduct("Con Envio", "BLK-DSP", "General", null, 10m, 25m);
        inventory.RegisterInitialStock(dispatchedProduct.Id, 10);
        dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            ProductId: dispatchedProduct.Id,
            Quantity: 1,
            RecipientName: "Cliente Prueba",
            DestinationAddress: "Calle 123",
            PaymentMethod: DispatchPaymentMethod.Prepaid,
            ReferenceCode: "COMP-001"));
        var dispatchEx = Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(dispatchedProduct.Id));
        Assert.Contains("despachos", dispatchEx.Message);

        var creditedProduct = catalog.CreateProduct("Con Credito", "BLK-CRD", "General", null, 10m, 25m);
        inventory.RegisterInitialStock(creditedProduct.Id, 4);
        var creditLinkedMovement = Assert.Single(movementRepo.GetByProductId(creditedProduct.Id));
        storeCreditRepo.AddAccount(new StoreCreditAccount(
            customerName: "Cliente Credito",
            originalAmount: 100m,
            productSummary: "4 x Con Credito",
            movementId: creditLinkedMovement.Id,
            dispatchId: null,
            customerDocument: "CC 1020304050"));
        var creditEx = Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(creditedProduct.Id));
        Assert.Contains("crédito", creditEx.Message);

        var compA = catalog.CreateProduct("Componente A", "CMP-A", "Alimentos", null, 3m, 6m);
        var compB = catalog.CreateProduct("Componente B", "CMP-B", "Alimentos", null, 4m, 8m);
        inventory.RegisterInitialStock(compA.Id, 10);
        inventory.RegisterInitialStock(compB.Id, 10);

        var comboResult = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            Name: "Combo Desayuno",
            Sku: "CMB-001",
            Category: "Combos",
            SalePrice: 12m,
            ComboQuantity: 2,
            Components:
            [
                new MarketComboComponentRequest(compA.Id, 1),
                new MarketComboComponentRequest(compB.Id, 1)
            ]));

        var comboEx = Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(comboResult.ComboProductId));
        Assert.Contains("combos", comboEx.Message);

        var componentEx = Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(compA.Id));
        Assert.Contains("combos", componentEx.Message);
    }

    [Fact]
    public void DeleteProduct_WhenCurrentStockInconsistentWithInitialMovement_BlocksDeletion()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();
        var productRepo = new SqliteProductRepository(context);
        var supplierRepo = new SqliteSupplierRepository(context);
        var realMovementRepo = new SqliteStockMovementRepository(context);
        var driftedMovementRepo = new StockSumOverrideMovementRepository(realMovementRepo, forcedStockSum: 99);
        var catalog = new CatalogManager(productRepo, supplierRepo, driftedMovementRepo);

        var product = catalog.CreateProduct("Stock Inconsistente", "INC-001", "General", null, 5m, 10m);
        realMovementRepo.Add(new StockMovement(
            product.Id,
            10,
            MovementType.Entry,
            "Stock inicial",
            DateTime.Now,
            originType: MovementOriginType.InitialStock));

        var ex = Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(product.Id));
        Assert.Contains("no coincide", ex.Message);
        Assert.NotNull(productRepo.GetById(product.Id));
        Assert.Single(realMovementRepo.GetByProductId(product.Id));
    }

    [Fact]
    public void DeleteProduct_EnforcesRbacPermissions()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var product = catalog.CreateProduct("Producto RBAC", "RBAC-001", "General", null, 5m, 10m);
        inventory.RegisterInitialStock(product.Id, 5);

        users.CreateUser("vendedor1", "Vendedor Uno", "clave123", UserRole.Seller);

        auth.Logout();
        var unauthEx = Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(product.Id));
        Assert.Contains("administrador", unauthEx.Message);

        auth.Login("vendedor1", "clave123");
        var sellerDeleteEx = Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(product.Id));
        Assert.Contains("administrador", sellerDeleteEx.Message);
        var sellerInitEx = Assert.Throws<InvalidOperationException>(() => inventory.RegisterInitialStock(product.Id, 5));
        Assert.Contains("administrador", sellerInitEx.Message);

        auth.Logout();
        auth.Login("admin", "admin1234");
        catalog.DeleteProduct(product.Id);
        Assert.DoesNotContain(catalog.GetAllProducts(), p => p.Id == product.Id);
    }

    [Fact]
    public void DeleteProduct_WhenProductDeletionFailsMidTransaction_RollsBackInitialMovementAtomically()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();
        var unitOfWork = new SqliteUnitOfWork(context);
        var realProductRepo = new SqliteProductRepository(context);
        var failingProductRepo = new ThrowOnDeleteProductRepository(realProductRepo);
        var supplierRepo = new SqliteSupplierRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var modRepo = new SqliteProductModificationRepository(context);
        var dispatchRepo = new SqliteDispatchRepository(context);
        var storeCreditRepo = new SqliteStoreCreditRepository(context);

        var catalog = new CatalogManager(
            failingProductRepo,
            supplierRepo,
            movementRepo,
            modRepo,
            authService: null,
            unitOfWork: unitOfWork,
            dispatchRepository: dispatchRepo,
            storeCreditRepository: storeCreditRepo);
        var inventory = new InventoryManager(movementRepo, realProductRepo, supplierRepo, unitOfWork: unitOfWork);

        var product = catalog.CreateProduct("Rollback Test", "RBK-001", "General", null, 5m, 10m);
        inventory.RegisterInitialStock(product.Id, 15);
        var initialMovement = Assert.Single(movementRepo.GetByProductId(product.Id));

        Assert.Throws<IOException>(() => catalog.DeleteProduct(product.Id));

        Assert.NotNull(realProductRepo.GetById(product.Id));
        var survivedMovement = Assert.Single(movementRepo.GetByProductId(product.Id));
        Assert.Equal(initialMovement.Id, survivedMovement.Id);
        Assert.Equal(15, movementRepo.GetStockSumByProductId(product.Id));
        Assert.DoesNotContain(modRepo.GetByProductId(product.Id), m => m.ActionType == "Eliminación de producto");
    }

    [Fact]
    public void RegisterInitialStock_RejectsWhenProductAlreadyHasMovements()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var product = catalog.CreateProduct("Unico Inicial", "UNQ-001", "General", null, 5m, 10m);
        inventory.RegisterInitialStock(product.Id, 6);

        var ex = Assert.Throws<InvalidOperationException>(() => inventory.RegisterInitialStock(product.Id, 4));
        Assert.Contains("sin movimientos previos", ex.Message);
    }

    [Fact]
    public void InitialStockMovement_DisplayDtoAndEmployeeAudit_ExposeInitialStockLabels()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var auditService = provider.GetRequiredService<IEmployeeAuditService>();

        var product = catalog.CreateProduct("Auditoria Inicial", "AUD-001", "General", null, 8m, 15m);
        inventory.RegisterInitialStock(product.Id, 9);

        var detail = Assert.Single(inventory.GetMovementDetails(), d => d.ProductId == product.Id);
        Assert.Equal(MovementOriginType.InitialStock, detail.OriginType);
        Assert.Equal("Stock inicial", detail.OperationKindLabel);
        Assert.Equal("Stock inicial", detail.PaymentMethodLabel);

        var summary = Assert.Single(auditService.GetEmployeeAuditSummaries(), s => s.UserGuid == auth.CurrentUser!.UserGuid);
        Assert.Equal(1, summary.EntriesCount);
        Assert.Equal(9, summary.EntriesUnits);

        var auditEvent = Assert.Single(
            auditService.GetEmployeeAuditEvents(auth.CurrentUser!.UserGuid),
            e => e.Category == "Entrada" && e.ProductSku == "AUD-001");
        Assert.Equal("Stock inicial", auditEvent.ActionLabel);
        Assert.Equal(9, auditEvent.QuantityDelta);
    }

    [Fact]
    public void InventoryViewModel_DeleteProductByItem_RequiresExplicitConfirmationAndRespectsCancel()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var auth = provider.GetRequiredService<IAuthService>();
        var dialog = new CapturingDialogService { ConfirmResult = false };

        var product = catalog.CreateProduct("Eliminar Desde UI", "UI-DEL-01", "General", null, 5m, 12m);
        inventory.RegisterInitialStock(product.Id, 8);

        var vm = new InventoryViewModel(catalog, inventory, new InventoryCsvExporter(), dialog, authService: auth);
        vm.SearchText = "UI-DEL-01";
        var item = Assert.Single(vm.PagedItems, i => i.ProductId == product.Id);

        vm.DeleteProductByItemCommand.Execute(item);

        Assert.Equal(1, dialog.ConfirmCallCount);
        Assert.Contains("permanentemente", dialog.LastConfirmMessage);
        Assert.Contains("8 u.", dialog.LastConfirmMessage);
        Assert.Contains("auditoría", dialog.LastConfirmMessage);
        Assert.Contains(catalog.GetAllProducts(), p => p.Id == product.Id);

        dialog.ConfirmResult = true;
        vm.DeleteProductByItemCommand.Execute(item);

        Assert.Equal(2, dialog.ConfirmCallCount);
        Assert.False(vm.IsErrorMessage);
        Assert.DoesNotContain(catalog.GetAllProducts(), p => p.Id == product.Id);
    }

    [Fact]
    public void SqliteSchemaMigrator_V21_EnforcesForeignKeysAndSupportsInitialStockOrigin()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();

        var versions = SqliteSchemaMigrator.GetAppliedVersions(context);
        Assert.Contains(21, versions);

        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);

        var product = new Product("FK Guard", "FK-001", "General", null, 5m, 10m);
        productRepo.Add(product);
        movementRepo.Add(new StockMovement(
            product.Id,
            5,
            MovementType.Entry,
            "Stock inicial",
            DateTime.Now,
            originType: MovementOriginType.InitialStock));

        var fkEx = Assert.Throws<InvalidOperationException>(() => productRepo.Delete(product.Id));
        Assert.IsType<SqliteException>(fkEx.InnerException);
        AssertForeignKeyCheckClean(context);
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

    private static void AssertForeignKeyCheckClean(SqliteDataContext context)
    {
        using var lease = context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "PRAGMA foreign_key_check;";
        using var reader = command.ExecuteReader();
        Assert.False(reader.Read(), "PRAGMA foreign_key_check reported foreign key violations.");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class StockSumOverrideMovementRepository : IStockMovementRepository
    {
        private readonly IStockMovementRepository _inner;
        private readonly int _forcedStockSum;

        public StockSumOverrideMovementRepository(IStockMovementRepository inner, int forcedStockSum)
        {
            _inner = inner;
            _forcedStockSum = forcedStockSum;
        }

        public IEnumerable<StockMovement> GetAll() => _inner.GetAll();
        public StockMovement? GetById(int id) => _inner.GetById(id);
        public void Add(StockMovement entity) => _inner.Add(entity);
        public IEnumerable<StockMovement> GetByProductId(int productId) => _inner.GetByProductId(productId);
        public IEnumerable<StockMovement> GetByMovementType(MovementType movementType) => _inner.GetByMovementType(movementType);
        public int GetStockSumByProductId(int productId) => _forcedStockSum;
        public void Delete(int id) => _inner.Delete(id);
    }

    private sealed class ThrowOnDeleteProductRepository : IProductRepository
    {
        private readonly IProductRepository _inner;

        public ThrowOnDeleteProductRepository(IProductRepository inner) => _inner = inner;

        public IEnumerable<Product> GetAll() => _inner.GetAll();
        public Product? GetById(int id) => _inner.GetById(id);
        public void Add(Product entity) => _inner.Add(entity);
        public Product? GetBySku(string sku) => _inner.GetBySku(sku);
        public Product? GetByName(string name) => _inner.GetByName(name);
        public IEnumerable<Product> GetBySupplierId(int supplierId) => _inner.GetBySupplierId(supplierId);
        public void Update(Product product) => _inner.Update(product);
        public void UpdateRange(IEnumerable<Product> products) => _inner.UpdateRange(products);
        public void Delete(int id) => throw new IOException("Fallo simulado al eliminar producto.");
    }

    private sealed class CapturingDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; }
        public int ConfirmCallCount { get; private set; }
        public string LastConfirmMessage { get; private set; } = string.Empty;
        public string LastConfirmTitle { get; private set; } = string.Empty;

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;

        public bool Confirm(string message, string title)
        {
            ConfirmCallCount++;
            LastConfirmMessage = message;
            LastConfirmTitle = title;
            return ConfirmResult;
        }
    }
}
