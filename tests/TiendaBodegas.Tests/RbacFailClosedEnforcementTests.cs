using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Security regression tests verifying AUD-005: complete RBAC enforcement across Application and Infrastructure
/// services, strict fail-closed behavior after Logout (CurrentUser == null), employee-scoped movement and QR reads,
/// and safe separation of visual theme toggles from administrative business settings.
/// </summary>
public sealed class RbacFailClosedEnforcementTests : IDisposable
{
    private readonly string _tempDirectory;

    public RbacFailClosedEnforcementTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud005Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public async Task SellerRole_BlockedFromAdminServices_ScopedToOwnMovementsAndQr_AndCanToggleTheme()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var backups = provider.GetRequiredService<IDatabaseBackupService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();
        var qrCode = provider.GetRequiredService<IQrCodeService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Empleador", "admin123");
        users.CreateUser("vendedor", "Camila Ventas", "venta123", UserRole.Seller);

        var product = catalog.GetAllProducts().First();
        inventory.RegisterMovement(new StockMovementRequest(product.Id, MovementType.Exit, 1, "Venta admin"));
        var adminSale = inventory.GetMovementDetails().First(m => m.PerformedByGuid == admin.UserGuid && m.MovementType == MovementType.Exit);
        var adminSaleQr = qrCode.CreateMovementTicketQr(adminSale).Payload;

        var order = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Cliente Envío",
            "Calle 10 #20-30",
            DispatchPaymentMethod.CashOnDelivery));
        dispatches.ApproveDispatch(order.Id);

        var credit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Cartera",
            50m,
            "Saldo",
            CustomerDocument: "1020304050"));

        // Switch to Seller session.
        auth.Logout();
        var seller = auth.Login("vendedor", "venta123");

        // 1. Settings business mutations blocked, while visual theme toggle succeeds.
        Assert.Throws<InvalidOperationException>(() => settings.UpdateSettings("Hack", "USD", 5));
        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.UpdateSettingsAsync("Hack", "COP", 5));

        var themeUpdated = settings.UpdateThemeMode(ThemeModes.Dark);
        Assert.Equal(ThemeModes.Dark, themeUpdated.ThemeMode);
        Assert.Equal("Almacén Central", themeUpdated.BusinessName);

        // 2. Backups blocked for Seller.
        var backupPath = Path.Combine(_tempDirectory, "seller_backup.db");
        Assert.Throws<InvalidOperationException>(() => backups.CreateBackup(backupPath));
        Assert.Throws<InvalidOperationException>(() => backups.RestoreBackup(backupPath));

        // 3. Catalog mutations and Suppliers directory blocked for Seller.
        Assert.Throws<InvalidOperationException>(() => catalog.GetAllSuppliers());
        Assert.Throws<InvalidOperationException>(() => catalog.CreateProduct("P", "SKU-X", "Cat", null, 1m, 2m));
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(product.Id));
        Assert.Throws<InvalidOperationException>(() => catalog.CreateSupplier("Prov", "a@b.c", "Cat"));

        // 4. Reports, modifications, and legacy direct dispatch blocked for Seller.
        Assert.Throws<InvalidOperationException>(() => inventory.GetCategoryValuationReport());
        Assert.Throws<InvalidOperationException>(() => inventory.GetLowRotationProducts());
        Assert.Throws<InvalidOperationException>(() => inventory.GetProductModifications());
        Assert.Throws<InvalidOperationException>(() => inventory.RegisterDispatch(product.Id, 1, "Dest", "Dir"));

        // 5. Dispatch approval/stop/ticket/return, credit cancel, and employee audit blocked for Seller.
        Assert.Throws<InvalidOperationException>(() => dispatches.BuildTicketDto(order.Id));
        Assert.Throws<InvalidOperationException>(() => dispatches.StopDispatch(order.Id, "Intento"));
        Assert.Throws<InvalidOperationException>(() => credits.CancelCredit(credit.Id, "Intento"));
        Assert.Throws<InvalidOperationException>(() => audit.GetEmployeeAuditSummaries());
        Assert.Throws<InvalidOperationException>(() => audit.ExportAuditPackageJson());

        // 6. Seller can record own sale, sees ONLY own movements (even passing admin GUID or null filter),
        //    and QrScannerManager prevents reading Admin's receipt while allowing Seller's own receipt.
        inventory.RegisterMovement(new StockMovementRequest(product.Id, MovementType.Exit, 1, "Venta vendedor"));
        var sellerMovementsUnfiltered = inventory.GetMovementDetails(null).ToList();
        Assert.Single(sellerMovementsUnfiltered);
        Assert.All(sellerMovementsUnfiltered, m => Assert.Equal(seller.UserGuid, m.PerformedByGuid));

        var tryingAdminFilter = inventory.GetMovementDetails(new StockMovementFilter(PerformedByGuid: admin.UserGuid)).ToList();
        Assert.Empty(tryingAdminFilter);

        var adminQrResolution = qrScanner.ResolveScannedText(adminSaleQr);
        Assert.Equal(QrScanResultKind.NotFound, adminQrResolution.Kind);

        var sellerSaleQr = qrCode.CreateMovementTicketQr(sellerMovementsUnfiltered[0]).Payload;
        var sellerQrResolution = qrScanner.ResolveScannedText(sellerSaleQr);
        Assert.True(sellerQrResolution.IsAuthentic);
        Assert.Equal(QrScanResultKind.Movement, sellerQrResolution.Kind);

        // 7. InventoryViewModel loads cleanly for Seller without calling GetAllSuppliers().
        var invVm = provider.GetRequiredService<InventoryViewModel>();
        invVm.LoadData();
        Assert.False(invVm.CanManageCatalog);
        Assert.True(invVm.SupplierFilters.Count > 1);
    }

    [Fact]
    public async Task AfterLogout_AllPrivilegedServicesAndViewModelsFailClosed_WhileLoginThemeToggleWorks()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var backups = provider.GetRequiredService<IDatabaseBackupService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();

        auth.RegisterInitialAdministrator("admin", "Empleador", "admin123");
        var product = catalog.GetAllProducts().First();
        var order = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Cliente",
            "Calle 1 #2-3",
            DispatchPaymentMethod.CashOnDelivery));
        var credit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente",
            50m,
            "Saldo",
            CustomerDocument: "1020304050"));

        // Sign out: CurrentUser is now null while store has configured users (HasAnyUser == true).
        auth.Logout();
        Assert.Null(auth.CurrentUser);
        Assert.True(auth.HasAnyUser());

        // Every privileged service call MUST fail closed.
        Assert.Throws<InvalidOperationException>(() => settings.UpdateSettings("Hack", "USD", 5));
        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.UpdateSettingsAsync("Hack", "COP", 5));
        Assert.Throws<InvalidOperationException>(() => backups.CreateBackup(Path.Combine(_tempDirectory, "unauth.db")));
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(product.Id));
        Assert.Throws<InvalidOperationException>(() => catalog.GetAllSuppliers());
        Assert.Throws<InvalidOperationException>(() => dispatches.ApproveDispatch(order.Id));
        Assert.Throws<InvalidOperationException>(() => dispatches.BuildTicketDto(order.Id));
        Assert.Throws<InvalidOperationException>(() => credits.CancelCredit(credit.Id, "Sin sesión"));
        Assert.Throws<InvalidOperationException>(() => audit.ExportAuditPackageJson());
        Assert.Throws<InvalidOperationException>(() => inventory.GetCategoryValuationReport());
        Assert.Throws<InvalidOperationException>(() => inventory.GetMovementDetails());

        // Pre-login visual theme toggle still works safely.
        var loginVm = provider.GetRequiredService<LoginViewModel>();
        var beforeDark = loginVm.IsDarkTheme;
        loginVm.ToggleThemeCommand.Execute(null);
        Assert.NotEqual(beforeDark, loginVm.IsDarkTheme);

        // ViewModels fail closed when CurrentUser == null on an initialized store.
        var invVm = provider.GetRequiredService<InventoryViewModel>();
        invVm.LoadData();
        Assert.False(invVm.CanManageCatalog);

        var dispVm = provider.GetRequiredService<DispatchesViewModel>();
        dispVm.LoadData();
        Assert.False(dispVm.CanManageDispatches);

        var credVm = provider.GetRequiredService<StoreCreditsViewModel>();
        credVm.LoadData();
        Assert.False(credVm.CanCancelCredits);

        var qrVm = new QrScannerViewModel(
            provider.GetRequiredService<IQrScannerService>(),
            provider.GetRequiredService<IDialogService>(),
            authService: auth);
        Assert.False(qrVm.CanManageDispatches);

        var mainVm = provider.GetRequiredService<MainViewModel>();
        mainVm.StartSession();
        Assert.False(mainVm.CanAccessSuppliers);
        Assert.False(mainVm.CanAccessAudit);
        Assert.False(mainVm.CanAccessReports);
        Assert.False(mainVm.CanAccessSettings);
    }

    [Fact]
    public void SellerRole_CannotAccessRestrictedNavigationUserAdministrationOrPrivilegedActions()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();
        var qrCode = provider.GetRequiredService<IQrCodeService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Empleador", "AdminPass123");
        var seller = users.CreateUser("empleado1", "Sofía Empleada", "Empleado123", UserRole.Seller);

        var supplier = catalog.GetAllSuppliers().First();
        var product = catalog.GetAllProducts().First();

        var pendingOrder = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Cliente Pendiente",
            "Calle 1 #10-20",
            DispatchPaymentMethod.CashOnDelivery));
        var approvedOrder = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Cliente Aprobado",
            "Calle 2 #20-30",
            DispatchPaymentMethod.CashOnDelivery));
        dispatches.ApproveDispatch(approvedOrder.Id);

        var credit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Cartera",
            100m,
            "Compra fiada",
            CustomerDocument: "1020304050"));
        var payment = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            credit.Id,
            25m,
            PaymentMethodType.Cash));

        var pendingQrPayload = qrCode.CreateDispatchConfirmationQr(pendingOrder).Payload;
        var approvedQrPayload = qrCode.CreateDispatchConfirmationQr(approvedOrder).Payload;

        // Verify explicit role permission matrix for Seller.
        Assert.True(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Dashboard));
        Assert.True(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Inventory));
        Assert.True(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Sales));
        Assert.True(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Dispatches));
        Assert.True(RolePermissions.CanAccess(UserRole.Seller, AccessArea.StoreCredits));
        Assert.False(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Suppliers));
        Assert.False(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Audit));
        Assert.False(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Reports));
        Assert.False(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Settings));

        // Sign in as existing employee (Seller).
        auth.Logout();
        auth.Login("empleado1", "Empleado123");

        // 1. User administration and recovery key endpoints must be blocked for Seller.
        Assert.Throws<InvalidOperationException>(() => users.GetUsers());
        Assert.Throws<InvalidOperationException>(() => users.CreateUser("intruder", "Intruso", "Pass1234", UserRole.Seller));
        Assert.Throws<InvalidOperationException>(() => users.SetActive(admin.Id, false));
        Assert.Throws<InvalidOperationException>(() => users.ResetPassword(admin.Id, "HackPass123"));
        Assert.Throws<InvalidOperationException>(() => users.HasAdminRecoveryKey());
        Assert.Throws<InvalidOperationException>(() => users.RotateAdminRecoveryKey());

        // 2. Catalog edits and supplier mutations must be blocked for Seller.
        Assert.Throws<InvalidOperationException>(() => catalog.UpdateProduct(
            product.Id, product.Name, product.SKU, product.Category, product.SupplierId, product.PurchasePrice, product.SalePrice + 1m, product.MinStock));
        Assert.Throws<InvalidOperationException>(() => catalog.UpdateSupplier(
            supplier.Id, supplier.Name, supplier.Contact, supplier.MainCategory, supplier.Status, supplier.Code));
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteSupplier(supplier.Id));

        // 3. Dispatch approval/dispatch/stop/return must be blocked for Seller.
        Assert.Throws<InvalidOperationException>(() => dispatches.ApproveDispatch(pendingOrder.Id));
        Assert.Throws<InvalidOperationException>(() => dispatches.MarkDispatched(approvedOrder.Id));
        Assert.Throws<InvalidOperationException>(() => dispatches.StopDispatch(pendingOrder.Id, "No autorizado"));
        Assert.Throws<InvalidOperationException>(() => dispatches.ReturnDispatch(approvedOrder.Id, "No autorizado"));

        // 4. Store credit reversal/cancellation and audit events must be blocked for Seller, while installment payment is allowed.
        Assert.Throws<InvalidOperationException>(() => credits.ReversePayment(new ReverseStoreCreditPaymentRequest(credit.Id, payment.Id, "Intento empleado")));
        Assert.Throws<InvalidOperationException>(() => credits.CancelCredit(credit.Id, "Intento empleado"));
        Assert.Throws<InvalidOperationException>(() => audit.GetEmployeeAuditEvents());

        var allowedPayment = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            credit.Id,
            15m,
            PaymentMethodType.Cash));
        Assert.Equal(seller.UserGuid, allowedPayment.ReceivedByGuid);

        // 5. MainViewModel blocks navigation to Suppliers, Audit, Reports, and Settings while allowing Dashboard/Inventory/Sales/Dispatches/StoreCredits.
        var mainVm = provider.GetRequiredService<MainViewModel>();
        mainVm.StartSession();
        Assert.False(mainVm.CanAccessSuppliers);
        Assert.False(mainVm.CanAccessAudit);
        Assert.False(mainVm.CanAccessReports);
        Assert.False(mainVm.CanAccessSettings);

        mainVm.ShowSuppliersCommand.Execute(null);
        Assert.IsNotType<SuppliersViewModel>(mainVm.CurrentViewModel);

        mainVm.ShowAuditCommand.Execute(null);
        Assert.IsNotType<AuditViewModel>(mainVm.CurrentViewModel);

        mainVm.ShowReportsCommand.Execute(null);
        Assert.IsNotType<ReportsViewModel>(mainVm.CurrentViewModel);

        mainVm.ShowSettingsCommand.Execute(null);
        Assert.IsNotType<SettingsViewModel>(mainVm.CurrentViewModel);

        mainVm.ShowInventoryCommand.Execute(null);
        Assert.IsType<InventoryViewModel>(mainVm.CurrentViewModel);
        mainVm.ShowSalesCommand.Execute(null);
        Assert.IsType<MovementsViewModel>(mainVm.CurrentViewModel);
        mainVm.ShowDispatchesCommand.Execute(null);
        Assert.IsType<DispatchesViewModel>(mainVm.CurrentViewModel);
        mainVm.ShowStoreCreditsCommand.Execute(null);
        Assert.IsType<StoreCreditsViewModel>(mainVm.CurrentViewModel);

        // 6. Operational ViewModels expose read/limited capabilities only (no admin approvals or cancellations).
        var dispVm = provider.GetRequiredService<DispatchesViewModel>();
        dispVm.LoadData();
        Assert.False(dispVm.CanManageDispatches);

        var credVm = provider.GetRequiredService<StoreCreditsViewModel>();
        credVm.LoadData();
        Assert.False(credVm.CanCancelCredits);

        var qrVm = new QrScannerViewModel(
            provider.GetRequiredService<IQrScannerService>(),
            provider.GetRequiredService<IDialogService>(),
            dispatchService: dispatches,
            authService: auth);
        Assert.False(qrVm.CanManageDispatches);

        qrVm.ScannedInputText = pendingQrPayload;
        qrVm.ScanTextCommand.Execute(null);
        Assert.True(qrVm.CurrentResult!.IsAuthentic);
        Assert.False(qrVm.CanApproveDispatch);

        qrVm.ScannedInputText = approvedQrPayload;
        qrVm.ScanTextCommand.Execute(null);
        Assert.True(qrVm.CurrentResult!.IsAuthentic);
        Assert.False(qrVm.CanMarkDispatchSent);
    }

    private ServiceProvider BuildServiceProvider()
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
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempDirectory))
                Directory.Delete(_tempDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
