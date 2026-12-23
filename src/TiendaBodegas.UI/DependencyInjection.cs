using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.Infrastructure.Persistence;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using TiendaBodegas.Infrastructure.Services;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views;

namespace TiendaBodegas.UI;

/// <summary>
/// Configures dependency injection and initial database seeding for the desktop application.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers persistence, domain repositories, application services, ViewModels, and the main window.
    /// </summary>
    public static IServiceCollection AddTiendaBodegasServices(this IServiceCollection services, string? dataDirectory = null)
    {
        QuestPdfExportService.ConfigureLicenseOnce();

        services.AddSingleton(_ => new SqliteDataContext(dataDirectory));
        services.AddSingleton<IUnitOfWork, SqliteUnitOfWork>();
        services.AddSingleton<IAppLogger>(sp =>
            new SerilogAppLogger(AppDataPaths.GetLogsDirectory(sp.GetRequiredService<SqliteDataContext>().DataDirectory)));
        services.AddSingleton<IDatabaseBackupService, SqliteBackupService>();
        services.AddSingleton<IProofStorageService>(sp =>
            new LocalProofStorageService(sp.GetRequiredService<SqliteDataContext>().DataDirectory));

        services.AddSingleton<ISupplierRepository, SqliteSupplierRepository>();
        services.AddSingleton<IProductRepository, SqliteProductRepository>();
        services.AddSingleton<IStockMovementRepository, SqliteStockMovementRepository>();
        services.AddSingleton<IProductModificationRepository, SqliteProductModificationRepository>();
        services.AddSingleton<IMarketComboRepository, SqliteMarketComboRepository>();
        services.AddSingleton<IDispatchRepository, SqliteDispatchRepository>();
        services.AddSingleton<IStoreCreditRepository, SqliteStoreCreditRepository>();
        services.AddSingleton<ICustomerCreditRepository, SqliteCustomerCreditRepository>();
        services.AddSingleton<ICashClosureRepository, SqliteCashClosureRepository>();
        services.AddSingleton<ISettingsRepository, SqliteSettingsRepository>();
        services.AddSingleton<IExchangeRateService, DailyExchangeRateService>();
        services.AddSingleton<IInventoryService, InventoryManager>();
        services.AddSingleton<IDispatchService, DispatchManager>();
        services.AddSingleton<ICustomerCreditService, CustomerCreditManager>();
        services.AddSingleton<IStoreCreditService, StoreCreditManager>();
        services.AddSingleton<ICashClosureService, CashClosureManager>();
        services.AddSingleton<IEmployeeAuditService, EmployeeAuditManager>();
        services.AddSingleton<ICatalogService, CatalogManager>();
        services.AddSingleton<ISettingsService, SettingsManager>();
        services.AddSingleton<IUserRepository, SqliteUserRepository>();
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton(sp => new AuthManager(
            sp.GetRequiredService<IUserRepository>(),
            sp.GetRequiredService<IPasswordHasher>(),
            sp.GetRequiredService<SqliteDataContext>().DataDirectory,
            unitOfWork: sp.GetRequiredService<IUnitOfWork>()));
        services.AddSingleton<IAuthService>(sp => sp.GetRequiredService<AuthManager>());
        services.AddSingleton<IUserService>(sp => sp.GetRequiredService<AuthManager>());
        services.AddSingleton<ThemeService>();
        services.AddSingleton<IThemeService>(sp => sp.GetRequiredService<ThemeService>());
        services.AddSingleton<IToastService, ToastService>();
        services.AddSingleton<IInventoryExportService, InventoryCsvExporter>();
        services.AddSingleton<IExcelExportService, ClosedXmlExcelExportService>();
        services.AddSingleton<IPdfExportService, QuestPdfExportService>();
        services.AddSingleton<IQrSigningKeyProvider, SqliteQrSigningKeyProvider>();
        services.AddSingleton<IQrCodeService, QrCoderService>();
        services.AddSingleton<IBarcodeService, ZXingBarcodeService>();
        services.AddSingleton<IBarcodeDecoder, ZXingBarcodeDecoder>();
        services.AddSingleton<IBarcodeScannerService, BarcodeScannerManager>();
        services.AddSingleton<IBarcodeImageReader, WpfBarcodeImageReader>();
        services.AddSingleton<IQrDecoder, ZXingQrDecoder>();
        services.AddSingleton<IQrScannerService, QrScannerManager>();
        services.AddSingleton<IQrImageReader, WpfQrImageReader>();
        services.AddSingleton<IPrinterService, WpfPrinterService>();
        services.AddSingleton<IDialogService, DialogService>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<InventoryViewModel>();
        services.AddSingleton<SuppliersViewModel>();
        services.AddSingleton<MovementsViewModel>();
        services.AddSingleton<DispatchesViewModel>();
        services.AddSingleton<StoreCreditsViewModel>();
        services.AddSingleton<AuditViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<UserManagementViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<LoginViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<MainWindow>();
        services.AddTransient<LoginWindow>();

        return services;
    }

    /// <summary>
    /// Initializes the SQLite schema, migrates legacy JSON data if present, and seeds sample records when empty.
    /// </summary>
    public static void InitializeDatabase(IServiceProvider serviceProvider)
    {
        var sqliteContext = serviceProvider.GetRequiredService<SqliteDataContext>();
        sqliteContext.InitializeSchema();

        JsonToSqliteMigrator.MigrateIfNeeded(sqliteContext.DataDirectory, sqliteContext);

        var supplierRepository = serviceProvider.GetRequiredService<ISupplierRepository>();
        var productRepository = serviceProvider.GetRequiredService<IProductRepository>();
        var unitOfWork = serviceProvider.GetRequiredService<IUnitOfWork>();

        unitOfWork.ExecuteInTransaction(() =>
        {
            if (string.Equals(sqliteContext.GetMetadata("InitialSeedCompleted"), "1", StringComparison.Ordinal))
                return;

            if (supplierRepository.GetAll().Any() || productRepository.GetAll().Any())
            {
                sqliteContext.SetMetadata("InitialSeedCompleted", "1");
                return;
            }

            var inventoryService = serviceProvider.GetRequiredService<IInventoryService>();

            var north = new Supplier("Distribuidora del Norte S.A.", "contacto@distnorte.com", "Alimentos", SupplierStatus.Active);
            var chemicals = new Supplier("Químicos y Limpieza Global", "ventas@qlglobal.com", "Limpieza", SupplierStatus.Active);
            var home = new Supplier("Insumos Hogar y Papel", "pedidos@insumoshogar.com", "Hogar", SupplierStatus.UnderReview);
            var beverages = new Supplier("Bebidas Andinas S.A.", "comercial@bebidasandinas.com", "Bebidas", SupplierStatus.Active);

            supplierRepository.Add(north);
            supplierRepository.Add(chemicals);
            supplierRepository.Add(home);
            supplierRepository.Add(beverages);

            var coffee = new Product("Café Espresso Molido 1kg", "SKU-10482", "Alimentos", north.Id, 8.50m, 12.00m, minStock: 10);
            var oliveOil = new Product("Aceite de Oliva Extra Virgen", "SKU-20948", "Alimentos", north.Id, 12.00m, 18.50m, minStock: 10);
            var detergent = new Product("Detergente Líquido 3L", "SKU-50291", "Limpieza", chemicals.Id, 5.20m, 8.90m, minStock: 10);
            var napkins = new Product("Paquete de Servilletas 400", "SKU-40281", "Hogar", home.Id, 1.50m, 2.80m, minStock: 10);
            var oatmeal = new Product("Cereal de Avena Orgánica", "SKU-30912", "Alimentos", north.Id, 3.10m, 5.00m, minStock: 10);
            var disinfectant = new Product("Desinfectante Multiusos 2L", "SKU-61820", "Limpieza", chemicals.Id, 2.40m, 4.50m, minStock: 10);
            var water = new Product("Agua Mineral con Gas (Pack 12)", "SKU-77412", "Bebidas", beverages.Id, 6.00m, 9.50m, minStock: 10);
            var toiletPaper = new Product("Papel Higiénico Doble Hoja 12u", "SKU-88201", "Hogar", home.Id, 4.80m, 7.20m, minStock: 10);
            var greenTea = new Product("Té Verde en Hebras 250g", "SKU-90311", "Bebidas", beverages.Id, 4.10m, 6.90m, minStock: 10);
            var rice = new Product("Arroz Integral Grano Largo 1kg", "SKU-11294", "Alimentos", north.Id, 1.80m, 3.10m, minStock: 10);
            var sponges = new Product("Esponjas Doble Fibra (Pack 6)", "SKU-55019", "Limpieza", chemicals.Id, 1.20m, 2.50m, minStock: 10);
            var bioBags = new Product("Bolsas Biodegradables 50L", "SKU-44102", "Hogar", home.Id, 2.90m, 4.90m, minStock: 10);

            productRepository.Add(coffee);
            productRepository.Add(oliveOil);
            productRepository.Add(detergent);
            productRepository.Add(napkins);
            productRepository.Add(oatmeal);
            productRepository.Add(disinfectant);
            productRepository.Add(water);
            productRepository.Add(toiletPaper);
            productRepository.Add(greenTea);
            productRepository.Add(rice);
            productRepository.Add(sponges);
            productRepository.Add(bioBags);

            inventoryService.RegisterEntry(coffee.Id, 50, "Stock inicial");
            inventoryService.RegisterEntry(oliveOil.Id, 11, "Stock inicial");
            inventoryService.RegisterEntry(napkins.Id, 132, "Stock inicial");
            inventoryService.RegisterEntry(oatmeal.Id, 67, "Stock inicial");
            inventoryService.RegisterEntry(disinfectant.Id, 9, "Stock inicial");
            inventoryService.RegisterEntry(water.Id, 34, "Stock inicial");
            inventoryService.RegisterEntry(toiletPaper.Id, 52, "Stock inicial");
            inventoryService.RegisterEntry(greenTea.Id, 5, "Stock inicial");
            inventoryService.RegisterEntry(rice.Id, 88, "Stock inicial");
            inventoryService.RegisterEntry(bioBags.Id, 41, "Stock inicial");

            inventoryService.RegisterExit(oliveOil.Id, 3, "Orden #V-2039 — Salida de Stock");
            inventoryService.RegisterExit(napkins.Id, 12, "Orden #V-2040 — Salida de Stock");
            inventoryService.RegisterExit(coffee.Id, 5, "Orden #V-2041 — Salida de Stock");

            // Additional demo products. Keep all seed writes in the existing transaction.
            var additionalProducts = new (Product Product, int Quantity)[]
            {
                (new Product("Arroz Blanco 1kg", "SKU-70001", "Alimentos", north.Id, 1.74m, 2.19m, minStock: 10), 0),
                (new Product("Harina de Maíz 1kg", "SKU-70002", "Alimentos", north.Id, 3.41m, 4.60m, minStock: 10), 3),
                (new Product("Harina de Trigo 1kg", "SKU-70003", "Alimentos", north.Id, 2.02m, 3.12m, minStock: 10), 7),
                (new Product("Pasta Espagueti 500g", "SKU-70004", "Alimentos", north.Id, 6.18m, 7.94m, minStock: 10), 10),
                (new Product("Pasta Tornillos 500g", "SKU-70005", "Alimentos", north.Id, 4.92m, 6.21m, minStock: 10), 11),
                (new Product("Azúcar Blanca 1kg", "SKU-70006", "Alimentos", north.Id, 1.55m, 2.07m, minStock: 10), 24),
                (new Product("Sal Refinada 500g", "SKU-70007", "Alimentos", north.Id, 5.77m, 8.60m, minStock: 10), 45),
                (new Product("Aceite Vegetal 1L", "SKU-70008", "Alimentos", north.Id, 6.34m, 8.43m, minStock: 10), 60),
                (new Product("Atún en Agua 170g", "SKU-70009", "Alimentos", north.Id, 6.18m, 8.76m, minStock: 10), 85),
                (new Product("Sardinas en Tomate 155g", "SKU-70010", "Alimentos", north.Id, 5.19m, 7.71m, minStock: 10), 120),
                (new Product("Lentejas 500g", "SKU-70011", "Alimentos", north.Id, 0.66m, 1.03m, minStock: 10), 150),
                (new Product("Frijoles Negros 500g", "SKU-70012", "Alimentos", north.Id, 2.23m, 3.41m, minStock: 10), 0),
                (new Product("Garbanzos 500g", "SKU-70013", "Alimentos", north.Id, 4.08m, 5.55m, minStock: 10), 3),
                (new Product("Leche Entera 1L", "SKU-70014", "Alimentos", north.Id, 2.80m, 4.57m, minStock: 10), 7),
                (new Product("Leche en Polvo 400g", "SKU-70015", "Alimentos", north.Id, 4.04m, 5.22m, minStock: 10), 10),
                (new Product("Huevos Bandeja 30u", "SKU-70016", "Alimentos", north.Id, 4.49m, 5.79m, minStock: 10), 11),
                (new Product("Mantequilla 250g", "SKU-70017", "Alimentos", north.Id, 4.12m, 6.14m, minStock: 10), 24),
                (new Product("Queso Blanco 500g", "SKU-70018", "Alimentos", north.Id, 1.04m, 1.60m, minStock: 10), 45),
                (new Product("Yogur Natural 1L", "SKU-70019", "Alimentos", north.Id, 6.09m, 7.92m, minStock: 10), 60),
                (new Product("Pan de Molde 500g", "SKU-70020", "Alimentos", north.Id, 4.47m, 5.73m, minStock: 10), 85),
                (new Product("Galletas de Soda 200g", "SKU-70021", "Alimentos", north.Id, 3.60m, 5.69m, minStock: 10), 120),
                (new Product("Galletas de Chocolate 150g", "SKU-70022", "Alimentos", north.Id, 4.30m, 6.37m, minStock: 10), 150),
                (new Product("Chocolate de Mesa 250g", "SKU-70023", "Alimentos", north.Id, 1.31m, 1.66m, minStock: 10), 44),
                (new Product("Café Molido 500g", "SKU-70024", "Alimentos", north.Id, 3.56m, 5.85m, minStock: 10), 124),
                (new Product("Mayonesa 400g", "SKU-70025", "Alimentos", north.Id, 2.98m, 4.76m, minStock: 10), 63),
                (new Product("Salsa de Tomate 400g", "SKU-70026", "Alimentos", north.Id, 3.44m, 4.92m, minStock: 10), 121),
                (new Product("Mostaza 200g", "SKU-70027", "Alimentos", north.Id, 4.33m, 5.69m, minStock: 10), 60),
                (new Product("Avena en Hojuelas 500g", "SKU-70028", "Alimentos", north.Id, 2.74m, 4.16m, minStock: 10), 104),
                (new Product("Cereal de Maíz 300g", "SKU-70029", "Alimentos", north.Id, 1.33m, 1.99m, minStock: 10), 36),
                (new Product("Mermelada de Fresa 250g", "SKU-70030", "Alimentos", north.Id, 6.06m, 9.34m, minStock: 10), 35),
                (new Product("Miel 350g", "SKU-70031", "Alimentos", north.Id, 5.33m, 7.47m, minStock: 10), 133),
                (new Product("Maíz Dulce 300g", "SKU-70032", "Alimentos", north.Id, 6.30m, 8.43m, minStock: 10), 56),
                (new Product("Arvejas en Lata 300g", "SKU-70033", "Alimentos", north.Id, 1.17m, 1.57m, minStock: 10), 19),
                (new Product("Puré de Tomate 200g", "SKU-70034", "Alimentos", north.Id, 3.83m, 5.40m, minStock: 10), 23),
                (new Product("Gelatina de Fresa 100g", "SKU-70035", "Alimentos", north.Id, 2.76m, 4.46m, minStock: 10), 87),
                (new Product("Papas Fritas 150g", "SKU-70036", "Alimentos", north.Id, 3.82m, 5.10m, minStock: 10), 78),
                (new Product("Agua Mineral 600ml", "SKU-70037", "Bebidas", beverages.Id, 4.65m, 7.46m, minStock: 10), 97),
                (new Product("Agua Mineral 5L", "SKU-70038", "Bebidas", beverages.Id, 5.29m, 6.91m, minStock: 10), 32),
                (new Product("Gaseosa Cola 2L", "SKU-70039", "Bebidas", beverages.Id, 3.12m, 4.83m, minStock: 10), 83),
                (new Product("Gaseosa Naranja 1.5L", "SKU-70040", "Bebidas", beverages.Id, 3.29m, 5.10m, minStock: 10), 69),
                (new Product("Gaseosa Limón 1.5L", "SKU-70041", "Bebidas", beverages.Id, 4.68m, 6.53m, minStock: 10), 32),
                (new Product("Jugo de Mango 1L", "SKU-70042", "Bebidas", beverages.Id, 5.81m, 8.41m, minStock: 10), 111),
                (new Product("Jugo de Naranja 1L", "SKU-70043", "Bebidas", beverages.Id, 1.08m, 1.72m, minStock: 10), 34),
                (new Product("Jugo de Manzana 250ml", "SKU-70044", "Bebidas", beverages.Id, 2.23m, 3.49m, minStock: 10), 69),
                (new Product("Bebida Energética 250ml", "SKU-70045", "Bebidas", beverages.Id, 1.25m, 1.75m, minStock: 10), 91),
                (new Product("Bebida Isotónica 500ml", "SKU-70046", "Bebidas", beverages.Id, 5.39m, 7.88m, minStock: 10), 139),
                (new Product("Té Frío Limón 500ml", "SKU-70047", "Bebidas", beverages.Id, 6.26m, 9.98m, minStock: 10), 16),
                (new Product("Té Negro 25 Sobres", "SKU-70048", "Bebidas", beverages.Id, 1.77m, 2.70m, minStock: 10), 83),
                (new Product("Agua de Coco 330ml", "SKU-70049", "Bebidas", beverages.Id, 3.33m, 5.19m, minStock: 10), 58),
                (new Product("Malta 330ml", "SKU-70050", "Bebidas", beverages.Id, 1.74m, 2.38m, minStock: 10), 35),
                (new Product("Bebida de Avena 1L", "SKU-70051", "Bebidas", beverages.Id, 5.24m, 6.56m, minStock: 10), 107),
                (new Product("Soda 350ml", "SKU-70052", "Bebidas", beverages.Id, 3.29m, 5.39m, minStock: 10), 112),
                (new Product("Jabón en Barra 200g", "SKU-70053", "Limpieza", chemicals.Id, 2.42m, 3.52m, minStock: 10), 28),
                (new Product("Detergente en Polvo 1kg", "SKU-70054", "Limpieza", chemicals.Id, 3.65m, 5.79m, minStock: 10), 79),
                (new Product("Suavizante 1L", "SKU-70055", "Limpieza", chemicals.Id, 2.63m, 3.45m, minStock: 10), 112),
                (new Product("Cloro 1L", "SKU-70056", "Limpieza", chemicals.Id, 2.25m, 3.30m, minStock: 10), 114),
                (new Product("Lavaplatos Líquido 500ml", "SKU-70057", "Limpieza", chemicals.Id, 6.03m, 9.75m, minStock: 10), 91),
                (new Product("Limpiavidrios 500ml", "SKU-70058", "Limpieza", chemicals.Id, 3.91m, 5.65m, minStock: 10), 29),
                (new Product("Desengrasante 750ml", "SKU-70059", "Limpieza", chemicals.Id, 4.31m, 6.90m, minStock: 10), 121),
                (new Product("Limpiador de Pisos 1L", "SKU-70060", "Limpieza", chemicals.Id, 3.74m, 5.03m, minStock: 10), 45),
                (new Product("Alcohol Antiséptico 250ml", "SKU-70061", "Limpieza", chemicals.Id, 6.40m, 10.42m, minStock: 10), 25),
                (new Product("Jabón Líquido de Manos 500ml", "SKU-70062", "Limpieza", chemicals.Id, 5.57m, 8.78m, minStock: 10), 140),
                (new Product("Champú 400ml", "SKU-70063", "Limpieza", chemicals.Id, 6.05m, 9.42m, minStock: 10), 31),
                (new Product("Acondicionador 400ml", "SKU-70064", "Limpieza", chemicals.Id, 5.46m, 8.89m, minStock: 10), 36),
                (new Product("Crema Dental 100g", "SKU-70065", "Limpieza", chemicals.Id, 3.31m, 4.84m, minStock: 10), 92),
                (new Product("Cepillo Dental 1u", "SKU-70066", "Limpieza", chemicals.Id, 4.93m, 8.06m, minStock: 10), 133),
                (new Product("Desodorante Roll On 50ml", "SKU-70067", "Limpieza", chemicals.Id, 6.12m, 9.50m, minStock: 10), 103),
                (new Product("Esponja de Baño", "SKU-70068", "Limpieza", chemicals.Id, 2.65m, 4.07m, minStock: 10), 66),
                (new Product("Quitamanchas 500ml", "SKU-70069", "Limpieza", chemicals.Id, 4.42m, 6.30m, minStock: 10), 81),
                (new Product("Ambientador 360ml", "SKU-70070", "Limpieza", chemicals.Id, 5.22m, 6.78m, minStock: 10), 43),
                (new Product("Limpiador de Baños 750ml", "SKU-70071", "Limpieza", chemicals.Id, 1.25m, 1.73m, minStock: 10), 90),
                (new Product("Jabón de Ropa 300g", "SKU-70072", "Limpieza", chemicals.Id, 6.27m, 8.41m, minStock: 10), 43),
                (new Product("Papel Aluminio 10m", "SKU-70073", "Hogar", home.Id, 0.67m, 0.86m, minStock: 10), 95),
                (new Product("Film Plástico 30m", "SKU-70074", "Hogar", home.Id, 1.20m, 1.61m, minStock: 10), 130),
                (new Product("Toallas de Cocina 2u", "SKU-70075", "Hogar", home.Id, 0.92m, 1.47m, minStock: 10), 24),
                (new Product("Vasos Desechables 50u", "SKU-70076", "Hogar", home.Id, 5.86m, 7.88m, minStock: 10), 100),
                (new Product("Platos Desechables 25u", "SKU-70077", "Hogar", home.Id, 5.57m, 7.44m, minStock: 10), 31),
                (new Product("Cubiertos Desechables 24u", "SKU-70078", "Hogar", home.Id, 6.44m, 9.53m, minStock: 10), 46),
                (new Product("Bolsas de Basura 30L 10u", "SKU-70079", "Hogar", home.Id, 5.44m, 8.56m, minStock: 10), 39),
                (new Product("Bolsas Herméticas 20u", "SKU-70080", "Hogar", home.Id, 1.56m, 2.01m, minStock: 10), 70),
                (new Product("Guantes de Limpieza 1 Par", "SKU-70081", "Hogar", home.Id, 4.22m, 5.99m, minStock: 10), 74),
                (new Product("Paños de Microfibra 3u", "SKU-70082", "Hogar", home.Id, 1.15m, 1.75m, minStock: 10), 140),
                (new Product("Escoba Multiusos", "SKU-70083", "Hogar", home.Id, 1.60m, 2.04m, minStock: 10), 108),
                (new Product("Recogedor Plástico", "SKU-70084", "Hogar", home.Id, 4.07m, 6.39m, minStock: 10), 28),
                (new Product("Trapeador de Algodón", "SKU-70085", "Hogar", home.Id, 3.14m, 4.17m, minStock: 10), 83),
                (new Product("Pilas AA 4u", "SKU-70086", "Hogar", home.Id, 5.19m, 6.78m, minStock: 10), 38),
                (new Product("Pilas AAA 4u", "SKU-70087", "Hogar", home.Id, 3.45m, 4.95m, minStock: 10), 126),
                (new Product("Fósforos 10 Cajas", "SKU-70088", "Hogar", home.Id, 1.37m, 1.96m, minStock: 10), 125),
            };

            foreach (var (product, quantity) in additionalProducts)
            {
                productRepository.Add(product);

                if (quantity > 0)
                    inventoryService.RegisterEntry(product.Id, quantity, "Stock inicial");
            }

            sqliteContext.SetMetadata("InitialSeedCompleted", "1");
        });
    }
}
