using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using TiendaBodegas.UI;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Integration tests covering N4 (SQLite schema migrations, relational repositories, foreign-key integrity,
/// and transactional JSON-to-SQLite migration with balance reconciliation).
/// </summary>
public class SqlitePersistenceAndMigrationTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary directory for each test execution.
    /// </summary>
    public SqlitePersistenceAndMigrationTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasN4Tests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies that <see cref="SqliteSchemaMigrator"/> creates <c>tiendabodegas.db</c>, tracks the applied versions in
    /// <c>SchemaVersions</c>, and behaves idempotently across repeated invocations.
    /// </summary>
    [Fact]
    public void SchemaMigrator_AppliesAllVersionsIdempotently()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();
        context.InitializeSchema();
        SqliteSchemaMigrator.Migrate(context);

        Assert.True(File.Exists(context.DatabasePath));
        var versions = SqliteSchemaMigrator.GetAppliedVersions(context);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25 }, versions);
    }

    /// <summary>
    /// Verifies CRUD operations, batch price updates, case-insensitive lookups, exact movement timestamps,
    /// settings upsert, and foreign-key <c>ON DELETE RESTRICT</c> constraints across SQLite repositories.
    /// </summary>
    [Fact]
    public void SqliteRepositories_PerformCrudBatchUpdateAndEnforceForeignKeys()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var supplierRepo = new SqliteSupplierRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var settingsRepo = new SqliteSettingsRepository(context);

        var supplier = new Supplier("Distribuidora Andina", "ventas@andina.co", "Alimentos", SupplierStatus.Active);
        supplierRepo.Add(supplier);
        Assert.Equal(1, supplier.Id);
        Assert.Equal("PRV-01", supplier.Code);
        Assert.NotNull(supplierRepo.GetByCode("prv-01"));
        Assert.NotNull(supplierRepo.GetByName("distribuidora andina"));

        supplier.Update("Distribuidora Andina S.A.S.", "soporte@andina.co", "Bebidas", SupplierStatus.UnderReview, "PRV-10");
        supplierRepo.Update(supplier);
        var updatedSupplier = supplierRepo.GetById(supplier.Id);
        Assert.NotNull(updatedSupplier);
        Assert.Equal("PRV-10", updatedSupplier!.Code);
        Assert.Equal(SupplierStatus.UnderReview, updatedSupplier.Status);

        var p1 = new Product("Café Molido 500g", "CAF-500", "Bebidas", supplier.Id, 6.00m, 10.00m, minStock: 5);
        var p2 = new Product("Sal Marina 1kg", "SAL-001", "Alimentos", null, 0.80m, 1.50m, minStock: 3);
        productRepo.Add(p1);
        productRepo.Add(p2);

        Assert.NotNull(productRepo.GetBySku("caf-500"));
        Assert.Single(productRepo.GetBySupplierId(supplier.Id));

        p1.ConvertPrices(4000m, decimalPlaces: 0);
        p2.ConvertPrices(4000m, decimalPlaces: 0);
        productRepo.UpdateRange([p1, p2]);
        Assert.Equal(24000m, productRepo.GetById(p1.Id)!.PurchasePrice);
        Assert.Equal(6000m, productRepo.GetById(p2.Id)!.SalePrice);

        var explicitDate = new DateTime(2026, 11, 20, 14, 30, 15, DateTimeKind.Local);
        var movement = new StockMovement(p1.Id, 25, MovementType.Entry, "Compra lote #1", explicitDate);
        movementRepo.Add(movement);
        var loadedMovement = Assert.Single(movementRepo.GetByProductId(p1.Id));
        Assert.Equal(explicitDate, loadedMovement.Date);
        Assert.Equal(25, loadedMovement.Quantity);

        // Foreign keys must block deleting parents referenced by children (translated from SQLite Error 19).
        var supplierFkEx = Assert.Throws<InvalidOperationException>(() => supplierRepo.Delete(supplier.Id));
        Assert.IsType<SqliteException>(supplierFkEx.InnerException);
        var productFkEx = Assert.Throws<InvalidOperationException>(() => productRepo.Delete(p1.Id));
        Assert.IsType<SqliteException>(productFkEx.InnerException);

        productRepo.Delete(p2.Id);
        Assert.Null(productRepo.GetById(p2.Id));

        var defaultSettings = settingsRepo.Get();
        Assert.Equal("USD", defaultSettings.CurrencyCode);

        var customSettings = new AppSettings("Bodega Central", "COP", 15);
        settingsRepo.Save(customSettings);
        var reloadedSettings = settingsRepo.Get();
        Assert.Equal("Bodega Central", reloadedSettings.BusinessName);
        Assert.Equal("COP", reloadedSettings.CurrencyCode);
        Assert.Equal(15, reloadedSettings.DefaultLowStockThreshold);
    }

    /// <summary>
    /// Verifies transactional JSON-to-SQLite migration (including legacy <c>Precio</c> field, filtered legacy transfers,
    /// settings preservation, stock balance reconciliation, backup file preservation, and idempotency on restart).
    /// </summary>
    [Fact]
    public void JsonToSqliteMigrator_MigratesLegacyJsonTransactionallyAndReconcilesBalances()
    {
        Directory.CreateDirectory(_tempDirectory);

        var suppliersJson = """
        [
          { "Id": 1, "Codigo": "", "Nombre": "Proveedor Uno", "Contacto": "uno@test.com", "CategoriaPrincipal": "Alimentos", "Estado": 0 }
        ]
        """;
        var productsJson = """
        [
          { "Id": 1, "Nombre": "Café Legado", "SKU": "CAF-LEG", "Categoria": "Bebidas", "ProveedorId": 1, "Precio": 12000, "StockMinimo": 5 },
          { "Id": 2, "Nombre": "Arroz Integral", "SKU": "ARR-002", "Categoria": "Alimentos", "ProveedorId": null, "PrecioCompra": 3000, "PrecioVenta": 4500, "StockMinimo": 10 }
        ]
        """;
        var ticketsJson = """
        [
          { "Id": 1, "Fecha": "2026-11-01T09:00:00", "ProductoId": 1, "Cantidad": 30, "Tipo": 0, "Observaciones": "Entrada inicial" },
          { "Id": 2, "Fecha": "2026-11-02T11:30:00", "ProductoId": 1, "Cantidad": 8, "Tipo": 1, "Observaciones": "Venta" },
          { "Id": 3, "Fecha": "2026-11-03T12:00:00", "ProductoId": 1, "Cantidad": 4, "Tipo": 2, "Observaciones": "Traslado legado" },
          { "Id": 4, "Fecha": "2026-11-04T15:00:00", "ProductoId": 2, "Cantidad": 15, "Tipo": 0, "Observaciones": "Compra arroz" }
        ]
        """;
        var settingsJson = """
        {
          "NombreNegocio": "Bodega Migrada",
          "MonedaPrincipal": "COP",
          "UmbralBajoStock": 8
        }
        """;

        File.WriteAllText(Path.Combine(_tempDirectory, "proveedores.json"), suppliersJson);
        File.WriteAllText(Path.Combine(_tempDirectory, "productos.json"), productsJson);
        File.WriteAllText(Path.Combine(_tempDirectory, "tickets.json"), ticketsJson);
        File.WriteAllText(Path.Combine(_tempDirectory, "settings.json"), settingsJson);

        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        using var provider = services.BuildServiceProvider();

        DependencyInjection.InitializeDatabase(provider);

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var settings = provider.GetRequiredService<ISettingsService>().GetSettings();

        var migratedSupplier = Assert.Single(catalog.GetAllSuppliers());
        Assert.Equal("PRV-01", migratedSupplier.Code);

        var products = catalog.GetAllProducts().OrderBy(p => p.Id).ToList();
        Assert.Equal(2, products.Count);
        Assert.Equal(12000m, products[0].SalePrice);
        Assert.Equal(22, inventory.GetTotalStockByProduct(1));
        Assert.Equal(15, inventory.GetTotalStockByProduct(2));
        Assert.Equal(3, inventory.GetMovements().Count());

        Assert.Equal("Bodega Migrada", settings.BusinessName);
        Assert.Equal("COP", settings.CurrencyCode);
        Assert.Equal(8, settings.DefaultLowStockThreshold);

        // JSON backup files remain preserved on disk
        Assert.True(File.Exists(Path.Combine(_tempDirectory, "proveedores.json")));
        Assert.True(File.Exists(Path.Combine(_tempDirectory, "productos.json")));
        Assert.True(File.Exists(Path.Combine(_tempDirectory, "tickets.json")));
        Assert.True(File.Exists(Path.Combine(_tempDirectory, "settings.json")));

        // Subsequent inserts get sequential IDs after migrated max IDs
        var newProduct = catalog.CreateProduct("Té Verde", "TEA-003", "Bebidas", migratedSupplier.Id, 4000m, 7000m, 5);
        Assert.Equal(3, newProduct.Id);

        // Re-running migration when SQLite already has data is a no-op
        var sqliteContext = provider.GetRequiredService<SqliteDataContext>();
        var secondAttempt = JsonToSqliteMigrator.MigrateIfNeeded(_tempDirectory, sqliteContext);
        Assert.False(secondAttempt.Migrated);
    }

    /// <summary>
    /// Verifies that invalid JSON references abort migration atomically with zero partial rows written to SQLite.
    /// </summary>
    [Fact]
    public void JsonToSqliteMigrator_WhenReferenceIsInvalid_RollsBackWithoutPartialData()
    {
        Directory.CreateDirectory(_tempDirectory);

        File.WriteAllText(Path.Combine(_tempDirectory, "proveedores.json"), """
        [
          { "Id": 1, "Codigo": "PRV-01", "Nombre": "Proveedor Uno", "Contacto": "uno@test.com", "CategoriaPrincipal": "Alimentos", "Estado": 0 }
        ]
        """);
        File.WriteAllText(Path.Combine(_tempDirectory, "productos.json"), """
        [
          { "Id": 1, "Nombre": "Arroz 1kg", "SKU": "ARR-001", "Categoria": "Alimentos", "ProveedorId": 1, "PrecioCompra": 2.0, "PrecioVenta": 3.5, "StockMinimo": 5 }
        ]
        """);
        File.WriteAllText(Path.Combine(_tempDirectory, "tickets.json"), """
        [
          { "Id": 1, "Fecha": "2026-11-01T09:00:00", "ProductoId": 999, "Cantidad": 10, "Tipo": 0, "Observaciones": "Referencia rota" }
        ]
        """);

        using var context = new SqliteDataContext(_tempDirectory);
        Assert.Throws<InvalidOperationException>(() =>
            JsonToSqliteMigrator.MigrateIfNeeded(_tempDirectory, context));

        Assert.Empty(new SqliteSupplierRepository(context).GetAll());
        Assert.Empty(new SqliteProductRepository(context).GetAll());
        Assert.Empty(new SqliteStockMovementRepository(context).GetAll());
        Assert.True(File.Exists(Path.Combine(_tempDirectory, "tickets.json")));
    }

    [Fact]
    public async Task SqliteWalMode_SingleInstanceMutex_ConcurrentMigrate_AndPersistedSeedFlag_WorkSafely()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();

        using (var conn = context.CreateOpenConnection())
        {
            using var journalCmd = conn.CreateCommand();
            journalCmd.CommandText = "PRAGMA journal_mode;";
            var journalMode = journalCmd.ExecuteScalar() as string;
            Assert.Equal("wal", journalMode, ignoreCase: true);
        }

        // Single-instance mutex must allow the first holder and reject duplicates on normalized paths.
        using (var primaryMutex = TiendaBodegas.UI.App.AcquireDataDirectoryMutex(_tempDirectory, out var createdPrimary))
        {
            Assert.True(createdPrimary);
            try
            {
                using var duplicateMutex = TiendaBodegas.UI.App.AcquireDataDirectoryMutex(
                    _tempDirectory.ToUpperInvariant() + Path.DirectorySeparatorChar,
                    out var createdDuplicate);
                Assert.False(createdDuplicate);
            }
            finally
            {
                primaryMutex.ReleaseMutex();
            }
        }

        // Concurrent Migrate calls on a fresh database must converge cleanly without race errors.
        var concurrentDir = Path.Combine(_tempDirectory, "concurrent");
        using var concurrentContextA = new SqliteDataContext(concurrentDir);
        using var concurrentContextB = new SqliteDataContext(concurrentDir);
        await Task.WhenAll(
            Task.Run(() => SqliteSchemaMigrator.Migrate(concurrentContextA)),
            Task.Run(() => SqliteSchemaMigrator.Migrate(concurrentContextB)));
        Assert.Contains(19, SqliteSchemaMigrator.GetAppliedVersions(concurrentContextA));

        // Initial seed runs once and never re-seeds after the catalog is intentionally emptied.
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        using (var provider = services.BuildServiceProvider())
        {
            TiendaBodegas.UI.DependencyInjection.InitializeDatabase(provider);
            Assert.NotEmpty(provider.GetRequiredService<IProductRepository>().GetAll());

            // Clear all rows directly to simulate a user emptying the catalog after initial setup.
            using var conn = provider.GetRequiredService<SqliteDataContext>().CreateOpenConnection();
            using var clearCmd = conn.CreateCommand();
            clearCmd.CommandText = "DELETE FROM StockMovements; DELETE FROM Products; DELETE FROM Suppliers;";
            clearCmd.ExecuteNonQuery();
        }

        using (var restartedProvider = services.BuildServiceProvider())
        {
            TiendaBodegas.UI.DependencyInjection.InitializeDatabase(restartedProvider);
            Assert.Empty(restartedProvider.GetRequiredService<IProductRepository>().GetAll());
            Assert.Empty(restartedProvider.GetRequiredService<ISupplierRepository>().GetAll());
        }
    }

    [Fact]
    public void SchemaHardening_PreservesZeroCommissionsFromV9_EnforcesConstraints_AndUsesUserGuidIndex()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        // Apply migrations 1..9 manually to simulate an existing v9 database with explicit 0% commissions.
        using (var raw = context.CreateRawOpenConnection())
        {
            using var verCmd = raw.CreateCommand();
            verCmd.CommandText = "CREATE TABLE SchemaVersions (Version INTEGER PRIMARY KEY, Description TEXT NOT NULL, AppliedAtUtc TEXT NOT NULL);";
            verCmd.ExecuteNonQuery();
        }

        // Initialize full schema in a second folder to copy v1..v9 or test direct v10+ behavior:
        // Build a minimal v9 database state by migrating, rewinding v10..v19 isn't needed if we create v9 schema directly,
        // so test v9->v19 via a dedicated v9 snapshot using SqliteDataContext on a sub-directory.
        var v9Dir = Path.Combine(_tempDirectory, "v9_upgrade");
        Directory.CreateDirectory(v9Dir);
        var v9Context = new SqliteDataContext(v9Dir);
        using (var v9Conn = v9Context.CreateRawOpenConnection())
        {
            using var cmd = v9Conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE SchemaVersions (Version INTEGER PRIMARY KEY, Description TEXT NOT NULL, AppliedAtUtc TEXT NOT NULL);
                INSERT INTO SchemaVersions (Version, Description, AppliedAtUtc) VALUES
                    (1, 'v1', '2026-01-01T00:00:00Z'), (2, 'v2', '2026-01-01T00:00:00Z'), (3, 'v3', '2026-01-01T00:00:00Z'),
                    (4, 'v4', '2026-01-01T00:00:00Z'), (5, 'v5', '2026-01-01T00:00:00Z'), (6, 'v6', '2026-01-01T00:00:00Z'),
                    (7, 'v7', '2026-01-01T00:00:00Z'), (8, 'v8', '2026-01-01T00:00:00Z'), (9, 'v9', '2026-01-01T00:00:00Z');
                CREATE TABLE Suppliers (Id INTEGER PRIMARY KEY AUTOINCREMENT, Code TEXT NOT NULL COLLATE NOCASE UNIQUE, Name TEXT NOT NULL COLLATE NOCASE, Contact TEXT NOT NULL, MainCategory TEXT NOT NULL, Status INTEGER NOT NULL);
                CREATE TABLE Products (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, SKU TEXT NOT NULL COLLATE NOCASE UNIQUE, Category TEXT NOT NULL, SupplierId INTEGER NULL, PurchasePrice TEXT NOT NULL, SalePrice TEXT NOT NULL, MinStock INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE StockMovements (Id INTEGER PRIMARY KEY AUTOINCREMENT, Date TEXT NOT NULL, ProductId INTEGER NOT NULL, Quantity INTEGER NOT NULL, MovementType INTEGER NOT NULL, Notes TEXT NOT NULL DEFAULT '', PerformedByGuid TEXT NOT NULL DEFAULT '', PerformedByName TEXT NOT NULL DEFAULT 'Sistema', PaymentMethod INTEGER NOT NULL DEFAULT 0, PaymentReference TEXT NOT NULL DEFAULT '', CustomerName TEXT NOT NULL DEFAULT '', CommissionPercent TEXT NOT NULL DEFAULT '0', CommissionAmount TEXT NOT NULL DEFAULT '0', NetAmount TEXT NOT NULL DEFAULT '0');
                CREATE TABLE Settings (Id INTEGER PRIMARY KEY, BusinessName TEXT NOT NULL, CurrencyCode TEXT NOT NULL, DefaultLowStockThreshold INTEGER NOT NULL, ThemeMode TEXT NOT NULL DEFAULT 'Light', ShippingBaseFee TEXT NOT NULL DEFAULT '0', ShippingRatePerKm TEXT NOT NULL DEFAULT '0', ShippingRatePerMinute TEXT NOT NULL DEFAULT '0', EnabledPaymentMethods TEXT NOT NULL DEFAULT 'Cash', AddiCommissionPercent TEXT NOT NULL DEFAULT '0', SistecreditoCommissionPercent TEXT NOT NULL DEFAULT '0');
                INSERT INTO Settings (Id, BusinessName, CurrencyCode, DefaultLowStockThreshold, AddiCommissionPercent, SistecreditoCommissionPercent) VALUES (1, 'Tienda Cero', 'COP', 5, '0', '0');
                CREATE TABLE Users (Id INTEGER PRIMARY KEY AUTOINCREMENT, Username TEXT NOT NULL COLLATE NOCASE UNIQUE, DisplayName TEXT NOT NULL, PasswordHash TEXT NOT NULL, Role INTEGER NOT NULL, IsActive INTEGER NOT NULL DEFAULT 1, CreatedAtUtc TEXT NOT NULL, UserGuid TEXT NOT NULL DEFAULT '');
                CREATE TABLE ProductModifications (Id INTEGER PRIMARY KEY AUTOINCREMENT, Date TEXT NOT NULL, ProductId INTEGER NOT NULL, ProductSku TEXT NOT NULL, ProductName TEXT NOT NULL, ActionType TEXT NOT NULL, QuantityDelta INTEGER NOT NULL, PreviousStock INTEGER NOT NULL, NewStock INTEGER NOT NULL, PerformedBy TEXT NOT NULL DEFAULT 'Sistema', Notes TEXT NOT NULL DEFAULT '', PerformedByGuid TEXT NOT NULL DEFAULT '');
                CREATE TABLE Dispatches (Id INTEGER PRIMARY KEY AUTOINCREMENT, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL, MovementId INTEGER NOT NULL, ProductId INTEGER NOT NULL, ProductSku TEXT NOT NULL, ProductName TEXT NOT NULL, Quantity INTEGER NOT NULL, UnitPrice TEXT NOT NULL, SubtotalAmount TEXT NOT NULL, DistanceKm TEXT NOT NULL DEFAULT '0', EstimatedMinutes INTEGER NOT NULL DEFAULT 0, ShippingFee TEXT NOT NULL DEFAULT '0', TotalAmount TEXT NOT NULL, PaymentMethod INTEGER NOT NULL, Status INTEGER NOT NULL, RecipientName TEXT NOT NULL, DestinationAddress TEXT NOT NULL, ReferenceCode TEXT NOT NULL DEFAULT '', Notes TEXT NOT NULL DEFAULT '', CreatedBy TEXT NOT NULL DEFAULT 'Sistema', ReviewedBy TEXT NOT NULL DEFAULT '', ReviewNotes TEXT NOT NULL DEFAULT '', StockRestored INTEGER NOT NULL DEFAULT 0, OriginChannel TEXT NOT NULL DEFAULT '', PaymentPlatform TEXT NOT NULL DEFAULT '', ProofFilePath TEXT NOT NULL DEFAULT '', CourierName TEXT NOT NULL DEFAULT '', ShippingPaidByCustomerOnDelivery INTEGER NOT NULL DEFAULT 0, CreatedByGuid TEXT NOT NULL DEFAULT '', ReviewedByGuid TEXT NOT NULL DEFAULT '', SalePaymentMethod INTEGER NOT NULL DEFAULT 0, CommissionPercent TEXT NOT NULL DEFAULT '0', CommissionAmount TEXT NOT NULL DEFAULT '0');
                CREATE TABLE SecurityKeys (Name TEXT PRIMARY KEY, SecretHex TEXT NOT NULL, CreatedAtUtc TEXT NOT NULL);
                CREATE TABLE StoreCreditAccounts (Id INTEGER PRIMARY KEY AUTOINCREMENT, CustomerName TEXT NOT NULL, CustomerDocument TEXT NOT NULL DEFAULT '', CustomerPhone TEXT NOT NULL DEFAULT '', MovementId INTEGER NULL, DispatchId INTEGER NULL, ProductSummary TEXT NOT NULL DEFAULT '', OriginalAmount TEXT NOT NULL, PaidAmount TEXT NOT NULL DEFAULT '0', Status INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, DueDate TEXT NOT NULL DEFAULT '', UpdatedAt TEXT NOT NULL, Notes TEXT NOT NULL DEFAULT '', CreatedByGuid TEXT NOT NULL DEFAULT '', CreatedByName TEXT NOT NULL DEFAULT 'Sistema');
                CREATE TABLE StoreCreditPayments (Id INTEGER PRIMARY KEY AUTOINCREMENT, StoreCreditAccountId INTEGER NOT NULL, Date TEXT NOT NULL, Amount TEXT NOT NULL, PaymentMethod INTEGER NOT NULL DEFAULT 0, ReferenceCode TEXT NOT NULL DEFAULT '', Notes TEXT NOT NULL DEFAULT '', ReceivedByGuid TEXT NOT NULL DEFAULT '', ReceivedByName TEXT NOT NULL DEFAULT 'Sistema');
                """;
            cmd.ExecuteNonQuery();
        }

        v9Context.InitializeSchema();
        var upgradedSettings = new SqliteSettingsRepository(v9Context).Get();
        Assert.Equal(0m, upgradedSettings.AddiCommissionPercent);
        Assert.Equal(0m, upgradedSettings.SistecreditoCommissionPercent);
        v9Context.Dispose();

        // Enforce FKs, UNIQUE indexes, CHECK constraints, and COLLATE NOCASE UserGuid index on fresh v19 DB.
        context.InitializeSchema();
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var product = new Product("Café", "CAF-1", "Alimentos", null, 5m, 10m, 1);
        productRepo.Add(product);
        var movement = new StockMovement(product.Id, 1, MovementType.Exit, "Venta");
        movementRepo.Add(movement);

        using var conn = context.CreateOpenConnection();

        // Invalid ProductId FK in Dispatches
        Assert.Throws<SqliteException>(() =>
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Dispatches (CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity, UnitPrice, SubtotalAmount, TotalAmount, PaymentMethod, Status, RecipientName, DestinationAddress)
                VALUES ('2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z', @MovementId, 99999, 'X', 'X', 1, '10', '10', '10', 0, 0, 'A', 'B');
                """;
            cmd.Parameters.AddWithValue("@MovementId", movement.Id);
            cmd.ExecuteNonQuery();
        });

        // Negative EstimatedMinutes CHECK in Dispatches
        Assert.Throws<SqliteException>(() =>
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Dispatches (CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity, UnitPrice, SubtotalAmount, EstimatedMinutes, TotalAmount, PaymentMethod, Status, RecipientName, DestinationAddress)
                VALUES ('2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z', @MovementId, @ProductId, 'CAF-1', 'Café', 1, '10', '10', -5, '10', 0, 0, 'A', 'B');
                """;
            cmd.Parameters.AddWithValue("@MovementId", movement.Id);
            cmd.Parameters.AddWithValue("@ProductId", product.Id);
            cmd.ExecuteNonQuery();
        });

        // Insert one valid dispatch and verify UNIQUE(MovementId)
        long dispatchId;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO Dispatches (CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity, UnitPrice, SubtotalAmount, TotalAmount, PaymentMethod, Status, RecipientName, DestinationAddress)
                VALUES ('2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z', @MovementId, @ProductId, 'CAF-1', 'Café', 1, '10', '10', '10', 0, 0, 'A', 'B');
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@MovementId", movement.Id);
            cmd.Parameters.AddWithValue("@ProductId", product.Id);
            dispatchId = (long)cmd.ExecuteScalar()!;
        }

        Assert.Throws<SqliteException>(() =>
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Dispatches (CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity, UnitPrice, SubtotalAmount, TotalAmount, PaymentMethod, Status, RecipientName, DestinationAddress)
                VALUES ('2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z', @MovementId, @ProductId, 'CAF-1', 'Café', 1, '10', '10', '10', 0, 0, 'A', 'B');
                """;
            cmd.Parameters.AddWithValue("@MovementId", movement.Id);
            cmd.Parameters.AddWithValue("@ProductId", product.Id);
            cmd.ExecuteNonQuery();
        });

        // Insert StoreCreditAccount linked to dispatch, verify partial UNIQUE(DispatchId) and CHECK PaymentMethod IN (0..4) on StoreCreditPayments
        long creditId;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO StoreCreditAccounts (CustomerName, DispatchId, OriginalAmount, CreatedAt, UpdatedAt)
                VALUES ('Cliente', @DispatchId, '10', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@DispatchId", dispatchId);
            creditId = (long)cmd.ExecuteScalar()!;
        }

        Assert.Throws<SqliteException>(() =>
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO StoreCreditAccounts (CustomerName, DispatchId, OriginalAmount, CreatedAt, UpdatedAt)
                VALUES ('Cliente 2', @DispatchId, '10', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                """;
            cmd.Parameters.AddWithValue("@DispatchId", dispatchId);
            cmd.ExecuteNonQuery();
        });

        Assert.Throws<SqliteException>(() =>
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO StoreCreditPayments (StoreCreditAccountId, Date, Amount, PaymentMethod)
                VALUES (@CreditId, '2026-01-01T00:00:00Z', '5', 5);
                """;
            cmd.Parameters.AddWithValue("@CreditId", creditId);
            cmd.ExecuteNonQuery();
        });

        // Verify EXPLAIN QUERY PLAN uses IX_Users_UserGuid with COLLATE NOCASE
        using var planCmd = conn.CreateCommand();
        planCmd.CommandText = "EXPLAIN QUERY PLAN SELECT * FROM Users WHERE UserGuid = 'abc' COLLATE NOCASE;";
        using var planReader = planCmd.ExecuteReader();
        var planDetails = new List<string>();
        while (planReader.Read())
            planDetails.Add(planReader.GetString(3));

        Assert.Contains(planDetails, line => line.Contains("IX_Users_UserGuid", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Regression test for AUD-031: upgrading a populated v1 SQLite database incrementally through v19
    /// must reach the latest schema version while preserving all v1 supplier, product, movement, and settings rows.
    /// </summary>
    [Fact]
    public void SqliteSchemaMigrator_UpgradesPopulatedV1DatabaseThroughLatest_PreservingData()
    {
        var context = new SqliteDataContext(_tempDirectory);
        Directory.CreateDirectory(_tempDirectory);

        using (var conn = context.CreateRawOpenConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE SchemaVersions (
                    Version INTEGER PRIMARY KEY,
                    Description TEXT NOT NULL,
                    AppliedAtUtc TEXT NOT NULL
                );
                CREATE TABLE Suppliers (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Code TEXT NOT NULL COLLATE NOCASE UNIQUE,
                    Name TEXT NOT NULL COLLATE NOCASE,
                    Contact TEXT NOT NULL,
                    MainCategory TEXT NOT NULL,
                    Status INTEGER NOT NULL CHECK (Status IN (0, 1))
                );
                CREATE TABLE Products (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    SKU TEXT NOT NULL COLLATE NOCASE UNIQUE,
                    Category TEXT NOT NULL,
                    SupplierId INTEGER NULL,
                    PurchasePrice TEXT NOT NULL,
                    SalePrice TEXT NOT NULL,
                    MinStock INTEGER NOT NULL DEFAULT 0 CHECK (MinStock >= 0),
                    FOREIGN KEY (SupplierId) REFERENCES Suppliers (Id) ON DELETE RESTRICT
                );
                CREATE TABLE StockMovements (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Date TEXT NOT NULL,
                    ProductId INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL CHECK (Quantity > 0),
                    MovementType INTEGER NOT NULL CHECK (MovementType IN (0, 1)),
                    Notes TEXT NOT NULL DEFAULT '',
                    FOREIGN KEY (ProductId) REFERENCES Products (Id) ON DELETE RESTRICT
                );
                CREATE TABLE Settings (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    BusinessName TEXT NOT NULL,
                    CurrencyCode TEXT NOT NULL,
                    DefaultLowStockThreshold INTEGER NOT NULL CHECK (DefaultLowStockThreshold >= 0)
                );

                INSERT INTO SchemaVersions (Version, Description, AppliedAtUtc)
                VALUES (1, 'Initial v1 schema', '2026-01-01T00:00:00Z');
                INSERT INTO Suppliers (Code, Name, Contact, MainCategory, Status)
                VALUES ('PRV-V1', 'Proveedor V1', 'v1@test.local', 'Alimentos', 0);
                INSERT INTO Products (Name, SKU, Category, SupplierId, PurchasePrice, SalePrice, MinStock)
                VALUES ('Arroz V1', 'SKU-V1', 'Alimentos', 1, '12.5', '18.75', 5);
                INSERT INTO StockMovements (Date, ProductId, Quantity, MovementType, Notes)
                VALUES ('2026-01-02T10:00:00Z', 1, 14, 0, 'Carga v1');
                INSERT INTO Settings (Id, BusinessName, CurrencyCode, DefaultLowStockThreshold)
                VALUES (1, 'Bodega V1', 'COP', 8);
                """;
            cmd.ExecuteNonQuery();
        }

        SqliteSchemaMigrator.Migrate(context);

        var appliedVersions = SqliteSchemaMigrator.GetAppliedVersions(context);
        Assert.Equal(Enumerable.Range(1, 25).ToArray(), appliedVersions.ToArray());

        var supplierRepo = new SqliteSupplierRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var settingsRepo = new SqliteSettingsRepository(context);

        var supplier = Assert.Single(supplierRepo.GetAll());
        Assert.Equal("PRV-V1", supplier.Code);
        Assert.Equal("Proveedor V1", supplier.Name);

        var product = Assert.Single(productRepo.GetAll());
        Assert.Equal("SKU-V1", product.SKU);
        Assert.Equal(12.5m, product.PurchasePrice);
        Assert.Equal(18.75m, product.SalePrice);

        var movement = Assert.Single(movementRepo.GetAll());
        Assert.Equal(14, movement.Quantity);
        Assert.Equal("Carga v1", movement.Notes);

        var settings = settingsRepo.Get();
        Assert.Equal("Bodega V1", settings.BusinessName);
        Assert.Equal("COP", settings.CurrencyCode);
        Assert.Equal(8, settings.DefaultLowStockThreshold);
    }

    /// <summary>
    /// Regression test for AUD-033: SqliteUserRepository.MapUser must throw InvalidDataException when a stored
    /// UserGuid is corrupt instead of silently fabricating a new ephemeral GUID on each read, and SQL aggregate
    /// queries on movements, dispatches, and store credits must match exact database counts and sums.
    /// </summary>
    [Fact]
    public void SqliteRepositories_RejectCorruptUserGuid_AndComputeAggregatesViaSql()
    {
        var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();

        var userRepo = new SqliteUserRepository(context);
        var user = new User("corrupto", "Usuario Corrupto", "PBKDF2$1000$aa$bb", UserRole.Seller);
        userRepo.Add(user);

        using (var conn = context.CreateRawOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE Users SET UserGuid = 'not-a-valid-guid' WHERE Id = @Id;";
            cmd.Parameters.AddWithValue("@Id", user.Id);
            cmd.ExecuteNonQuery();
        }

        Assert.Throws<InvalidDataException>(() => userRepo.GetById(user.Id));
        Assert.Throws<InvalidDataException>(() => userRepo.GetByUsername("corrupto"));
        Assert.Throws<InvalidDataException>(() => userRepo.GetAll().ToList());

        // Verify SQLite aggregate queries for movements, dispatches, and store credits.
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var dispatchRepo = new SqliteDispatchRepository(context);
        var creditRepo = new SqliteStoreCreditRepository(context);

        var prodA = new Product("Prod A", "SKU-A", "Cat", null, 5m, 10m);
        var prodB = new Product("Prod B", "SKU-B", "Cat", null, 3m, 6m);
        productRepo.Add(prodA);
        productRepo.Add(prodB);

        var t1 = new DateTime(2026, 11, 1, 9, 0, 0);
        var t2 = new DateTime(2026, 11, 10, 15, 30, 0);
        movementRepo.Add(new StockMovement(prodA.Id, 20, MovementType.Entry, "E1", t1));
        movementRepo.Add(new StockMovement(prodA.Id, 7, MovementType.Exit, "S1", t2));
        movementRepo.Add(new StockMovement(prodB.Id, 5, MovementType.Entry, "E2", t1));

        Assert.Equal(13, movementRepo.GetStockSumByProductId(prodA.Id));
        Assert.Equal(5, movementRepo.GetStockSumByProductId(prodB.Id));
        var sums = movementRepo.GetStockSumsByProduct();
        Assert.Equal(13, sums[prodA.Id]);
        Assert.Equal(5, sums[prodB.Id]);

        var lastDates = movementRepo.GetLastMovementDateByProduct();
        Assert.Equal(t2, lastDates[prodA.Id]);
        Assert.Equal(t1, lastDates[prodB.Id]);

        var pending = new DispatchOrder(
            movementId: 1, productId: prodA.Id, productSku: prodA.SKU, productName: prodA.Name,
            quantity: 1, unitPrice: 10m, distanceKm: 1m, estimatedMinutes: 5, shippingFee: 2m,
            paymentMethod: DispatchPaymentMethod.CashOnDelivery, recipientName: "Ana", destinationAddress: "Calle 1",
            referenceCode: "", notes: "", createdBy: "Sistema");
        var approved = new DispatchOrder(
            movementId: 2, productId: prodA.Id, productSku: prodA.SKU, productName: prodA.Name,
            quantity: 1, unitPrice: 10m, distanceKm: 1m, estimatedMinutes: 5, shippingFee: 2m,
            paymentMethod: DispatchPaymentMethod.CashOnDelivery, recipientName: "Luis", destinationAddress: "Calle 2",
            referenceCode: "", notes: "", createdBy: "Sistema");
        approved.Approve("Admin", "OK");
        dispatchRepo.Add(pending);
        dispatchRepo.Add(approved);
        Assert.Equal(1, dispatchRepo.CountByStatus(DispatchStatus.PendingReview));
        Assert.Equal(1, dispatchRepo.CountByStatus(DispatchStatus.Approved));

        var openCredit = new StoreCreditAccount("Cliente Uno", 100m, "Prod A", customerDocument: "CC 123456");
        var paidCredit = new StoreCreditAccount("Cliente Dos", 50m, "Prod B", customerDocument: "CC 654321");
        paidCredit.ApplyPayment(50m, OverpaymentHandlingMode.Reject);
        creditRepo.AddAccount(openCredit);
        creditRepo.AddAccount(paidCredit);
        Assert.Equal(1, creditRepo.CountAccountsByStatus(StoreCreditStatus.Open));
        Assert.Equal(1, creditRepo.CountAccountsByStatus(StoreCreditStatus.Paid));
    }

    /// <summary>
    /// Regression test for AUD-036 and AUD-037: verifies the partial unique index UX_Users_SingleAdmin blocks
    /// duplicate administrators at the SQLite layer, repository Update() methods fail when 0 rows match, and
    /// StoreCreditAccount.DueDate persists as a timezone-independent yyyy-MM-dd calendar date.
    /// </summary>
    [Fact]
    public void SqliteDatabase_EnforcesSingleAdminIndex_UpdateRowsAffected_AndTimezoneIndependentDueDate()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();

        var userRepo = new SqliteUserRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var supplierRepo = new SqliteSupplierRepository(context);
        var dispatchRepo = new SqliteDispatchRepository(context);
        var creditRepo = new SqliteStoreCreditRepository(context);

        // 1. UX_Users_SingleAdmin blocks a second administrator while allowing multiple sellers.
        userRepo.Add(new User("admin1", "Admin Uno", "PBKDF2$1000$aa$bb", UserRole.Administrator));
        Assert.Throws<InvalidOperationException>(() =>
            userRepo.Add(new User("admin2", "Admin Dos", "PBKDF2$1000$aa$bb", UserRole.Administrator)));
        userRepo.Add(new User("seller1", "Vendedor Uno", "PBKDF2$1000$aa$bb", UserRole.Seller));
        userRepo.Add(new User("seller2", "Vendedor Dos", "PBKDF2$1000$aa$bb", UserRole.Seller));

        // 2. Update() on missing IDs fails loudly instead of silently reporting success.
        var ghostProduct = new Product("Fantasma", "SKU-GHOST", "Cat", null, 1m, 2m);
        ghostProduct.AssignId(9999);
        Assert.Throws<InvalidOperationException>(() => productRepo.Update(ghostProduct));

        var ghostSupplier = new Supplier("Fantasma SA", "a@b.c", "Cat", SupplierStatus.Active, "PRV-999");
        ghostSupplier.AssignId(9999);
        Assert.Throws<InvalidOperationException>(() => supplierRepo.Update(ghostSupplier));

        var ghostDispatch = new DispatchOrder(
            movementId: 1, productId: 1, productSku: "SKU", productName: "Prod",
            quantity: 1, unitPrice: 10m, distanceKm: 0m, estimatedMinutes: 0, shippingFee: 0m,
            paymentMethod: DispatchPaymentMethod.CashOnDelivery, recipientName: "N", destinationAddress: "D",
            referenceCode: "", notes: "", createdBy: "S");
        ghostDispatch.AssignId(9999);
        Assert.Throws<InvalidOperationException>(() => dispatchRepo.Update(ghostDispatch));

        var ghostUser = new User("fantasma", "Fantasma", "PBKDF2$1000$aa$bb", UserRole.Seller);
        ghostUser.AssignId(9999);
        Assert.Throws<InvalidOperationException>(() => userRepo.Update(ghostUser));

        // 3. DueDate persists as yyyy-MM-dd (no timezone offset) and legacy offset rows still hydrate cleanly.
        var credit = new StoreCreditAccount("Cliente Fecha", 100m, "Producto", customerDocument: "CC 999888");
        var expectedDate = credit.DueDate!.Value.Date;
        var expectedIsoDate = expectedDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        creditRepo.AddAccount(credit);

        using (var conn = context.CreateRawOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT DueDate FROM StoreCreditAccounts WHERE Id = @Id;";
            cmd.Parameters.AddWithValue("@Id", credit.Id);
            var stored = Convert.ToString(cmd.ExecuteScalar());
            Assert.Equal(expectedIsoDate, stored);
        }

        var reloaded = creditRepo.GetAccountById(credit.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(expectedDate, reloaded!.DueDate);
        Assert.Equal(DateTimeKind.Unspecified, reloaded.DueDate!.Value.Kind);

        using (var conn = context.CreateRawOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE StoreCreditAccounts SET DueDate = '2026-12-31T00:00:00.0000000-05:00' WHERE Id = @Id;";
            cmd.Parameters.AddWithValue("@Id", credit.Id);
            cmd.ExecuteNonQuery();
        }

        var reloadedLegacy = creditRepo.GetAccountById(credit.Id);
        Assert.Equal(new DateTime(2026, 12, 31), reloadedLegacy!.DueDate);
    }

    /// <summary>
    /// Cleans up the temporary directory after each test.
    /// </summary>
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
