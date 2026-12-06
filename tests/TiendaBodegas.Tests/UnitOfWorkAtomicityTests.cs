using System.IO;
using Microsoft.Data.Sqlite;
using Xunit;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.Tests;

/// <summary>
/// Integration tests verifying AUD-002: multi-repository SQLite operations execute atomically
/// inside a shared <see cref="IUnitOfWork"/> transaction and roll back completely on mid-flight failures.
/// </summary>
public sealed class UnitOfWorkAtomicityTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>Initializes an isolated temporary directory for SQLite atomicity tests.</summary>
    public UnitOfWorkAtomicityTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"StockFlowUowTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);
    }

    /// <summary>
    /// Verifies <see cref="StoreCreditManager.RegisterPayment"/> rolls back the inserted payment row
    /// when updating the account fails mid-transaction.
    /// </summary>
    [Fact]
    public void StoreCreditRegisterPayment_WhenUpdateAccountFails_RollsBackPaymentRow()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var uow = new SqliteUnitOfWork(context);
        var realRepo = new SqliteStoreCreditRepository(context);
        var failingRepo = new FaultyStoreCreditRepository(realRepo, failOnUpdateAccount: true);

        var setupManager = new StoreCreditManager(realRepo, unitOfWork: uow);
        var account = setupManager.CreateManualCredit(new CreateStoreCreditRequest("Ana Gómez", 100m, "Factura #1", CustomerDocument: "1020304050"));

        var manager = new StoreCreditManager(failingRepo, unitOfWork: uow);
        Assert.Throws<IOException>(() =>
            manager.RegisterPayment(new RegisterStoreCreditPaymentRequest(account.Id, 40m, PaymentMethodType.Cash)));

        var reloaded = realRepo.GetAccountById(account.Id)!;
        Assert.Equal(0m, reloaded.PaidAmount);
        Assert.Equal(StoreCreditStatus.Open, reloaded.Status);
        Assert.Empty(realRepo.GetPaymentsByAccountId(account.Id));
    }

    /// <summary>
    /// Verifies <see cref="DispatchManager.StopDispatch"/> rolls back dispatch status, <c>StockRestored</c>,
    /// and store credit cancellation when the stock restoration movement fails to persist.
    /// </summary>
    [Fact]
    public void StopDispatch_WhenStockRestorationMovementFails_RollsBackOrderAndCreditCancellation()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var uow = new SqliteUnitOfWork(context);
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var dispatchRepo = new SqliteDispatchRepository(context);
        var creditRepo = new SqliteStoreCreditRepository(context);
        var settingsRepo = new SqliteSettingsRepository(context);
        var modRepo = new SqliteProductModificationRepository(context);
        var settingsService = new SettingsManager(settingsRepo, productRepo, unitOfWork: uow);

        var product = new Product("Café 500g", "SKU-UOW-1", "Alimentos", null, 5m, 10m, 2);
        productRepo.Add(product);
        movementRepo.Add(new StockMovement(product.Id, 20, MovementType.Entry, "Stock inicial"));

        var dispatchManager = new DispatchManager(
            dispatchRepo, productRepo, movementRepo, settingsService, modRepo, authService: null, creditRepo, uow);

        var created = dispatchManager.CreatePendingDispatch(new CreateDispatchRequest(
            ProductId: product.Id,
            Quantity: 3,
            DistanceKm: 2m,
            EstimatedMinutes: 10,
            PaymentMethod: DispatchPaymentMethod.Prepaid,
            RecipientName: "Carlos Ruiz",
            DestinationAddress: "Calle 10 #5-20",
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "1020304050"));

        var faultyMovementRepo = new FaultyStockMovementRepository(movementRepo, failOnAdd: true);
        var failingDispatchManager = new DispatchManager(
            dispatchRepo, productRepo, faultyMovementRepo, settingsService, modRepo, authService: null, creditRepo, uow);

        Assert.Throws<IOException>(() => failingDispatchManager.StopDispatch(created.Id, "Dirección incorrecta"));

        var persistedOrder = dispatchRepo.GetById(created.Id)!;
        var persistedCredit = creditRepo.GetAccountByDispatchId(created.Id)!;
        Assert.Equal(DispatchStatus.PendingReview, persistedOrder.Status);
        Assert.False(persistedOrder.StockRestored);
        Assert.Equal(StoreCreditStatus.Open, persistedCredit.Status);
        Assert.Equal(2, movementRepo.GetByProductId(product.Id).Count());
    }

    /// <summary>
    /// Verifies <see cref="DispatchManager.CreatePendingDispatch"/> rolls back the stock movement and dispatch row
    /// when creating the linked store credit account fails.
    /// </summary>
    [Fact]
    public void CreatePendingDispatch_WhenCreditCreationFails_RollsBackStockAndDispatch()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var uow = new SqliteUnitOfWork(context);
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var dispatchRepo = new SqliteDispatchRepository(context);
        var creditRepo = new SqliteStoreCreditRepository(context);
        var settingsRepo = new SqliteSettingsRepository(context);
        var modRepo = new SqliteProductModificationRepository(context);
        var settingsService = new SettingsManager(settingsRepo, productRepo, unitOfWork: uow);

        var product = new Product("Azúcar 1kg", "SKU-UOW-2", "Alimentos", null, 2m, 5m, 1);
        productRepo.Add(product);
        movementRepo.Add(new StockMovement(product.Id, 10, MovementType.Entry, "Stock inicial"));

        var failingCreditRepo = new FaultyStoreCreditRepository(creditRepo, failOnAddAccount: true);
        var dispatchManager = new DispatchManager(
            dispatchRepo, productRepo, movementRepo, settingsService, modRepo, authService: null, failingCreditRepo, uow);

        Assert.Throws<IOException>(() => dispatchManager.CreatePendingDispatch(new CreateDispatchRequest(
            ProductId: product.Id,
            Quantity: 2,
            DistanceKm: 1m,
            EstimatedMinutes: 5,
            PaymentMethod: DispatchPaymentMethod.Prepaid,
            RecipientName: "Laura Díaz",
            DestinationAddress: "Av. Central 45",
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "1020304050")));

        Assert.Empty(dispatchRepo.GetAll());
        Assert.Single(movementRepo.GetByProductId(product.Id));
        Assert.Empty(modRepo.GetAll());
        Assert.Empty(creditRepo.GetAllAccounts());
    }

    /// <summary>
    /// Verifies <see cref="InventoryManager.RegisterMovement"/> rolls back the stock exit movement
    /// when persisting the store credit account fails.
    /// </summary>
    [Fact]
    public void InventorySaleOnStoreCredit_WhenCreditInsertFails_RollsBackStockExit()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var uow = new SqliteUnitOfWork(context);
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var creditRepo = new SqliteStoreCreditRepository(context);
        var settingsRepo = new SqliteSettingsRepository(context);
        var settingsService = new SettingsManager(settingsRepo, productRepo, unitOfWork: uow);

        var product = new Product("Arroz 1kg", "SKU-UOW-3", "Alimentos", null, 1.5m, 3m, 2);
        productRepo.Add(product);
        movementRepo.Add(new StockMovement(product.Id, 15, MovementType.Entry, "Stock inicial"));

        var failingCreditRepo = new FaultyStoreCreditRepository(creditRepo, failOnAddAccount: true);
        var inventory = new InventoryManager(
            movementRepo, productRepo, settingsService: settingsService, storeCreditRepository: failingCreditRepo, unitOfWork: uow);

        Assert.Throws<IOException>(() => inventory.RegisterMovement(new StockMovementRequest(
            ProductId: product.Id,
            Quantity: 4,
            MovementType: MovementType.Exit,
            Notes: "Venta a crédito",
            PaymentMethod: PaymentMethodType.StoreCredit,
            CustomerName: "Pedro Silva",
            CustomerDocument: "1020304050")));

        Assert.Equal(15, inventory.GetTotalStockByProduct(product.Id));
        Assert.Single(movementRepo.GetByProductId(product.Id));
        Assert.Empty(creditRepo.GetAllAccounts());
    }

    /// <summary>
    /// Verifies <see cref="SettingsManager.UpdateSettingsAsync"/> rolls back converted catalog prices
    /// and does not raise <see cref="SettingsManager.SettingsChanged"/> if saving settings fails.
    /// </summary>
    [Fact]
    public async Task SettingsUpdateCurrency_WhenSaveSettingsFails_RollsBackConvertedProductPrices()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var uow = new SqliteUnitOfWork(context);
        var productRepo = new SqliteProductRepository(context);
        var realSettingsRepo = new SqliteSettingsRepository(context);
        var failingSettingsRepo = new FaultySettingsRepository(realSettingsRepo, failOnSave: true);

        var product = new Product("Aceite 1L", "SKU-UOW-4", "Alimentos", null, 10m, 20m, 2);
        productRepo.Add(product);

        var manager = new SettingsManager(
            failingSettingsRepo,
            productRepo,
            new FixedRateExchangeService(4000m),
            uow);

        var eventFired = false;
        manager.SettingsChanged += _ => eventFired = true;

        await Assert.ThrowsAsync<IOException>(() =>
            manager.UpdateSettingsAsync("Bodega Central", "COP", 10));

        var persistedProduct = productRepo.GetById(product.Id)!;
        var persistedSettings = realSettingsRepo.Get();
        Assert.Equal(10m, persistedProduct.PurchasePrice);
        Assert.Equal(20m, persistedProduct.SalePrice);
        Assert.Equal("USD", persistedSettings.CurrencyCode);
        Assert.False(eventFired);
    }

    /// <summary>
    /// Verifies <see cref="ProductFormViewModel.SaveCommand"/> rolls back product metadata edits
    /// when the paired stock adjustment fails inside the shared transaction.
    /// </summary>
    [Fact]
    public void ProductFormSave_WhenStockAdjustmentFails_RollsBackMetadataChanges()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var uow = new SqliteUnitOfWork(context);
        var productRepo = new SqliteProductRepository(context);
        var supplierRepo = new SqliteSupplierRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var modRepo = new SqliteProductModificationRepository(context);

        var catalog = new CatalogManager(productRepo, supplierRepo, movementRepo, modRepo, unitOfWork: uow);
        var realInventory = new InventoryManager(movementRepo, productRepo, supplierRepo, modRepo, unitOfWork: uow);
        var created = catalog.CreateProduct("Jabón", "SKU-UOW-5", "Limpieza", null, 2m, 4m, 1);
        realInventory.RegisterEntry(created.Id, 10, "Stock inicial");

        var faultyMovementRepo = new FaultyStockMovementRepository(movementRepo, failOnAdd: true);
        var failingInventory = new InventoryManager(faultyMovementRepo, productRepo, supplierRepo, modRepo, unitOfWork: uow);

        var vm = new ProductFormViewModel(catalog, failingInventory, created, unitOfWork: uow)
        {
            Name = "Jabón Editado",
            SalePriceText = "9.50",
            StockText = "15"
        };

        Assert.Throws<IOException>(() => vm.SaveCommand.Execute(null));

        var reloaded = productRepo.GetById(created.Id)!;
        Assert.Equal("Jabón", reloaded.Name);
        Assert.Equal(4m, reloaded.SalePrice);
        Assert.Equal(10, realInventory.GetTotalStockByProduct(created.Id));
    }

    /// <summary>
    /// Verifies concurrent full-balance payments serialize cleanly under <c>BEGIN IMMEDIATE</c>,
    /// allowing exactly one payment to succeed without overpayment.
    /// </summary>
    [Fact]
    public async Task StoreCreditRegisterPayment_ConcurrentFullPayments_AllowsOnlyOneSuccess()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var uow = new SqliteUnitOfWork(context);
        var repo = new SqliteStoreCreditRepository(context);
        var manager = new StoreCreditManager(repo, unitOfWork: uow);

        var account = manager.CreateManualCredit(new CreateStoreCreditRequest("María López", 100m, "Pedido #9", CustomerDocument: "1020304050"));

        var barrier = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            barrier.Wait();
            try
            {
                manager.RegisterPayment(new RegisterStoreCreditPaymentRequest(account.Id, 100m, PaymentMethodType.Cash));
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        })).ToArray();

        barrier.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(1, results.Count(r => !r));

        var reloaded = repo.GetAccountById(account.Id)!;
        Assert.Equal(100m, reloaded.PaidAmount);
        Assert.Equal(0m, reloaded.RemainingBalance);
        Assert.Equal(StoreCreditStatus.Paid, reloaded.Status);
        Assert.Single(repo.GetPaymentsByAccountId(account.Id));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class FaultyStoreCreditRepository : IStoreCreditRepository
    {
        private readonly IStoreCreditRepository _inner;
        private readonly bool _failOnAddAccount;
        private readonly bool _failOnUpdateAccount;

        public FaultyStoreCreditRepository(
            IStoreCreditRepository inner,
            bool failOnAddAccount = false,
            bool failOnUpdateAccount = false)
        {
            _inner = inner;
            _failOnAddAccount = failOnAddAccount;
            _failOnUpdateAccount = failOnUpdateAccount;
        }

        public IEnumerable<StoreCreditAccount> GetAllAccounts() => _inner.GetAllAccounts();
        public StoreCreditAccount? GetAccountById(int id) => _inner.GetAccountById(id);
        public StoreCreditAccount? GetAccountByDispatchId(int dispatchId) => _inner.GetAccountByDispatchId(dispatchId);
        public IEnumerable<StoreCreditPayment> GetPaymentsByAccountId(int accountId) => _inner.GetPaymentsByAccountId(accountId);
        public IEnumerable<StoreCreditPayment> GetAllPayments() => _inner.GetAllPayments();
        public void AddPayment(StoreCreditPayment payment) => _inner.AddPayment(payment);

        public void AddAccount(StoreCreditAccount account)
        {
            if (_failOnAddAccount)
                throw new IOException("Simulated I/O failure during AddAccount.");

            _inner.AddAccount(account);
        }

        public void UpdateAccount(StoreCreditAccount account)
        {
            if (_failOnUpdateAccount)
                throw new IOException("Simulated I/O failure during UpdateAccount.");

            _inner.UpdateAccount(account);
        }
    }

    private sealed class FaultyStockMovementRepository : IStockMovementRepository
    {
        private readonly IStockMovementRepository _inner;
        private readonly bool _failOnAdd;

        public FaultyStockMovementRepository(IStockMovementRepository inner, bool failOnAdd)
        {
            _inner = inner;
            _failOnAdd = failOnAdd;
        }

        public IEnumerable<StockMovement> GetAll() => _inner.GetAll();
        public StockMovement? GetById(int id) => _inner.GetById(id);
        public IEnumerable<StockMovement> GetByProductId(int productId) => _inner.GetByProductId(productId);
        public IEnumerable<StockMovement> GetByMovementType(MovementType movementType) => _inner.GetByMovementType(movementType);

        public void Add(StockMovement movement)
        {
            if (_failOnAdd)
                throw new IOException("Simulated I/O failure during StockMovement.Add.");

            _inner.Add(movement);
        }
    }

    private sealed class FaultySettingsRepository : ISettingsRepository
    {
        private readonly ISettingsRepository _inner;
        private readonly bool _failOnSave;

        public FaultySettingsRepository(ISettingsRepository inner, bool failOnSave)
        {
            _inner = inner;
            _failOnSave = failOnSave;
        }

        public AppSettings Get() => _inner.Get();

        public void Save(AppSettings settings)
        {
            if (_failOnSave)
                throw new IOException("Simulated I/O failure during Settings.Save.");

            _inner.Save(settings);
        }
    }

    private sealed class FixedRateExchangeService : IExchangeRateService
    {
        private readonly decimal _rate;

        public FixedRateExchangeService(decimal rate) => _rate = rate;

        public Task<ExchangeRateQuote> GetExchangeRateAsync(
            string fromCurrency,
            string toCurrency,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExchangeRateQuote(fromCurrency, toCurrency, _rate, DateOnly.FromDateTime(DateTime.UtcNow), "Stub", IsFallback: false));
    }
}
