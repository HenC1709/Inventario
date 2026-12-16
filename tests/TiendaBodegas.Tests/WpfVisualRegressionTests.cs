using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// STA WPF visual regression tests that instantiate views and modal windows with representative data,
/// materialize templates, and execute Measure, Arrange, and UpdateLayout in both Light and Dark themes.
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public sealed class WpfVisualRegressionTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary SQLite directory for each visual regression test.
    /// </summary>
    public WpfVisualRegressionTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasWpfVisualTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Materializes Dashboard, Inventory, Suppliers, Movements, Dispatches, and StoreCredits views
    /// with seeded commercial operations and runs Measure/Arrange/UpdateLayout in Light and Dark themes.
    /// </summary>
    [Fact]
    public void CommercialAndCatalogViews_MaterializeAndLayout_InLightAndDarkThemes()
    {
        using var provider = BuildPopulatedProvider();

        WpfTestResources.RunOnAppSta(() =>
        {
            var previousReducedMotion = AnimationHelper.ReducedMotionOverride;
            AnimationHelper.ReducedMotionOverride = true;
            try
            {
                var dashboardVm = provider.GetRequiredService<DashboardViewModel>();
                var inventoryVm = provider.GetRequiredService<InventoryViewModel>();
                var suppliersVm = provider.GetRequiredService<SuppliersViewModel>();
                var movementsVm = provider.GetRequiredService<MovementsViewModel>();
                var dispatchesVm = provider.GetRequiredService<DispatchesViewModel>();
                var storeCreditsVm = provider.GetRequiredService<StoreCreditsViewModel>();

                dashboardVm.LoadData();
                inventoryVm.LoadData();
                suppliersVm.LoadData();
                movementsVm.LoadData();
                // Populate search text so the clear-search button template materializes (prevents orphan StaticResource regressions).
                movementsVm.SearchText = "#V";
                dispatchesVm.LoadData();
                dispatchesVm.SelectedDispatch = dispatchesVm.Dispatches.FirstOrDefault();
                storeCreditsVm.LoadData();
                storeCreditsVm.SelectedAccount = storeCreditsVm.Accounts.FirstOrDefault();

                var views = new FrameworkElement[]
                {
                    new DashboardView { DataContext = dashboardVm },
                    new InventoryView { DataContext = inventoryVm },
                    new SuppliersView { DataContext = suppliersVm },
                    new MovementsView { DataContext = movementsVm },
                    new DispatchesView { DataContext = dispatchesVm },
                    new StoreCreditsView { DataContext = storeCreditsVm }
                };

                var appResources = System.Windows.Application.Current!.Resources;
                foreach (var isDark in new[] { false, true })
                {
                    ThemeService.ApplyPalette(appResources, isDark);

                    foreach (var view in views)
                    {
                        MeasureAndLayout(view, width: 1280, height: 800);
                        MeasureAndLayout(view, width: 960, height: 700);
                    }

                    // Exercise Dashboard period switches while materialized.
                    dashboardVm.SelectPeriodCommand.Execute("7");
                    MeasureAndLayout(views[0], width: 1280, height: 800);
                    dashboardVm.SelectPeriodCommand.Execute("90");
                    MeasureAndLayout(views[0], width: 1280, height: 800);

                    // Exercise Dispatches filter tabs while materialized.
                    dispatchesVm.FilterPendingCommand.Execute(null);
                    MeasureAndLayout(views[4], width: 1280, height: 800);
                    dispatchesVm.FilterPendingCommand.Execute(null);
                }

                // Clear search text back to verify full paginated movement rows render too.
                movementsVm.ClearSearchCommand.Execute(null);
                Assert.NotEmpty(movementsVm.PagedMovements);
                MeasureAndLayout(views[3], width: 1280, height: 800);
                Assert.True(FindDescendants<Button>(views[3]).Any(), "MovementsView buttons should materialize.");
            }
            finally
            {
                ThemeService.ApplyPalette(System.Windows.Application.Current!.Resources, isDark: false);
                AnimationHelper.ReducedMotionOverride = previousReducedMotion;
            }
        });
    }

    /// <summary>
    /// Instantiates <see cref="MainWindow"/> and navigates across every shell section in both Light and Dark themes.
    /// </summary>
    [Fact]
    public void MainWindow_NavigatesAllSections_InLightAndDarkThemes_WithoutLayoutErrors()
    {
        using var provider = BuildPopulatedProvider();

        WpfTestResources.RunOnAppSta(() =>
        {
            var previousReducedMotion = AnimationHelper.ReducedMotionOverride;
            AnimationHelper.ReducedMotionOverride = true;
            try
            {
                var mainVm = provider.GetRequiredService<MainViewModel>();
                mainVm.StartSession();

                var window = new MainWindow(mainVm);
                try
                {
                    var navigationSteps = new (Action Navigate, Type ExpectedViewType)[]
                    {
                        (() => mainVm.ShowDashboardCommand.Execute(null), typeof(DashboardView)),
                        (() => mainVm.ShowInventoryCommand.Execute(null), typeof(InventoryView)),
                        (() => mainVm.ShowSuppliersCommand.Execute(null), typeof(SuppliersView)),
                        (() => mainVm.ShowSalesCommand.Execute(null), typeof(MovementsView)),
                        (() => mainVm.ShowDispatchesCommand.Execute(null), typeof(DispatchesView)),
                        (() => mainVm.ShowStoreCreditsCommand.Execute(null), typeof(StoreCreditsView)),
                        (() => mainVm.ShowAuditCommand.Execute(null), typeof(AuditView)),
                        (() => mainVm.ShowReportsCommand.Execute(null), typeof(ReportsView)),
                        (() => mainVm.ShowSettingsCommand.Execute(null), typeof(SettingsView))
                    };

                    var appResources = System.Windows.Application.Current!.Resources;
                    foreach (var isDark in new[] { false, true })
                    {
                        ThemeService.ApplyPalette(appResources, isDark);
                        foreach (var (navigate, expectedViewType) in navigationSteps)
                        {
                            navigate();
                            MeasureAndLayout(window, width: 1280, height: 800);
                            Assert.True(
                                FindDescendants<FrameworkElement>(window).Any(expectedViewType.IsInstanceOfType),
                                $"Expected {expectedViewType.Name} to materialize in {(isDark ? "Dark" : "Light")} theme.");
                        }
                    }
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                ThemeService.ApplyPalette(System.Windows.Application.Current!.Resources, isDark: false);
                AnimationHelper.ReducedMotionOverride = previousReducedMotion;
            }
        });
    }

    /// <summary>
    /// Materializes <see cref="LoginWindow"/> across access modes and Lote 2/3 form windows
    /// in both Light and Dark themes without resource or layout failures.
    /// </summary>
    [Fact]
    public void LoginWindowAndFormModals_MaterializeAndLayout_InLightAndDarkThemes()
    {
        using var provider = BuildPopulatedProvider();

        WpfTestResources.RunOnAppSta(() =>
        {
            var previousReducedMotion = AnimationHelper.ReducedMotionOverride;
            AnimationHelper.ReducedMotionOverride = true;
            try
            {
                var catalog = provider.GetRequiredService<ICatalogService>();
                var inventory = provider.GetRequiredService<IInventoryService>();
                var settings = provider.GetRequiredService<ISettingsService>();
                var dispatches = provider.GetRequiredService<IDispatchService>();
                var storeCredits = provider.GetRequiredService<IStoreCreditService>();

                var products = catalog.GetAllProducts().ToList();
                var stockSummaries = inventory.GetProductStockSummary().ToList();
                var appResources = System.Windows.Application.Current!.Resources;

                // Verify LoginWindow in Login and Recovery modes across both themes.
                var loginVm = provider.GetRequiredService<LoginViewModel>();
                var loginWindow = new LoginWindow(loginVm);
                try
                {
                    foreach (var isDark in new[] { false, true })
                    {
                        ThemeService.ApplyPalette(appResources, isDark);
                        MeasureAndLayout(loginWindow, width: 940, height: 640);
                        loginVm.OpenRecoveryCommand.Execute(null);
                        MeasureAndLayout(loginWindow, width: 940, height: 640);
                        loginVm.CloseRecoveryCommand.Execute(null);
                    }
                }
                finally
                {
                    loginWindow.Close();
                }

                // Verify catalog and commercial modal forms in both themes.
                var productVm = new ProductFormViewModel(catalog, inventory, currencyCode: "COP");
                var supplierVm = new SupplierFormViewModel(catalog);
                var movementVm = new MovementFormViewModel(
                    inventory,
                    catalog,
                    MovementType.Exit,
                    settingsService: settings);
                var dispatchVm = new DispatchTicketFormViewModel(
                    dispatches,
                    stockSummaries[0],
                    settingsService: settings,
                    currencyCode: "COP",
                    availableProducts: stockSummaries);
                var manualCreditVm = new ManualStoreCreditFormViewModel(
                    storeCredits,
                    currencyCode: "COP",
                    catalogProducts: products);

                var modals = new Window[]
                {
                    new ProductFormWindow(productVm),
                    new SupplierFormWindow(supplierVm),
                    new MovementFormWindow(movementVm),
                    new DispatchTicketWindow(dispatchVm),
                    new ManualStoreCreditWindow(manualCreditVm)
                };

                try
                {
                    foreach (var isDark in new[] { false, true })
                    {
                        ThemeService.ApplyPalette(appResources, isDark);
                        foreach (var modal in modals)
                            MeasureAndLayout(modal, width: 640, height: 760);
                    }
                }
                finally
                {
                    foreach (var modal in modals)
                        modal.Close();
                }
            }
            finally
            {
                ThemeService.ApplyPalette(System.Windows.Application.Current!.Resources, isDark: false);
                AnimationHelper.ReducedMotionOverride = previousReducedMotion;
            }
        });
    }

    private static void MeasureAndLayout(FrameworkElement element, double width, double height)
    {
        var target = element is Window window && window.Content is FrameworkElement content
            ? content
            : element;

        target.ApplyTemplate();
        target.Measure(new Size(width, height));
        target.Arrange(new Rect(0, 0, width, height));
        target.UpdateLayout();
        Assert.True(target.DesiredSize.Width >= 0);
        Assert.True(target.DesiredSize.Height >= 0);
        Assert.True(VisualTreeHelper.GetChildrenCount(target) > 0, $"{element.GetType().Name} visual tree did not materialize.");
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var start = root is Window window && window.Content is DependencyObject content
            ? content
            : root;

        var queue = new Queue<DependencyObject>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current is T match)
                yield return match;

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < childCount; i++)
                queue.Enqueue(VisualTreeHelper.GetChild(current, i));
        }
    }

    private ServiceProvider BuildPopulatedProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Henry", "AdminSegura1!");

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        var firstProduct = catalog.GetAllProducts().First();
        inventory.RegisterMovement(new StockMovementRequest(
            firstProduct.Id, MovementType.Exit, 2, "Venta efectivo de prueba",
            PaymentMethod: PaymentMethodType.Cash));
        inventory.RegisterMovement(new StockMovementRequest(
            firstProduct.Id, MovementType.Exit, 2, "Venta crédito de prueba",
            PaymentMethod: PaymentMethodType.StoreCredit,
            CustomerName: "Cliente Prueba",
            CustomerDocument: "CC 1020304050"));

        var credit = storeCredits.GetAccounts().First();
        storeCredits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            credit.Id,
            5m,
            PaymentMethodType.Cash,
            Notes: "Abono inicial"));

        dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            firstProduct.Id, 1, "Destinatario Prueba", "Calle 10 #20-30",
            DispatchPaymentMethod.CashOnDelivery));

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
