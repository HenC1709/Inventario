using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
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

                    // Exercise Dispatches filter tabs and financial collection/refund states while materialized.
                    dispatchesVm.FilterPendingCommand.Execute(null);
                    MeasureAndLayout(views[4], width: 1280, height: 800);
                    dispatchesVm.FilterPendingCommand.Execute(null);
                    var dispatchSvc = provider.GetRequiredService<IDispatchService>();
                    if (dispatchesVm.SelectedDispatch is { Status: DispatchStatus.PendingReview } pendingOrder)
                    {
                        dispatchSvc.ApproveDispatch(pendingOrder.Id, "Aprobado prueba visual");
                        dispatchSvc.MarkDispatched(pendingOrder.Id, "Despachado prueba visual");
                        dispatchesVm.LoadData();
                        dispatchesVm.SelectedDispatch = dispatchesVm.Dispatches.FirstOrDefault(d => d.Id == pendingOrder.Id);
                        Assert.True(dispatchesVm.CanCollectSelected);
                        Assert.Equal("Cobro pendiente", dispatchesVm.SelectedDispatch!.CollectionStatusLabel);
                        foreach (var darkState in new[] { false, true })
                        {
                            ThemeService.ApplyPalette(appResources, darkState);
                            MeasureAndLayout(views[4], width: 1280, height: 800);
                        }

                        dispatchSvc.RegisterDispatchCollection(pendingOrder.Id, PaymentMethodType.Transfer);
                        dispatchesVm.LoadData();
                        dispatchesVm.SelectedDispatch = dispatchesVm.Dispatches.FirstOrDefault(d => d.Id == pendingOrder.Id);
                        Assert.True(dispatchesVm.SelectedDispatch!.IsCollected);
                        Assert.False(dispatchesVm.CanCollectSelected);
                        Assert.Equal("Cobro confirmado", dispatchesVm.SelectedDispatch.CollectionStatusLabel);
                        foreach (var darkState in new[] { false, true })
                        {
                            ThemeService.ApplyPalette(appResources, darkState);
                            MeasureAndLayout(views[4], width: 1280, height: 800);
                        }

                        dispatchSvc.ReturnDispatch(pendingOrder.Id, "Devolución prueba visual");
                        dispatchesVm.LoadData();
                        dispatchesVm.SelectedDispatch = dispatchesVm.Dispatches.FirstOrDefault(d => d.Id == pendingOrder.Id);
                        Assert.True(dispatchesVm.SelectedDispatch!.IsRefundPending);
                        Assert.True(dispatchesVm.CanRefundSelected);
                        Assert.Equal("Reembolso pendiente", dispatchesVm.SelectedDispatch.CollectionStatusLabel);
                        foreach (var darkState in new[] { false, true })
                        {
                            ThemeService.ApplyPalette(appResources, darkState);
                            MeasureAndLayout(views[4], width: 1280, height: 800);
                        }

                        dispatchSvc.RegisterDispatchRefund(pendingOrder.Id, PaymentMethodType.Cash);
                        dispatchesVm.LoadData();
                        dispatchesVm.SelectedDispatch = dispatchesVm.Dispatches.FirstOrDefault(d => d.Id == pendingOrder.Id);
                        Assert.True(dispatchesVm.SelectedDispatch!.IsRefunded);
                        Assert.False(dispatchesVm.CanRefundSelected);
                        Assert.Equal("Reembolso confirmado", dispatchesVm.SelectedDispatch.CollectionStatusLabel);
                        foreach (var darkState in new[] { false, true })
                        {
                            ThemeService.ApplyPalette(appResources, darkState);
                            MeasureAndLayout(views[4], width: 1280, height: 800);
                        }

                        ThemeService.ApplyPalette(appResources, isDark);
                    }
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
                var cashClosures = provider.GetRequiredService<ICashClosureService>();
                var auth = provider.GetRequiredService<IAuthService>();
                var users = provider.GetRequiredService<IUserService>();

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
                var cashClosureVm = new CashClosureFormViewModel(
                    cashClosures,
                    auth,
                    users,
                    settings);

                var refundMethodOptions = new[]
                {
                    new PaymentMethodOption(PaymentMethodType.Cash, "Efectivo"),
                    new PaymentMethodOption(PaymentMethodType.Transfer, "Transferencia"),
                    new PaymentMethodOption(PaymentMethodType.Card, "Tarjeta")
                };

                var modals = new Window[]
                {
                    new ProductFormWindow(productVm),
                    new SupplierFormWindow(supplierVm),
                    new MovementFormWindow(movementVm),
                    new DispatchTicketWindow(dispatchVm),
                    new DispatchRefundDialogWindow("#ENV-0001 · Ref: TX-100", "$40.00", refundMethodOptions, PaymentMethodType.Cash),
                    new ManualStoreCreditWindow(manualCreditVm),
                    new CashClosureWindow(cashClosureVm)
                };

                try
                {
                    foreach (var isDark in new[] { false, true })
                    {
                        ThemeService.ApplyPalette(appResources, isDark);
                        foreach (var modal in modals)
                        {
                            MeasureAndLayout(modal, width: 640, height: 760);
                            MeasureAndLayout(modal, width: 540, height: 680);
                        }

                        // Exercise all available movement types and exit payment states in MovementFormWindow.
                        var movementModal = modals[2];
                        movementVm.SelectedProduct = products[0];
                        movementVm.QuantityText = "2";

                        movementVm.SelectedMovementType = MovementType.Entry;
                        Assert.Equal("Registrar Entrada", movementVm.Title);
                        Assert.False(movementVm.IsSaleExit);
                        MeasureAndLayout(movementModal, width: 1280, height: 800);
                        MeasureAndLayout(movementModal, width: 960, height: 700);

                        movementVm.SelectedMovementType = MovementType.Exit;
                        Assert.Equal("Registrar Salida", movementVm.Title);
                        Assert.True(movementVm.IsSaleExit);
                        foreach (var method in movementVm.PaymentMethods)
                        {
                            movementVm.SelectedPaymentMethod = method.Method;
                            MeasureAndLayout(movementModal, width: 1280, height: 800);
                            MeasureAndLayout(movementModal, width: 960, height: 700);
                        }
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

    /// <summary>
    /// Materializes Lote 4 views and states: <see cref="ReportsView"/> across all three preview modes
    /// (low rotation, product modifications, and per-employee audit), <see cref="SettingsView"/> with user
    /// management and recovery-key reveal banner, and <see cref="LoginWindow"/> in Initial Setup and
    /// Recovery Key Reveal modes across both Light and Dark themes.
    /// </summary>
    [Fact]
    public void ReportsSettingsAndAuthSetupStates_MaterializeAndLayout_InLightAndDarkThemes()
    {
        using var provider = BuildPopulatedProvider();
        var freshSetupDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasWpfSetup_" + Guid.NewGuid().ToString("N"));

        try
        {
            var catalog = provider.GetRequiredService<ICatalogService>();
            var inventory = provider.GetRequiredService<IInventoryService>();
            var userService = provider.GetRequiredService<IUserService>();
            var authService = provider.GetRequiredService<IAuthService>();
            var settingsService = provider.GetRequiredService<ISettingsService>();
            var backupService = provider.GetRequiredService<IDatabaseBackupService>();

            var firstProduct = catalog.GetAllProducts().First();
            inventory.AdjustStockQuick(firstProduct.Id, 3, "Ajuste positivo para prueba visual");
            userService.CreateUser("vendedor1", "Ana Vendedora", "ClaveSegura1!");

            WpfTestResources.RunOnAppSta(() =>
            {
                var previousReducedMotion = AnimationHelper.ReducedMotionOverride;
                AnimationHelper.ReducedMotionOverride = true;
                try
                {
                    var appResources = System.Windows.Application.Current!.Resources;

                    // 1. ReportsView across all 3 interactive preview tables.
                    var reportsVm = provider.GetRequiredService<ReportsViewModel>();
                    reportsVm.LoadData();
                    var reportsView = new ReportsView { DataContext = reportsVm };

                    foreach (var isDark in new[] { false, true })
                    {
                        ThemeService.ApplyPalette(appResources, isDark);

                        reportsVm.GenerateLowRotationReportCommand.Execute(null);
                        Assert.True(reportsVm.ShowLowRotationPreview);
                        MeasureAndLayout(reportsView, width: 1280, height: 800);
                        MeasureAndLayout(reportsView, width: 960, height: 700);

                        reportsVm.GenerateModificationsReportCommand.Execute(null);
                        Assert.True(reportsVm.ShowModificationsPreview);
                        Assert.NotEmpty(reportsVm.ModificationItems);
                        MeasureAndLayout(reportsView, width: 1280, height: 800);
                        MeasureAndLayout(reportsView, width: 960, height: 700);

                        reportsVm.GenerateEmployeeAuditReportCommand.Execute(null);
                        Assert.True(reportsVm.ShowEmployeeAuditPreview);
                        Assert.NotEmpty(reportsVm.EmployeeAuditSummaries);
                        Assert.NotEmpty(reportsVm.EmployeeAuditEvents);
                        MeasureAndLayout(reportsView, width: 1280, height: 800);
                        MeasureAndLayout(reportsView, width: 960, height: 700);
                    }

                    // 2. SettingsView with populated employee management and generated recovery-key banner.
                    var userMgmtVm = new UserManagementViewModel(userService, authService, dialogService: null);
                    var settingsVm = new SettingsViewModel(
                        settingsService,
                        provider.GetRequiredService<IExchangeRateService>(),
                        backupService,
                        dialogService: null,
                        userManagement: userMgmtVm);
                    settingsVm.LoadData();
                    userMgmtVm.RotateRecoveryKeyCommand.Execute(null);
                    Assert.True(userMgmtVm.HasGeneratedRecoveryKey);
                    Assert.True(userMgmtVm.Users.Count >= 2);

                    var settingsView = new SettingsView { DataContext = settingsVm };
                    foreach (var isDark in new[] { false, true })
                    {
                        ThemeService.ApplyPalette(appResources, isDark);
                        MeasureAndLayout(settingsView, width: 1280, height: 800);
                        MeasureAndLayout(settingsView, width: 960, height: 700);
                    }

                    userMgmtVm.DismissGeneratedRecoveryKeyCommand.Execute(null);
                    Assert.False(userMgmtVm.HasGeneratedRecoveryKey);
                    MeasureAndLayout(settingsView, width: 1280, height: 800);

                    // 3. LoginWindow in Initial Setup mode and Recovery Key Reveal mode on an empty DB.
                    var setupServices = new ServiceCollection();
                    setupServices.AddTiendaBodegasServices(freshSetupDirectory);
                    setupServices.AddOfflineTestExchangeRates();
                    using var setupProvider = setupServices.BuildServiceProvider();
                    DependencyInjection.InitializeDatabase(setupProvider);

                    var setupLoginVm = setupProvider.GetRequiredService<LoginViewModel>();
                    Assert.True(setupLoginVm.ShowSetupForm);
                    setupLoginVm.Username = "admin";
                    setupLoginVm.DisplayName = "Administrador";
                    setupLoginVm.Password = "ClaveSegura1!";
                    setupLoginVm.ConfirmPassword = "ClaveSegura1!";
                    setupLoginVm.SelectCurrencyCommand.Execute("COP");

                    var setupWindow = new LoginWindow(setupLoginVm);
                    try
                    {
                        foreach (var isDark in new[] { false, true })
                        {
                            ThemeService.ApplyPalette(appResources, isDark);
                            MeasureAndLayout(setupWindow, width: 940, height: 640);
                            setupLoginVm.TogglePasswordVisibilityCommand.Execute(null);
                            MeasureAndLayout(setupWindow, width: 940, height: 640);
                            setupLoginVm.TogglePasswordVisibilityCommand.Execute(null);
                        }

                        setupLoginVm.SubmitCommand.Execute(null);
                        Assert.True(setupLoginVm.IsRecoveryKeyRevealMode);

                        foreach (var isDark in new[] { false, true })
                        {
                            ThemeService.ApplyPalette(appResources, isDark);
                            MeasureAndLayout(setupWindow, width: 940, height: 640);
                        }
                    }
                    finally
                    {
                        setupWindow.Close();
                    }
                }
                finally
                {
                    ThemeService.ApplyPalette(System.Windows.Application.Current!.Resources, isDark: false);
                    AnimationHelper.ReducedMotionOverride = previousReducedMotion;
                }
            });
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(freshSetupDirectory))
                Directory.Delete(freshSetupDirectory, recursive: true);
        }
    }

    /// <summary>
    /// Materializes <see cref="CreditSaleWindow"/> across every credit-line visual state (not found, no line, pending,
    /// suspended, delinquent, active within limit, exceeding limit), <see cref="StoreCreditsView"/> across all 3 tabs,
    /// and <see cref="SettingsView"/> owner-only financing card in both Light and Dark themes at 1280x800 and 960x700.
    /// </summary>
    [Fact]
    public void CreditLinesAndCreditSaleModal_MaterializeAllVisualStates_InLightAndDarkThemes()
    {
        using var provider = BuildPopulatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();

        users.CreateUser("emp_visual", "Sofía Vendedora", "VendeSegura1!", UserRole.Seller);
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(1.5m, 29.27m, 0, "America/Bogota"));

        // Prepare diverse customer profiles for every UI state.
        var noLineCustomer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Sin Cupo", CustomerDocumentType.Cc, "10100001"));
        var pendingCustomer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Con Solicitud", CustomerDocumentType.Cc, "10100002"));
        creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(pendingCustomer.CustomerId, 500m, "Cliente frecuente"));

        var suspendedCustomer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Suspendido", CustomerDocumentType.Cc, "10100003"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(suspendedCustomer.CustomerId, 500m));
        creditService.SuspendCreditLine(new SuspendCreditLineCommand(suspendedCustomer.CustomerId, "Revisión de cartera"));

        var delinquentCustomer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Mora", CustomerDocumentType.Cc, "10100004"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(delinquentCustomer.CustomerId, 500m));
        creditRepo.AddAccount(new StoreCreditAccount(
            customerName: "Cliente Mora",
            originalAmount: 100m,
            productSummary: "Saldo vencido",
            customerDocument: "CC 10100004",
            createdAt: DateTime.Today.AddMonths(-2),
            currencyCode: "USD",
            installmentCount: 1,
            installmentFrequency: InstallmentFrequency.Monthly,
            customerId: delinquentCustomer.CustomerId,
            subtotalAmount: 100m));

        var tightLimitCustomer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cupo Ajustado", CustomerDocumentType.Cc, "10100005"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(tightLimitCustomer.CustomerId, 15m));

        var increaseReqCustomer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Yuli Aumento", CustomerDocumentType.Cc, "10100006", "3104445566"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(increaseReqCustomer.CustomerId, 300m));
        var pendingIncreaseReq = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(increaseReqCustomer.CustomerId, 750m, "Mayor volumen de compra mensual"));

        var rejectedReqCustomer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Pedro Rechazado", CustomerDocumentType.Ppt, "8765432"));
        var rejectedReq = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(rejectedReqCustomer.CustomerId, 450m, "Solicitud inicial"));
        creditService.RejectRequest(new RejectCreditRequestCommand(rejectedReq.Id, "Sin verificación telefónica"));

        var scheduledCustomer = creditService.LookupCustomerByCanonicalDocument("CC 1020304050")!;
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(scheduledCustomer.CustomerId, 15_000m, "Aumento futuro visual"));

        var firstProduct = catalog.GetAllProducts().First();
        creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            CustomerId: scheduledCustomer.CustomerId,
            Items: [new CreditSaleItemRequest(firstProduct.Id, 1)],
            InstallmentCount: 3,
            InstallmentFrequency: InstallmentFrequency.Monthly,
            Notes: "Venta financiada visual",
            OperationId: "OP-VIS-1"));

        WpfTestResources.RunOnAppSta(() =>
        {
            var previousReducedMotion = AnimationHelper.ReducedMotionOverride;
            AnimationHelper.ReducedMotionOverride = true;
            try
            {
                var appResources = System.Windows.Application.Current!.Resources;

                // 1. CreditSaleWindow across every visual state in Light & Dark themes (including 4 real Lote 4 captures).
                var saleVm = new CreditSaleFormViewModel(creditService, catalog, inventory, "USD", creditService.GetComboProductIds());
                var saleWindow = new CreditSaleWindow(saleVm);
                try
                {
                    foreach (var isDark in new[] { false, true })
                    {
                        ThemeService.ApplyPalette(appResources, isDark);

                        // State A: Initial clean state (CC selected, no auto-selected product, neutral $0).
                        var cleanVm = new CreditSaleFormViewModel(creditService, catalog, inventory, "USD", creditService.GetComboProductIds());
                        var cleanWindow = new CreditSaleWindow(cleanVm);
                        try
                        {
                            Assert.Equal(CustomerDocumentType.Cc, cleanVm.SelectedDocumentType);
                            Assert.Null(cleanVm.SelectedCatalogProduct);
                            Assert.Equal("Neutral", cleanVm.RemainingLimitTone);
                            MeasureAndLayout(cleanWindow, width: 940, height: 668);
                            SaveVisualSnapshotIfRequested(cleanWindow, 940, 668, isDark ? "lote4_venta_inicial_dark.png" : "lote4_venta_inicial_light.png", appResources, isWindow: true);
                        }
                        finally
                        {
                            cleanWindow.Close();
                        }

                        // Not found state -> inline registration panel
                        saleVm.SelectedDocumentType = CustomerDocumentType.Cc;
                        saleVm.DocumentNumberText = "10999999";
                        saleVm.LookupCustomerCommand.Execute(null);
                        Assert.True(saleVm.ShowNewCustomerForm);
                        MeasureAndLayout(saleWindow, width: 940, height: 668);

                        // No line + open request form
                        saleVm.DocumentNumberText = noLineCustomer.DocumentNumber;
                        saleVm.LookupCustomerCommand.Execute(null);
                        saleVm.ToggleRequestFormCommand.Execute(null);
                        Assert.True(saleVm.ShowRequestForm);
                        MeasureAndLayout(saleWindow, width: 940, height: 668);

                        // Pending request
                        saleVm.DocumentNumberText = pendingCustomer.DocumentNumber;
                        saleVm.LookupCustomerCommand.Execute(null);
                        Assert.True(saleVm.FoundCustomer!.HasPendingRequest);
                        MeasureAndLayout(saleWindow, width: 940, height: 668);

                        // Suspended
                        saleVm.DocumentNumberText = suspendedCustomer.DocumentNumber;
                        saleVm.LookupCustomerCommand.Execute(null);
                        Assert.Equal("Danger", saleVm.CustomerStatusTone);
                        MeasureAndLayout(saleWindow, width: 940, height: 668);

                        // State C: Blocked state (Delinquent customer -> explicit red block reason, Confirm disabled).
                        saleVm.DocumentNumberText = delinquentCustomer.DocumentNumber;
                        saleVm.LookupCustomerCommand.Execute(null);
                        Assert.True(saleVm.FoundCustomer!.IsDelinquent);
                        Assert.True(saleVm.HasEffectiveBlock);
                        Assert.False(saleVm.CanConfirmSale);
                        MeasureAndLayout(saleWindow, width: 940, height: 668);
                        SaveVisualSnapshotIfRequested(saleWindow, 940, 668, isDark ? "lote4_venta_bloqueado_dark.png" : "lote4_venta_bloqueado_light.png", appResources, isWindow: true);

                        // State B: Authorized customer with live catalog search visible (no auto-selected item).
                        saleVm.CartItems.Clear();
                        saleVm.DocumentNumberText = "1020304050";
                        saleVm.LookupCustomerCommand.Execute(null);
                        saleVm.ToggleCatalogBrowseCommand.Execute(null);
                        Assert.True(saleVm.ShowCatalogSuggestions);
                        MeasureAndLayout(saleWindow, width: 940, height: 668);
                        SaveVisualSnapshotIfRequested(saleWindow, 940, 668, isDark ? "lote4_venta_autorizado_dark.png" : "lote4_venta_autorizado_light.png", appResources, isWindow: true);

                        // Cart exceeding limit on tight-limit customer
                        saleVm.DocumentNumberText = tightLimitCustomer.DocumentNumber;
                        saleVm.LookupCustomerCommand.Execute(null);
                        saleVm.CartItems.Clear();
                        saleVm.SelectedCatalogProduct = saleVm.AvailableCatalogProducts.First();
                        saleVm.QuantityToAddText = "5";
                        saleVm.AddItemCommand.Execute(null);
                        Assert.True(saleVm.ExceedsAvailableCredit);
                        Assert.Equal("Danger", saleVm.RemainingLimitTone);
                        Assert.False(saleVm.CanConfirmSale);
                        MeasureAndLayout(saleWindow, width: 940, height: 668);

                        // State D: Prepared valid credit sale with multi-item cart, schedule dates, and Confirm enabled (1280x800 & 960x700 fit).
                        saleVm.DocumentNumberText = "1020304050";
                        saleVm.LookupCustomerCommand.Execute(null);
                        saleVm.SelectedInstallmentCount = 3;
                        if (saleVm.AvailableCatalogProducts.Count > 1)
                            saleVm.SelectAndAddCatalogOptionCommand.Execute(saleVm.AvailableCatalogProducts[1]);
                        saleVm.ShowInstallmentSchedule = true;
                        Assert.True(saleVm.CanConfirmSale);
                        Assert.Equal("Success", saleVm.RemainingLimitTone);
                        MeasureAndLayout(saleWindow, width: 940, height: 668);
                        SaveVisualSnapshotIfRequested(saleWindow, 940, 668, isDark ? "lote4_venta_preparada_dark.png" : "lote4_venta_preparada_light.png", appResources, isWindow: true);
                        MeasureAndLayout(saleWindow, width: 920, height: 640);
                        saleVm.ShowInstallmentSchedule = false;
                    }
                }
                finally
                {
                    saleWindow.Close();
                }

                // 1b. Standalone CustomerFormWindow in clean and validation-error states (Light & Dark).
                var customerFormVm = new CustomerFormViewModel(creditService);
                var customerFormWindow = new CustomerFormWindow(customerFormVm);
                try
                {
                    foreach (var isDark in new[] { false, true })
                    {
                        ThemeService.ApplyPalette(appResources, isDark);
                        MeasureAndLayout(customerFormWindow, width: 500, height: 480);
                        SaveVisualSnapshotIfRequested(customerFormWindow, 500, 460, isDark ? "lote2_customer_modal_dark.png" : "lote2_customer_modal_light.png", appResources, isWindow: true);
                        customerFormVm.SaveCommand.Execute(null);
                        Assert.False(string.IsNullOrEmpty(customerFormVm.FullNameError));
                        MeasureAndLayout(customerFormWindow, width: 500, height: 520);
                    }
                }
                finally
                {
                    customerFormWindow.Close();
                }

                // 2. StoreCreditsView across all 3 governance tabs in Owner mode AND Employee mode (Light & Dark, 1280x800 and 960x700).
                var storeCreditsVm = provider.GetRequiredService<StoreCreditsViewModel>();
                storeCreditsVm.LoadData();
                Assert.True(storeCreditsVm.IsOwner);
                Assert.True(storeCreditsVm.ShowOwnerFinancialKpis);
                Assert.False(storeCreditsVm.CanSubmitCustomerRequest);
                var storeCreditsView = new StoreCreditsView { DataContext = storeCreditsVm };

                foreach (var isDark in new[] { false, true })
                {
                    ThemeService.ApplyPalette(appResources, isDark);
                    foreach (var tab in new[] { "0", "1", "2" })
                    {
                        storeCreditsVm.SelectSectionCommand.Execute(tab);
                        MeasureAndLayout(storeCreditsView, width: 1280, height: 800);
                        MeasureAndLayout(storeCreditsView, width: 960, height: 700);
                    }

                    // Exercise Clientes y líneas state filters in both themes.
                    storeCreditsVm.SelectSectionCommand.Execute("1");
                    storeCreditsVm.SelectedCustomerProfile = storeCreditsVm.CustomerProfiles.First(p => p.CustomerId == scheduledCustomer.CustomerId);
                    SaveVisualSnapshotIfRequested(storeCreditsView, 1280, 800, isDark ? "lote2_clientes_owner_dark_1280.png" : "lote2_clientes_owner_light_1280.png", appResources);
                    SaveVisualSnapshotIfRequested(storeCreditsView, 960, 700, isDark ? "lote2_clientes_owner_dark_960.png" : "lote2_clientes_owner_light_960.png", appResources);
                    foreach (var filter in new[] { "All", "NotAuthorized", "Pending", "Authorized", "Delinquent", "Suspended", "Rejected" })
                    {
                        storeCreditsVm.SelectCustomerStatusFilterCommand.Execute(filter);
                        MeasureAndLayout(storeCreditsView, width: 1280, height: 800);
                    }

                    storeCreditsVm.ClearCustomerFiltersCommand.Execute(null);

                    // Exercise Solicitudes de crédito filters (Lote 3) in Light & Dark at 1280x800 and 960x700.
                    storeCreditsVm.SelectSectionCommand.Execute("2");
                    storeCreditsVm.SelectRequestStatusFilterCommand.Execute("Pending");
                    storeCreditsVm.SelectedAuthorizationRequest = storeCreditsVm.AuthorizationRequests.First(r => r.Id == pendingIncreaseReq.Id);
                    MeasureAndLayout(storeCreditsView, width: 1280, height: 800);
                    SaveVisualSnapshotIfRequested(storeCreditsView, 1280, 800, isDark ? "lote3_solicitudes_owner_dark_1280.png" : "lote3_solicitudes_owner_light_1280.png", appResources);
                    MeasureAndLayout(storeCreditsView, width: 960, height: 700);
                    SaveVisualSnapshotIfRequested(storeCreditsView, 960, 700, isDark ? "lote3_solicitudes_owner_dark_960.png" : "lote3_solicitudes_owner_light_960.png", appResources);

                    foreach (var reqFilter in new[] { "Pending", "Approved", "Rejected", "All" })
                    {
                        storeCreditsVm.SelectRequestStatusFilterCommand.Execute(reqFilter);
                        MeasureAndLayout(storeCreditsView, width: 1280, height: 800);
                    }

                    storeCreditsVm.SelectRequestStatusFilterCommand.Execute("Pending");
                }

                // 3. SettingsView Owner financing card visible for Owner and hidden for Seller,
                // plus StoreCreditsView operational 3-KPI mode for Seller in Light & Dark.
                var settingsVm = provider.GetRequiredService<SettingsViewModel>();
                settingsVm.LoadData();
                Assert.True(settingsVm.ShowCreditFinancingSettings);
                var settingsView = new SettingsView { DataContext = settingsVm };

                foreach (var isDark in new[] { false, true })
                {
                    ThemeService.ApplyPalette(appResources, isDark);
                    settingsVm.CreditMonthlyRateText = "1.5";
                    Assert.False(settingsVm.IsCreditRateAboveLegalCap);
                    MeasureAndLayout(settingsView, width: 1280, height: 800);
                    MeasureAndLayout(settingsView, width: 960, height: 700);

                    settingsVm.CreditMonthlyRateText = "3.0";
                    Assert.True(settingsVm.IsCreditRateAboveLegalCap);
                    MeasureAndLayout(settingsView, width: 1280, height: 800);
                }

                auth.Logout();
                auth.Login("emp_visual", "VendeSegura1!");
                settingsVm.LoadData();
                Assert.False(settingsVm.ShowCreditFinancingSettings);
                MeasureAndLayout(settingsView, width: 1280, height: 800);

                storeCreditsVm.LoadData();
                Assert.False(storeCreditsVm.IsOwner);
                Assert.True(storeCreditsVm.ShowOperationalKpis);
                Assert.Equal(0m, storeCreditsVm.TotalReceivableBalance);
                foreach (var isDark in new[] { false, true })
                {
                    ThemeService.ApplyPalette(appResources, isDark);
                    storeCreditsVm.SelectSectionCommand.Execute("0");
                    MeasureAndLayout(storeCreditsView, width: 1280, height: 800);
                    MeasureAndLayout(storeCreditsView, width: 960, height: 700);

                    storeCreditsVm.SelectSectionCommand.Execute("1");
                    storeCreditsVm.SelectedCustomerProfile = storeCreditsVm.CustomerProfiles.First(p => p.CustomerId == noLineCustomer.CustomerId);
                    MeasureAndLayout(storeCreditsView, width: 1280, height: 800);
                    SaveVisualSnapshotIfRequested(storeCreditsView, 1280, 800, isDark ? "lote2_clientes_employee_dark_1280.png" : "lote2_clientes_employee_light_1280.png", appResources);

                    storeCreditsVm.SelectSectionCommand.Execute("2");
                    storeCreditsVm.SelectRequestStatusFilterCommand.Execute("All");
                    storeCreditsVm.SelectedAuthorizationRequest = storeCreditsVm.AuthorizationRequests.First(r => r.Id == pendingIncreaseReq.Id);
                    MeasureAndLayout(storeCreditsView, width: 1280, height: 800);
                    SaveVisualSnapshotIfRequested(storeCreditsView, 1280, 800, isDark ? "lote3_solicitudes_employee_dark_1280.png" : "lote3_solicitudes_employee_light_1280.png", appResources);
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
    /// Materializes <see cref="AuditView"/> across all three tabs (Activity Log, By Employee, Critical Operations),
    /// active filter chips, search clear button, and detail drawer in both Light and Dark themes,
    /// and verifies WCAG AA contrast ratios for the refined warm-stone Light palette.
    /// </summary>
    [Fact]
    public void AuditViewAndRefinedLightPalette_MaterializeLayoutAndPassWcagAa_InBothThemes()
    {
        using var provider = BuildPopulatedProvider();

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var userService = provider.GetRequiredService<IUserService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        var firstProduct = catalog.GetAllProducts().First();
        inventory.AdjustStockQuick(firstProduct.Id, -1, "Ajuste manual para prueba crítica de auditoría");
        userService.CreateUser("audemp1", "Carlos Auditor", "ClaveSegura1!");

        var account = storeCredits.GetAccounts().First();
        var payment = storeCredits.GetPayments(account.Id).First();
        storeCredits.ReversePayment(new ReverseStoreCreditPaymentRequest(account.Id, payment.Id, "Reversión de prueba visual"));

        WpfTestResources.RunOnAppSta(() =>
        {
            var previousReducedMotion = AnimationHelper.ReducedMotionOverride;
            AnimationHelper.ReducedMotionOverride = true;
            try
            {
                var appResources = System.Windows.Application.Current!.Resources;
                var auditVm = provider.GetRequiredService<AuditViewModel>();
                auditVm.LoadData();

                Assert.NotEmpty(auditVm.AuditEvents);
                Assert.NotEmpty(auditVm.EmployeeSummaries);
                Assert.NotEmpty(auditVm.CriticalEvents);

                var auditView = new AuditView { DataContext = auditVm };

                foreach (var isDark in new[] { false, true })
                {
                    ThemeService.ApplyPalette(appResources, isDark);

                    // Activity Log + search query + date preset filter chips + detail drawer
                    auditVm.SelectActivityLogTabCommand.Execute(null);
                    auditVm.SearchQuery = "Venta";
                    auditVm.ApplyDatePresetCommand.Execute("Today");
                    auditVm.SelectedAuditEvent = auditVm.AuditEvents.FirstOrDefault();
                    Assert.True(auditVm.HasSearchQuery);
                    Assert.True(auditVm.HasActiveFilters);
                    MeasureAndLayout(auditView, width: 1280, height: 800);
                    MeasureAndLayout(auditView, width: 960, height: 700);

                    auditVm.ClearFiltersCommand.Execute(null);
                    auditVm.SelectedAuditEvent = auditVm.AuditEvents.FirstOrDefault();
                    Assert.True(auditVm.IsDetailDrawerOpen);
                    MeasureAndLayout(auditView, width: 1280, height: 800);

                    // By Employee tab
                    auditVm.SelectByEmployeeTabCommand.Execute(null);
                    MeasureAndLayout(auditView, width: 1280, height: 800);
                    MeasureAndLayout(auditView, width: 960, height: 700);

                    // Critical Operations tab with detail drawer
                    auditVm.SelectCriticalOperationsTabCommand.Execute(null);
                    auditVm.SelectedAuditEvent = auditVm.CriticalEvents.FirstOrDefault();
                    MeasureAndLayout(auditView, width: 1280, height: 800);
                    MeasureAndLayout(auditView, width: 960, height: 700);

                    // Cash Closures tab
                    auditVm.SelectCashClosuresTabCommand.Execute(null);
                    MeasureAndLayout(auditView, width: 1280, height: 800);
                    MeasureAndLayout(auditView, width: 960, height: 700);

                    auditVm.CloseDetailDrawerCommand.Execute(null);
                }

                // Verify surface hierarchy and WCAG AA >= 4.5:1 contrast across both Light and Dark themes.
                static Color BrushColor(ResourceDictionary r, string key) =>
                    Assert.IsType<SolidColorBrush>(r[key]).Color;

                foreach (var isDark in new[] { false, true })
                {
                    ThemeService.ApplyPalette(appResources, isDark);
                    var themeLabel = isDark ? "Dark" : "Light";

                    var surface = BrushColor(appResources, "SurfaceWhiteBrush");
                    var pearl50 = BrushColor(appResources, "Pearl50Brush");
                    var pearl100 = BrushColor(appResources, "Pearl100Brush");
                    var appBg = Assert.IsType<LinearGradientBrush>(appResources["AppBackgroundBrush"]).GradientStops[0].Color;
                    var sidebarBg = Assert.IsType<LinearGradientBrush>(appResources["SidebarBackgroundBrush"]).GradientStops[0].Color;

                    if (!isDark)
                        Assert.NotEqual(Color.FromRgb(0xFF, 0xFF, 0xFF), surface);

                    Assert.NotEqual(surface, appBg);
                    Assert.NotEqual(surface, pearl50);
                    if (!isDark)
                        Assert.NotEqual(appBg, sidebarBg);

                    var aaPairs = new (string Name, Color Fg, Color Bg)[]
                    {
                        ("TextPrimary / SurfaceWhite", BrushColor(appResources, "TextPrimaryBrush"), surface),
                        ("TextPrimary / Sidebar", BrushColor(appResources, "TextPrimaryBrush"), sidebarBg),
                        ("TextSecondary / SurfaceWhite", BrushColor(appResources, "TextSecondaryBrush"), surface),
                        ("Stone600 / SurfaceWhite", BrushColor(appResources, "Stone600Brush"), surface),
                        ("Stone600 / Pearl100", BrushColor(appResources, "Stone600Brush"), pearl100),
                        ("Stone600 / Sidebar", BrushColor(appResources, "Stone600Brush"), sidebarBg),
                        ("TextMuted / SurfaceWhite", BrushColor(appResources, "TextMutedBrush"), surface),
                        ("TextSubtle / SurfaceWhite", BrushColor(appResources, "TextSubtleBrush"), surface),
                        ("Warm700 / Warm100", BrushColor(appResources, "Warm700Brush"), BrushColor(appResources, "Warm100Brush")),
                        ("OnAccent / PrimaryAction", BrushColor(appResources, "OnAccentBrush"), BrushColor(appResources, "PrimaryActionBrush")),
                        ("SuccessText / SuccessBg", BrushColor(appResources, "SuccessTextBrush"), BrushColor(appResources, "SuccessBgBrush")),
                        ("WarningText / WarningBg", BrushColor(appResources, "WarningTextBrush"), BrushColor(appResources, "WarningBgBrush")),
                        ("DangerText / DangerBg", BrushColor(appResources, "DangerTextBrush"), BrushColor(appResources, "DangerBgBrush")),
                        ("AuditReversalText / AuditReversalRowBg", BrushColor(appResources, "AuditReversalTextBrush"), BrushColor(appResources, "AuditReversalRowBgBrush")),
                        ("AuditCancelText / AuditCancelRowBg", BrushColor(appResources, "AuditCancelTextBrush"), BrushColor(appResources, "AuditCancelRowBgBrush"))
                    };

                    foreach (var (name, fg, bg) in aaPairs)
                    {
                        var ratio = ComputeWcagContrastRatio(fg, bg);
                        Assert.True(ratio >= 4.5, $"[{themeLabel}] {name} contrast ratio {ratio:F2}:1 failed WCAG AA (4.5:1 minimum).");
                    }
                }
            }
            finally
            {
                ThemeService.ApplyPalette(System.Windows.Application.Current!.Resources, isDark: false);
                AnimationHelper.ReducedMotionOverride = previousReducedMotion;
            }
        });
    }

    private static double ComputeWcagContrastRatio(Color c1, Color c2)
    {
        static double Channel(byte b)
        {
            var s = b / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        static double Luminance(Color c) =>
            0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);

        var l1 = Luminance(c1);
        var l2 = Luminance(c2);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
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

    private static void SaveVisualSnapshotIfRequested(
        FrameworkElement element,
        int width,
        int height,
        string fileName,
        ResourceDictionary resources,
        bool isWindow = false)
    {
        var outputDir = Environment.GetEnvironmentVariable("STOCKFLOW_VISUAL_SNAPSHOT_DIR");
        if (string.IsNullOrWhiteSpace(outputDir))
            return;

        Directory.CreateDirectory(outputDir);
        var bg = resources["AppBackgroundBrush"] as Brush ?? Brushes.White;

        FrameworkElement target;
        Window? sourceWindow = null;
        object? originalContent = null;
        if (isWindow && element is Window win && win.Content is FrameworkElement winChild)
        {
            sourceWindow = win;
            originalContent = win.Content;
            win.Content = null;
            target = new Border
            {
                Width = width,
                Background = bg,
                DataContext = win.DataContext,
                Child = winChild
            };
            if (win.SizeToContent == SizeToContent.Height)
            {
                target.Measure(new Size(width, double.PositiveInfinity));
                height = (int)Math.Ceiling(Math.Max(height, target.DesiredSize.Height));
            }
            else
            {
                target.Height = height;
                target.Measure(new Size(width, height));
            }

            target.Arrange(new Rect(0, 0, width, height));
            target.UpdateLayout();
        }
        else
        {
            target = new Border
            {
                Width = width,
                Height = height,
                Background = bg,
                Padding = new Thickness(24, 20, 24, 20),
                Child = element
            };
            target.Measure(new Size(width, height));
            target.Arrange(new Rect(0, 0, width, height));
            target.UpdateLayout();
        }

        try
        {
            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(target);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(outputDir, fileName));
            encoder.Save(fs);
        }
        finally
        {
            if (target is Border host)
                host.Child = null;
            if (sourceWindow != null)
                sourceWindow.Content = originalContent;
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
        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 1020304050", "Cliente Prueba", 10_000m);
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
