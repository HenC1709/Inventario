using System.Collections.Concurrent;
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
/// Regression tests for BUG-01 (persisted combo inspection and component editing across restarts)
/// and BUG-02 (component stock validation, no double deduction, rollback, KPI invariance, and concurrency).
/// </summary>
public class MarketComboBugfixesTests : IDisposable
{
    private readonly string _tempDirectory;

    public MarketComboBugfixesTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasComboFixTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void Combo_InspectEditReplaceBeverage_AndPersistAcrossAppRestart()
    {
        int comboId;
        int riceId;
        int waterId;
        int pepsiId;

        using (var provider = BuildAuthenticatedProvider())
        {
            var catalog = provider.GetRequiredService<ICatalogService>();
            var inventory = provider.GetRequiredService<IInventoryService>();
            var auth = provider.GetRequiredService<IAuthService>();
            var users = provider.GetRequiredService<IUserService>();

            var rice = catalog.CreateProduct("Arroz 1kg", "CMB-ARR", "Alimentos", null, 2.00m, 4.00m);
            var water = catalog.CreateProduct("Agua 600ml", "CMB-AGU", "Bebidas", null, 1.00m, 2.00m);
            var pepsi = catalog.CreateProduct("Pepsi 600ml", "CMB-PEP", "Bebidas", null, 1.50m, 3.00m);
            riceId = rice.Id;
            waterId = water.Id;
            pepsiId = pepsi.Id;

            inventory.RegisterInitialStock(rice.Id, 6);
            inventory.RegisterInitialStock(water.Id, 2);
            inventory.RegisterInitialStock(pepsi.Id, 5);

            var created = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
                Name: "Combo Almuerzo",
                Sku: "CMB-ALM-01",
                Category: "Combos",
                SalePrice: 9.00m,
                ComboQuantity: 2,
                Components:
                [
                    new MarketComboComponentRequest(rice.Id, 2),
                    new MarketComboComponentRequest(water.Id, 1)
                ]));
            comboId = created.ComboProductId;

            Assert.Equal(2, inventory.GetTotalStockByProduct(riceId));
            Assert.Equal(0, inventory.GetTotalStockByProduct(waterId));
            Assert.Equal(5, inventory.GetTotalStockByProduct(pepsiId));
            Assert.Equal(2, inventory.GetTotalStockByProduct(comboId));

            // Seller can inspect details in read-only mode but cannot edit.
            users.CreateUser("vendedor1", "Vendedor Uno", "clave123", UserRole.Seller);
            auth.Logout();
            auth.Login("vendedor1", "clave123");

            var sellerDetails = inventory.GetMarketComboDetails(comboId);
            Assert.NotNull(sellerDetails);
            Assert.Equal(2, sellerDetails!.Components.Count);
            Assert.Throws<InvalidOperationException>(() => inventory.UpdateMarketCombo(new UpdateMarketComboRequest(
                comboId, "Intento Vendedor", "CMB-ALM-01", "Combos", 9.00m, 2,
                [new MarketComboComponentRequest(riceId, 2)])));

            // Admin edits combo via InventoryViewModel, replacing Agua with Pepsi while keeping 2 assembled combos.
            auth.Logout();
            auth.Login("admin", "admin1234");

            var openedReadOnly = false;
            var editedViaModal = false;
            var dialog = new ComboDialogStub(form =>
            {
                if (form.IsReadOnly)
                {
                    openedReadOnly = true;
                    Assert.False(form.IsEditable);
                    Assert.False(form.CanSave);
                    Assert.Equal(2, form.Components.Count);
                    return false;
                }

                Assert.True(form.IsEditMode);
                Assert.True(form.IsEditable);
                Assert.Equal("Combo Almuerzo", form.ComboName);
                Assert.Equal("2", form.ComboQuantityText);
                Assert.Equal(2, form.Components.Count);

                var waterLine = Assert.Single(form.Components, c => c.ProductId == waterId);
                form.RemoveComponentCommand.Execute(waterLine);

                form.SelectedProduct = Assert.Single(form.AvailableProducts, p => p.ProductId == pepsiId);
                form.QuantityPerComboText = "1";
                form.AddComponentCommand.Execute(null);

                form.ComboName = "Combo Almuerzo Pepsi";
                form.SalePriceText = "10.50";
                form.SaveCommand.Execute(null);

                editedViaModal = form.UpdatedResult != null;
                return editedViaModal;
            });

            var vm = new InventoryViewModel(
                catalog,
                inventory,
                new InventoryCsvExporter(),
                dialog,
                authService: auth);
            vm.SearchText = "CMB-ALM-01";
            var comboItem = Assert.Single(vm.PagedItems, i => i.ProductId == comboId);
            Assert.True(comboItem.IsMarketCombo);

            vm.ViewComboDetailsByItemCommand.Execute(comboItem);
            Assert.True(openedReadOnly);

            vm.EditProductByItemCommand.Execute(comboItem);
            Assert.True(editedViaModal);
            Assert.False(vm.IsErrorMessage);

            // Water restored (+2 -> 2), Pepsi deducted (-2 -> 3), Rice untouched (2), Combo still 2.
            Assert.Equal(2, inventory.GetTotalStockByProduct(riceId));
            Assert.Equal(2, inventory.GetTotalStockByProduct(waterId));
            Assert.Equal(3, inventory.GetTotalStockByProduct(pepsiId));
            Assert.Equal(2, inventory.GetTotalStockByProduct(comboId));
        }

        // Simulate complete app restart with a fresh ServiceProvider on the same SQLite database.
        SqliteConnection.ClearAllPools();
        using (var restartedProvider = BuildExistingProvider())
        {
            var auth = restartedProvider.GetRequiredService<IAuthService>();
            auth.Login("admin", "admin1234");
            var inventory = restartedProvider.GetRequiredService<IInventoryService>();

            Assert.True(inventory.IsMarketCombo(comboId));
            var persisted = inventory.GetMarketComboDetails(comboId);
            Assert.NotNull(persisted);
            Assert.Equal("Combo Almuerzo Pepsi", persisted!.Name);
            Assert.Equal("CMB-ALM-01", persisted.Sku);
            Assert.Equal(10.50m, persisted.SalePrice);
            Assert.Equal(5.50m, persisted.PurchasePrice); // 2*2.00 + 1*1.50
            Assert.Equal(2, persisted.CurrentComboStock);
            Assert.Equal(2, persisted.Components.Count);
            Assert.Contains(persisted.Components, c => c.ProductId == riceId && c.QuantityPerCombo == 2);
            Assert.Contains(persisted.Components, c => c.ProductId == pepsiId && c.QuantityPerCombo == 1);
            Assert.DoesNotContain(persisted.Components, c => c.ProductId == waterId);
        }
    }

    [Fact]
    public void Combo_RaisingStockWhenComponentIsZeroOrInsufficient_BlocksWithoutChangingStockMovementsOrKpis()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var auth = provider.GetRequiredService<IAuthService>();

        var rice = catalog.CreateProduct("Arroz 1kg", "ZERO-ARR", "Alimentos", null, 2m, 4m);
        var water = catalog.CreateProduct("Agua 600ml", "ZERO-AGU", "Bebidas", null, 1m, 2m);
        inventory.RegisterInitialStock(rice.Id, 5);
        inventory.RegisterInitialStock(water.Id, 1);

        var combo = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            Name: "Combo Agua",
            Sku: "CMB-AGU-01",
            Category: "Combos",
            SalePrice: 7m,
            ComboQuantity: 1,
            Components:
            [
                new MarketComboComponentRequest(rice.Id, 2),
                new MarketComboComponentRequest(water.Id, 1)
            ]));

        // Water is now 0, Rice is 3, Combo is 1.
        Assert.Equal(0, inventory.GetTotalStockByProduct(water.Id));
        Assert.Equal(3, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(1, inventory.GetTotalStockByProduct(combo.ComboProductId));

        var vm = new InventoryViewModel(catalog, inventory, new InventoryCsvExporter(), new ComboDialogStub(_ => false), authService: auth);
        var snapshotMovements = inventory.GetMovements().Count();
        var snapshotValue = vm.EstimatedTotalValue;
        var snapshotLowCount = vm.LowAndOutOfStockCount;

        // 1. Quick increase (+1) from inventory row must be blocked naming Agua.
        var quickEx = Assert.Throws<InvalidOperationException>(() => inventory.AdjustStockQuick(combo.ComboProductId, 1));
        Assert.Contains("Agua 600ml", quickEx.Message);

        // 2. Standard manual entry (+1) must also be blocked naming Agua.
        var entryEx = Assert.Throws<InvalidOperationException>(() => inventory.RegisterEntry(combo.ComboProductId, 1, "Subir a 2 combos"));
        Assert.Contains("Agua 600ml", entryEx.Message);

        // 3. Updating combo target stock from 1 to 2 must be blocked naming Agua.
        var editEx = Assert.Throws<InvalidOperationException>(() => inventory.UpdateMarketCombo(new UpdateMarketComboRequest(
            combo.ComboProductId,
            "Combo Agua",
            "CMB-AGU-01",
            "Combos",
            7m,
            TargetComboStock: 2,
            Components:
            [
                new MarketComboComponentRequest(rice.Id, 2),
                new MarketComboComponentRequest(water.Id, 1)
            ])));
        Assert.Contains("Agua 600ml", editEx.Message);

        // Verify zero side effects on stocks, movements, and KPIs.
        vm.LoadData();
        Assert.Equal(0, inventory.GetTotalStockByProduct(water.Id));
        Assert.Equal(3, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(1, inventory.GetTotalStockByProduct(combo.ComboProductId));
        Assert.Equal(snapshotMovements, inventory.GetMovements().Count());
        Assert.Equal(snapshotValue, vm.EstimatedTotalValue);
        Assert.Equal(snapshotLowCount, vm.LowAndOutOfStockCount);

        // 4. Positive but insufficient component stock: add 1 water (now water=1, rice=3) and request +2 combos (needs 4 rice, 2 water).
        inventory.RegisterEntry(water.Id, 1, "Reposicion parcial");
        var postEntryMovements = inventory.GetMovements().Count();

        var insufficientEx = Assert.Throws<InvalidOperationException>(() => inventory.AdjustStockQuick(combo.ComboProductId, 2));
        Assert.Contains("Stock insuficiente", insufficientEx.Message);
        Assert.Equal(3, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(1, inventory.GetTotalStockByProduct(water.Id));
        Assert.Equal(1, inventory.GetTotalStockByProduct(combo.ComboProductId));
        Assert.Equal(postEntryMovements, inventory.GetMovements().Count());

        // 5. Requesting +1 combo (needs 2 rice <= 3, 1 water <= 1) succeeds atomically.
        inventory.AdjustStockQuick(combo.ComboProductId, 1);
        Assert.Equal(1, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(0, inventory.GetTotalStockByProduct(water.Id));
        Assert.Equal(2, inventory.GetTotalStockByProduct(combo.ComboProductId));
    }

    [Fact]
    public void Combo_ExitsMultipleUnits_DoesNotDoubleDeductComponents_AndBlocksOverExit()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var rice = catalog.CreateProduct("Arroz 1kg", "EXT-ARR", "Alimentos", null, 2m, 4m);
        var oil = catalog.CreateProduct("Aceite 1L", "EXT-ACE", "Alimentos", null, 5m, 8m);
        inventory.RegisterInitialStock(rice.Id, 6);
        inventory.RegisterInitialStock(oil.Id, 3);

        var combo = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            Name: "Combo Hogar",
            Sku: "CMB-HOG-01",
            Category: "Combos",
            SalePrice: 14m,
            ComboQuantity: 3,
            Components:
            [
                new MarketComboComponentRequest(rice.Id, 2),
                new MarketComboComponentRequest(oil.Id, 1)
            ]));

        // Components were deducted once at pre-assembly (both now at 0); 3 combos are physically assembled.
        Assert.Equal(0, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(0, inventory.GetTotalStockByProduct(oil.Id));
        Assert.Equal(3, inventory.GetTotalStockByProduct(combo.ComboProductId));

        // Exceeding assembled quantity (4 > 3) must fail without modifying anything.
        var movBefore = inventory.GetMovements().Count();
        Assert.Throws<InvalidOperationException>(() => inventory.RegisterExit(combo.ComboProductId, 4, "Exceso"));
        Assert.Equal(3, inventory.GetTotalStockByProduct(combo.ComboProductId));
        Assert.Equal(movBefore, inventory.GetMovements().Count());

        // Selling all 3 pre-assembled combos simultaneously succeeds and keeps components at 0 (no negative stock / no double deduction).
        inventory.RegisterMovement(new StockMovementRequest(
            combo.ComboProductId,
            MovementType.Exit,
            3,
            "Venta 3 combos",
            PaymentMethodType.Cash));

        Assert.Equal(0, inventory.GetTotalStockByProduct(combo.ComboProductId));
        Assert.Equal(0, inventory.GetTotalStockByProduct(rice.Id));
        Assert.Equal(0, inventory.GetTotalStockByProduct(oil.Id));

        // Further exit with 0 combos must be blocked.
        Assert.Throws<InvalidOperationException>(() => inventory.RegisterExit(combo.ComboProductId, 1, "Sin stock"));
        Assert.Equal(0, inventory.GetTotalStockByProduct(combo.ComboProductId));
    }

    [Fact]
    public void UpdateMarketCombo_WhenPersistenceFailsMidTransaction_RollsBackAllComponentMovements()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();
        var unitOfWork = new SqliteUnitOfWork(context);
        var productRepo = new SqliteProductRepository(context);
        var supplierRepo = new SqliteSupplierRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var modRepo = new SqliteProductModificationRepository(context);
        var realComboRepo = new SqliteMarketComboRepository(context);
        var failingComboRepo = new FailOnReplaceComboRepository(realComboRepo);

        var catalog = new CatalogManager(productRepo, supplierRepo, movementRepo, modRepo, unitOfWork: unitOfWork);
        var inventory = new InventoryManager(
            movementRepo,
            productRepo,
            supplierRepo,
            modRepo,
            unitOfWork: unitOfWork,
            marketComboRepository: failingComboRepo);

        var water = catalog.CreateProduct("Agua", "RBK-AGU", "Bebidas", null, 1m, 2m);
        var pepsi = catalog.CreateProduct("Pepsi", "RBK-PEP", "Bebidas", null, 1.5m, 3m);
        inventory.RegisterInitialStock(water.Id, 2);
        inventory.RegisterInitialStock(pepsi.Id, 4);

        var created = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            "Combo Rollback",
            "CMB-RBK-01",
            "Combos",
            5m,
            1,
            [new MarketComboComponentRequest(water.Id, 1)]));

        var movementsBefore = movementRepo.GetAll().Count();
        failingComboRepo.FailOnNextReplace = true;

        Assert.Throws<IOException>(() => inventory.UpdateMarketCombo(new UpdateMarketComboRequest(
            created.ComboProductId,
            "Combo Rollback Editado",
            "CMB-RBK-01",
            "Combos",
            6m,
            TargetComboStock: 2,
            Components: [new MarketComboComponentRequest(pepsi.Id, 1)])));

        // Every write (Agua restoration, Pepsi deduction, product update, combo movement) must have rolled back.
        Assert.Equal(1, movementRepo.GetStockSumByProductId(water.Id));
        Assert.Equal(4, movementRepo.GetStockSumByProductId(pepsi.Id));
        Assert.Equal(1, movementRepo.GetStockSumByProductId(created.ComboProductId));
        Assert.Equal("Combo Rollback", productRepo.GetById(created.ComboProductId)!.Name);
        Assert.Equal(movementsBefore, movementRepo.GetAll().Count());
        var persistedRecipe = Assert.Single(realComboRepo.GetByComboProductId(created.ComboProductId));
        Assert.Equal(water.Id, persistedRecipe.ComponentProductId);
    }

    [Fact]
    public async Task Concurrency_ComboExitsAndComponentSales_NeverProduceNegativeStockOrOverAllocation()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var beverage = catalog.CreateProduct("Pepsi Lata", "CONC-PEP", "Bebidas", null, 1m, 2.5m);
        inventory.RegisterInitialStock(beverage.Id, 6);

        var combo = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            Name: "Combo Concurrente",
            Sku: "CMB-CONC-01",
            Category: "Combos",
            SalePrice: 5m,
            ComboQuantity: 2,
            Components: [new MarketComboComponentRequest(beverage.Id, 1)]));

        // State before race: Combo stock = 2, Beverage stock = 4.
        // Race A: 6 concurrent threads try to sell 1 combo each -> exactly 2 must succeed.
        var comboExitSuccesses = 0;
        var comboExitRejections = 0;
        var startGateA = new ManualResetEventSlim(false);
        var exitTasks = Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
        {
            startGateA.Wait();
            try
            {
                inventory.RegisterExit(combo.ComboProductId, 1, "Venta concurrente combo");
                Interlocked.Increment(ref comboExitSuccesses);
            }
            catch (InvalidOperationException)
            {
                Interlocked.Increment(ref comboExitRejections);
            }
        })).ToArray();

        startGateA.Set();
        await Task.WhenAll(exitTasks);

        Assert.Equal(2, comboExitSuccesses);
        Assert.Equal(4, comboExitRejections);
        Assert.Equal(0, inventory.GetTotalStockByProduct(combo.ComboProductId));

        // Race B: Beverage has 4 units left. 4 threads try to assemble +1 combo (needs 1 beverage)
        // while 4 threads concurrently try to sell 1 individual beverage -> total successes must be exactly 4, stock = 0.
        var comboBuilds = 0;
        var individualSales = 0;
        var unexpectedErrors = new ConcurrentBag<Exception>();
        var startGateB = new ManualResetEventSlim(false);

        var raceTasks = new List<Task>();
        for (var i = 0; i < 4; i++)
        {
            raceTasks.Add(Task.Run(() =>
            {
                startGateB.Wait();
                try
                {
                    inventory.AdjustStockQuick(combo.ComboProductId, 1, "Armado concurrente");
                    Interlocked.Increment(ref comboBuilds);
                }
                catch (InvalidOperationException)
                {
                    // Expected rejection once beverage stock is exhausted.
                }
                catch (Exception ex)
                {
                    unexpectedErrors.Add(ex);
                }
            }));

            raceTasks.Add(Task.Run(() =>
            {
                startGateB.Wait();
                try
                {
                    inventory.RegisterExit(beverage.Id, 1, "Venta individual concurrente");
                    Interlocked.Increment(ref individualSales);
                }
                catch (InvalidOperationException)
                {
                    // Expected rejection once beverage stock is exhausted.
                }
                catch (Exception ex)
                {
                    unexpectedErrors.Add(ex);
                }
            }));
        }

        startGateB.Set();
        await Task.WhenAll(raceTasks);

        Assert.Empty(unexpectedErrors);
        Assert.Equal(4, comboBuilds + individualSales);
        Assert.Equal(0, inventory.GetTotalStockByProduct(beverage.Id));
        Assert.Equal(comboBuilds, inventory.GetTotalStockByProduct(combo.ComboProductId));
    }

    private ServiceProvider BuildAuthenticatedProvider()
    {
        var provider = BuildExistingProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Administrador", "admin1234");
        return provider;
    }

    private ServiceProvider BuildExistingProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);
        return provider;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class ComboDialogStub(Func<MarketComboFormViewModel, bool> onShowComboForm) : IDialogService
    {
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowMarketComboForm(MarketComboFormViewModel viewModel) => onShowComboForm(viewModel);
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }

    private sealed class FailOnReplaceComboRepository(IMarketComboRepository inner) : IMarketComboRepository
    {
        public bool FailOnNextReplace { get; set; }

        public IReadOnlyList<MarketComboComponent> GetByComboProductId(int comboProductId) =>
            inner.GetByComboProductId(comboProductId);

        public IReadOnlySet<int> GetAllComboProductIds() => inner.GetAllComboProductIds();

        public bool IsComboProduct(int productId) => inner.IsComboProduct(productId);

        public bool IsComponentOfAnyCombo(int productId) => inner.IsComponentOfAnyCombo(productId);

        public void ReplaceComponents(int comboProductId, IEnumerable<MarketComboComponent> components)
        {
            if (FailOnNextReplace)
            {
                FailOnNextReplace = false;
                throw new IOException("Fallo simulado al persistir componentes del combo.");
            }

            inner.ReplaceComponents(comboProductId, components);
        }
    }
}
