using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using TiendaBodegas.Infrastructure.Services;

namespace StockFlow.TestDbCli;

internal sealed class DeterministicExchangeRateService : IExchangeRateService
{
    private static readonly IReadOnlyDictionary<string, decimal> UsdRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = 1m,
        ["COP"] = 4200m,
        ["EUR"] = 0.92m
    };

    public Task<ExchangeRateQuote> GetExchangeRateAsync(
        string fromCurrency,
        string toCurrency,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var from = (fromCurrency ?? "USD").Trim().ToUpperInvariant();
        var to = (toCurrency ?? "USD").Trim().ToUpperInvariant();
        var rate = string.Equals(from, to, StringComparison.OrdinalIgnoreCase)
            ? 1m
            : UsdRates.GetValueOrDefault(to, 1m) / UsdRates.GetValueOrDefault(from, 1m);

        return Task.FromResult(new ExchangeRateQuote(
            from,
            to,
            rate,
            new DateOnly(2026, 12, 1),
            "deterministic-test-seed",
            IsFallback: false));
    }
}

internal static class TestDataSeeder
{
    public static readonly IReadOnlyList<SeedCredential> FictionalCredentials =
    [
        new SeedCredential("Administrador", "admin_test", "AdminTest123!", "Administrador Demo"),
        new SeedCredential("Vendedor", "vendedor_test", "VendedorTest123!", "Vendedor Demo Uno"),
        new SeedCredential("Vendedor", "cajero_test", "CajeroTest123!", "Cajero Demo Dos")
    ];

    public static SeedResult Seed(string targetDirectory)
    {
        using var context = new SqliteDataContext(targetDirectory);
        context.InitializeSchema();
        context.SetMetadata("InitialSeedCompleted", "1");

        var unitOfWork = new SqliteUnitOfWork(context);
        var supplierRepo = new SqliteSupplierRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);
        var modificationRepo = new SqliteProductModificationRepository(context);
        var comboRepo = new SqliteMarketComboRepository(context);
        var dispatchRepo = new SqliteDispatchRepository(context);
        var creditRepo = new SqliteStoreCreditRepository(context);
        var settingsRepo = new SqliteSettingsRepository(context);
        var userRepo = new SqliteUserRepository(context);
        var signingKeyProvider = new SqliteQrSigningKeyProvider(context);

        var auth = new AuthManager(userRepo, new Pbkdf2PasswordHasher(), targetDirectory, unitOfWork: unitOfWork);
        var settings = new SettingsManager(
            settingsRepo,
            productRepo,
            new DeterministicExchangeRateService(),
            unitOfWork,
            movementRepo,
            dispatchRepo,
            creditRepo,
            auth);

        var catalog = new CatalogManager(
            productRepo,
            supplierRepo,
            movementRepo,
            modificationRepo,
            auth,
            unitOfWork,
            dispatchRepo,
            creditRepo);

        var inventory = new InventoryManager(
            movementRepo,
            productRepo,
            supplierRepo,
            modificationRepo,
            auth,
            settings,
            creditRepo,
            unitOfWork,
            comboRepo);

        var dispatches = new DispatchManager(
            dispatchRepo,
            productRepo,
            movementRepo,
            settings,
            modificationRepo,
            auth,
            creditRepo,
            unitOfWork);

        var credits = new StoreCreditManager(
            creditRepo,
            auth,
            unitOfWork,
            settings,
            dispatchRepo,
            signingKeyProvider,
            productRepo,
            movementRepo);

        // 1. Fictional users (Admin + 2 Sellers)
        auth.RegisterInitialAdministrator("admin_test", "Administrador Demo", "AdminTest123!");
        auth.CreateUser("vendedor_test", "Vendedor Demo Uno", "VendedorTest123!", UserRole.Seller);
        auth.CreateUser("cajero_test", "Cajero Demo Dos", "CajeroTest123!", UserRole.Seller);

        // 2. Deterministic settings
        settings.UpdateSettingsAsync(
            businessName: "StockFlow Demo Lab",
            currencyCode: "USD",
            defaultLowStockThreshold: 10,
            themeMode: "Light",
            shippingBaseFee: 2.50m,
            shippingRatePerKm: 0.50m,
            shippingRatePerMinute: 0.10m,
            enabledPaymentMethods: "Cash,Transfer,Card,Addi,Sistecredito,StoreCredit",
            addiCommissionPercent: 3.50m,
            sistecreditoCommissionPercent: 4.00m,
            creditFeeMode: CreditFeeMode.AddToCustomer).GetAwaiter().GetResult();

        // 3. Fictional suppliers across categories
        var supAlimentos = catalog.CreateSupplier("Distribuidora Norte Demo", "contacto@norte-demo.invalid", "Alimentos", SupplierStatus.Active, "PROV-001");
        var supBebidas = catalog.CreateSupplier("Bebidas Valle Demo", "pedidos@valle-demo.invalid", "Bebidas", SupplierStatus.Active, "PROV-002");
        var supLimpieza = catalog.CreateSupplier("Quimicos Sur Demo", "ventas@sur-demo.invalid", "Limpieza", SupplierStatus.Active, "PROV-003");
        var supHogar = catalog.CreateSupplier("Insumos Hogar Demo", "info@hogar-demo.invalid", "Hogar", SupplierStatus.UnderReview, "PROV-004");

        // 4. Products: diverse categories, standard SKUs & EAN-13 barcodes, out-of-stock, low-stock, healthy stock
        var pCafe = catalog.CreateProduct("Cafe Tostado Demo 500g", "SKU-TST-001", "Alimentos", supAlimentos.Id, 6.00m, 10.00m, minStock: 10);
        var pArroz = catalog.CreateProduct("Arroz Grano Largo Demo 1kg", "7701001000011", "Alimentos", supAlimentos.Id, 2.00m, 3.50m, minStock: 10);
        var pAceite = catalog.CreateProduct("Aceite Vegetal Demo 1L", "7701001000028", "Alimentos", supAlimentos.Id, 4.50m, 7.50m, minStock: 8);
        var pAgua = catalog.CreateProduct("Agua Mineral Pack 6 Demo", "SKU-TST-002", "Bebidas", supBebidas.Id, 3.00m, 5.00m, minStock: 10);
        var pJugo = catalog.CreateProduct("Jugo Naranja Demo 1L", "7701001000035", "Bebidas", supBebidas.Id, 2.20m, 4.00m, minStock: 8);
        var pDetergente = catalog.CreateProduct("Detergente Liquido Demo 2L", "SKU-TST-003", "Limpieza", supLimpieza.Id, 5.00m, 8.50m, minStock: 10);
        var pCloro = catalog.CreateProduct("Desinfectante Cloro Demo 1L", "7701001000042", "Limpieza", supLimpieza.Id, 1.80m, 3.20m, minStock: 10);
        var pServilletas = catalog.CreateProduct("Servilletas Doble Hoja Demo", "SKU-TST-004", "Hogar", supHogar.Id, 1.40m, 2.60m, minStock: 10);
        var pAgotado = catalog.CreateProduct("Harina Integral Agotada Demo", "SKU-TST-005", "Alimentos", supAlimentos.Id, 2.10m, 3.80m, minStock: 6);
        var pStockBajoA = catalog.CreateProduct("Te Verde Caja Demo 20u", "SKU-TST-006", "Bebidas", supBebidas.Id, 2.50m, 4.50m, minStock: 10);
        var pStockBajoB = catalog.CreateProduct("Esponja Multiusos Demo 3u", "7701001000059", "Hogar", supHogar.Id, 1.10m, 2.20m, minStock: 8);

        // 5. Initial stock & restock entries (leave pAgotado at 0, pStockBajoA at 3, pStockBajoB at 4)
        inventory.RegisterInitialStock(pCafe.Id, 40);
        inventory.RegisterInitialStock(pArroz.Id, 60);
        inventory.RegisterInitialStock(pAceite.Id, 35);
        inventory.RegisterInitialStock(pAgua.Id, 50);
        inventory.RegisterInitialStock(pJugo.Id, 30);
        inventory.RegisterInitialStock(pDetergente.Id, 45);
        inventory.RegisterInitialStock(pCloro.Id, 40);
        inventory.RegisterInitialStock(pServilletas.Id, 50);
        inventory.RegisterInitialStock(pStockBajoA.Id, 3);
        inventory.RegisterInitialStock(pStockBajoB.Id, 4);

        inventory.RegisterEntry(pCafe.Id, 10, "Reposicion proveedor demo");
        inventory.AdjustStockQuick(pServilletas.Id, 5, "Conteo ciclico demo");

        // 6. Combos with valid component recipes
        var comboDesayuno = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            "Combo Desayuno Demo",
            "SKU-CMB-001",
            "Combos",
            15.00m,
            5,
            [
                new MarketComboComponentRequest(pCafe.Id, 1),
                new MarketComboComponentRequest(pArroz.Id, 2)
            ]));

        var comboAseo = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            "Combo Aseo Hogar Demo",
            "7701001000998",
            "Combos",
            11.00m,
            4,
            [
                new MarketComboComponentRequest(pDetergente.Id, 1),
                new MarketComboComponentRequest(pCloro.Id, 1)
            ]));

        // 7. Sales exits as Seller (Cash, Transfer, Card, and product-linked StoreCredit)
        auth.Logout();
        auth.Login("vendedor_test", "VendedorTest123!");

        inventory.RegisterMovement(new StockMovementRequest(
            pCafe.Id, MovementType.Exit, 3, "Venta mostrador efectivo demo",
            PaymentMethodType.Cash, "POS-DEMO-001", "Cliente Mostrador Uno"));

        inventory.RegisterMovement(new StockMovementRequest(
            pAgua.Id, MovementType.Exit, 4, "Venta transferencia demo",
            PaymentMethodType.Transfer, "TRF-DEMO-002", "Cliente Mostrador Dos"));

        inventory.RegisterMovement(new StockMovementRequest(
            pJugo.Id, MovementType.Exit, 2, "Venta tarjeta demo",
            PaymentMethodType.Card, "CRD-DEMO-003", "Cliente Mostrador Tres"));

        // Product-linked store credit created automatically from POS exit
        inventory.RegisterMovement(new StockMovementRequest(
            pAceite.Id, MovementType.Exit, 2, "Venta a credito producto demo",
            PaymentMethodType.StoreCredit,
            PaymentReference: "POS-CR-001",
            CustomerName: "Cliente Demo Gamma",
            CustomerDocument: "CC 9000003003",
            CustomerPhone: "555-0103",
            CreditDueDate: DateTime.Today.AddDays(15),
            CreditInstallmentCount: 2,
            CreditInstallmentFrequency: InstallmentFrequency.Biweekly));

        // 8. Dispatches across states (PendingReview, Approved, Dispatched, Stopped)
        var dPending = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            pArroz.Id, 3, "Cliente Envio Pendiente", "Calle Demo 10 #20-30",
            DispatchPaymentMethod.CashOnDelivery, DistanceKm: 3.0m, EstimatedMinutes: 15,
            OriginChannel: "WhatsApp", Notes: "Envio pendiente de revision demo"));

        var dApproved = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            pDetergente.Id, 2, "Cliente Envio Aprobado", "Avenida Demo 45 #12-08",
            DispatchPaymentMethod.Prepaid, DistanceKm: 4.5m, EstimatedMinutes: 20,
            OriginChannel: "Instagram", PaymentPlatform: "Nequi", ReferenceCode: "ENV-DEMO-002"));

        var dDispatched = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            pAgua.Id, 2, "Cliente Envio Despachado", "Carrera Demo 8 #15-40",
            DispatchPaymentMethod.Prepaid, DistanceKm: 2.0m, EstimatedMinutes: 10,
            OriginChannel: "Tienda", PaymentPlatform: "Transferencia", ReferenceCode: "ENV-DEMO-003"));

        var dStopped = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            pCloro.Id, 2, "Cliente Envio Detenido", "Diagonal Demo 3 #9-11",
            DispatchPaymentMethod.Prepaid, DistanceKm: 5.0m, EstimatedMinutes: 25,
            OriginChannel: "WhatsApp", PaymentPlatform: "Transferencia", ReferenceCode: "ENV-DEMO-004"));

        // Switch back to Admin for approvals, dispatches, and credit portfolio operations
        auth.Logout();
        auth.Login("admin_test", "AdminTest123!");

        _ = dPending;
        dispatches.ApproveDispatch(dApproved.Id, "Comprobante verificado demo");
        dispatches.ApproveDispatch(dDispatched.Id, "Aprobado para entrega demo");
        dispatches.MarkDispatched(dDispatched.Id, "Entregado al mensajero demo");
        dispatches.StopDispatch(dStopped.Id, "Comprobante no confirmado (stock reintegrado demo)");

        // 9. Store credits: pending manual, partial payment, settled with credit balance, balance applied to same customer
        credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente Demo Beta",
            OriginalAmount: 30.00m,
            ProductSummary: "Combo Desayuno Demo (x1) + Cafe Tostado Demo 500g (x1) + Agua Mineral Pack 6 Demo (x1)",
            CustomerDocument: "CC 9000002002",
            CustomerPhone: "555-0102",
            DueDate: DateTime.Today.AddDays(20),
            Notes: "Credito manual pendiente demo",
            InstallmentCount: 3,
            InstallmentFrequency: InstallmentFrequency.Monthly,
            Items:
            [
                new StoreCreditProductItem(comboDesayuno.ComboProductId, 1),
                new StoreCreditProductItem(pCafe.Id, 1),
                new StoreCreditProductItem(pAgua.Id, 1)
            ]));

        var cPartial = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente Demo Delta",
            OriginalAmount: 22.00m,
            ProductSummary: "Combo Aseo Hogar Demo (x2)",
            CustomerDocument: "CC 9000004004",
            CustomerPhone: "555-0104",
            DueDate: DateTime.Today.AddDays(10),
            Notes: "Credito con abono parcial demo",
            InstallmentCount: 2,
            InstallmentFrequency: InstallmentFrequency.Biweekly,
            Items: [new StoreCreditProductItem(comboAseo.ComboProductId, 2)]));

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            StoreCreditAccountId: cPartial.Id,
            Amount: 10.00m,
            PaymentMethod: PaymentMethodType.Transfer,
            ReferenceCode: "ABN-DEMO-001",
            Notes: "Primer abono parcial demo",
            OperationId: "SEED-OP-PARTIAL-01"));

        var cSettledWithSurplus = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente Demo Alfa",
            OriginalAmount: 20.00m,
            ProductSummary: "Cafe Tostado Demo 500g (x2)",
            CustomerDocument: "CC 9000001001",
            CustomerPhone: "555-0101",
            DueDate: DateTime.Today.AddDays(15),
            Notes: "Credito liquidado con excedente a saldo a favor demo",
            Items: [new StoreCreditProductItem(pCafe.Id, 2)]));

        var cSecondAlfa = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente Demo Alfa",
            OriginalAmount: 15.00m,
            ProductSummary: "Combo Desayuno Demo (x1)",
            CustomerDocument: "CC 9000001001",
            CustomerPhone: "555-0101",
            DueDate: DateTime.Today.AddDays(30),
            Notes: "Segundo credito mismo cliente para cruce de saldo a favor demo",
            Items: [new StoreCreditProductItem(comboDesayuno.ComboProductId, 1)]));

        // Overpay by $10 -> settles cSettledWithSurplus and stores $10 CustomerCreditBalance
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            StoreCreditAccountId: cSettledWithSurplus.Id,
            Amount: 30.00m,
            PaymentMethod: PaymentMethodType.Cash,
            ReferenceCode: "LIQ-DEMO-001",
            Notes: "Liquidacion con saldo a favor demo",
            OperationId: "SEED-OP-SURPLUS-01",
            OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        // Apply $6 of the $10 credit balance to cSecondAlfa (leaving $4 available balance on cSettledWithSurplus)
        credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
            SourceAccountId: cSettledWithSurplus.Id,
            TargetAccountId: cSecondAlfa.Id,
            Amount: 6.00m,
            Notes: "Aplicacion parcial de saldo a favor demo",
            OperationId: "SEED-OP-APPLY-01"));

        auth.Logout();

        using (var conn = context.CreateOpenConnection())
        {
            TestDbOperations.EnsureIntegrityAndForeignKeys(conn);
            TestDbOperations.CheckpointWal(conn);
        }

        var inspection = TestDbOperations.InspectDatabaseCore(targetDirectory, assumeAvailable: true);
        return new SeedResult(
            DatabasePath: inspection.DatabasePath,
            SchemaVersion: inspection.SchemaVersion ?? 0,
            IntegrityCheck: inspection.IntegrityCheck,
            ForeignKeyViolations: inspection.ForeignKeyViolations,
            Credentials: FictionalCredentials,
            TableCounts: inspection.TableCounts);
    }
}
