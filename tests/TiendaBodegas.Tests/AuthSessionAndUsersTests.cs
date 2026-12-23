using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Tests for role permissions, user management rules, role-restricted navigation,
/// and logout/session-switch state isolation across ViewModels.
/// </summary>
public class AuthSessionAndUsersTests : IDisposable
{
    private readonly string _tempDirectory;

    public AuthSessionAndUsersTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasAuthSessionTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies the role permission matrix: administrators access everything, sellers only operational areas.
    /// </summary>
    [Fact]
    public void RolePermissions_RestrictSellerToOperationalAreas()
    {
        foreach (var area in Enum.GetValues<AccessArea>())
            Assert.True(RolePermissions.CanAccess(UserRole.Administrator, area));

        Assert.True(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Dashboard));
        Assert.True(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Inventory));
        Assert.True(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Sales));
        Assert.False(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Suppliers));
        Assert.False(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Reports));
        Assert.False(RolePermissions.CanAccess(UserRole.Seller, AccessArea.Settings));
    }

    /// <summary>
    /// Verifies administrators manage users while guarding self-deactivation, the last administrator, and non-admin access.
    /// </summary>
    [Fact]
    public void UserManagement_EnforcesAdministratorRulesAndGuards()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Administrador", "clave123");
        var seller = users.CreateUser("ventas", "María Ventas", "venta123", UserRole.Seller);

        Assert.Equal(2, users.GetUsers().Count);
        Assert.Throws<InvalidOperationException>(() => users.CreateUser("VENTAS", "Duplicado", "venta123", UserRole.Seller));

        Assert.Throws<InvalidOperationException>(() => users.SetActive(admin.Id, false));

        users.SetActive(seller.Id, false);
        auth.Logout();
        Assert.Contains("desactivada", Assert.Throws<InvalidOperationException>(() => auth.Login("ventas", "venta123")).Message);

        auth.Login("admin", "clave123");
        users.SetActive(seller.Id, true);
        users.ResetPassword(seller.Id, "nueva-clave1");
        auth.Logout();

        Assert.Throws<InvalidOperationException>(() => auth.Login("ventas", "venta123"));
        auth.Login("ventas", "nueva-clave1");

        Assert.Throws<InvalidOperationException>(() => users.GetUsers());
        Assert.Throws<InvalidOperationException>(() => users.CreateUser("otro", "Otro", "clave123", UserRole.Seller));
    }

    /// <summary>
    /// Verifies only the sole employer can hold the Administrator role and self-deactivation is blocked.
    /// </summary>
    [Fact]
    public void UserManagement_EnforcesSingleEmployerAdminAndPreventsSelfDeactivation()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Administrador", "clave123");

        Assert.Throws<InvalidOperationException>(() =>
            users.CreateUser("admin2", "Segundo", "clave123", UserRole.Administrator));

        Assert.Throws<InvalidOperationException>(() => users.SetActive(admin.Id, false));
        Assert.Single(users.GetUsers());
    }

    /// <summary>
    /// Verifies <see cref="UserManagementViewModel"/> creates users, toggles state, and reports errors.
    /// </summary>
    [Fact]
    public void UserManagementViewModel_CreatesTogglesAndReportsErrors()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Administrador", "clave123");

        var vm = provider.GetRequiredService<UserManagementViewModel>();
        vm.LoadData();
        Assert.Single(vm.Users);
        Assert.True(vm.Users[0].IsCurrent);
        Assert.False(vm.Users[0].CanToggle);

        vm.NewUsername = "ventas";
        vm.NewDisplayName = "Ventas";
        vm.NewPassword = "corta";
        vm.CreateUserCommand.Execute(null);
        Assert.True(vm.IsErrorMessage);
        Assert.Single(vm.Users);

        vm.NewPassword = "venta123";
        vm.CreateUserCommand.Execute(null);
        Assert.False(vm.IsErrorMessage);
        Assert.Equal(2, vm.Users.Count);
        Assert.Equal(string.Empty, vm.NewUsername);

        var seller = vm.Users.First(u => u.Username == "ventas");
        vm.ToggleActiveCommand.Execute(seller);
        Assert.False(vm.Users.First(u => u.Username == "ventas").IsActive);

        vm.ResetPasswordText = "x";
        vm.ResetPasswordCommand.Execute(seller);
        Assert.True(vm.IsErrorMessage);
    }

    /// <summary>
    /// Verifies employees cannot open suppliers, reports, or settings from the shell while the employer can.
    /// </summary>
    [Fact]
    public void MainViewModel_RestrictsNavigationByRole()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        auth.RegisterInitialAdministrator("admin", "Administrador", "clave123");
        users.CreateUser("ventas", "María Ventas", "venta123", UserRole.Seller);

        var main = provider.GetRequiredService<MainViewModel>();
        main.StartSession();
        Assert.Equal("Administrador", main.CurrentUserName);
        Assert.Equal("Propietario titular", main.CurrentUserRole);
        Assert.True(main.HasDistinctUserRole);
        Assert.Contains("Abrir ajustes", main.UserHeaderTooltip);
        Assert.True(main.CanAccessSettings);

        main.ShowSettingsCommand.Execute(null);
        var settingsVm = Assert.IsType<SettingsViewModel>(main.CurrentViewModel);
        Assert.NotNull(settingsVm.Users);
        Assert.Equal(2, settingsVm.Users!.Users.Count);

        auth.Logout();
        auth.Login("ventas", "venta123");
        main.StartSession();

        Assert.Equal("María Ventas", main.CurrentUserName);
        Assert.Equal("Empleado", main.CurrentUserRole);
        Assert.True(main.HasDistinctUserRole);
        Assert.Equal("María Ventas (Empleado)", main.UserHeaderTooltip);
        Assert.False(main.CanAccessSuppliers);
        Assert.False(main.CanAccessReports);
        Assert.False(main.CanAccessSettings);
        Assert.IsType<InventoryViewModel>(main.CurrentViewModel);

        main.ShowSuppliersCommand.Execute(null);
        main.ShowReportsCommand.Execute(null);
        main.ShowSettingsCommand.Execute(null);
        Assert.IsType<InventoryViewModel>(main.CurrentViewModel);

        main.ShowSalesCommand.Execute(null);
        Assert.IsType<MovementsViewModel>(main.CurrentViewModel);
    }

    /// <summary>
    /// Regression test for AUD-030: logging out and switching to a seller session must clear plaintext password buffers,
    /// recovery keys, admin-only collections, and residual search filters from all singleton ViewModels.
    /// </summary>
    [Fact]
    public void MainViewModel_LogoutAndSessionSwitch_ClearsSensitivePasswordsAdminDataAndFilters()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var userService = provider.GetRequiredService<IUserService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Admin Principal", "ClaveAdmin123");
        Assert.NotNull(admin);
        userService.CreateUser("cajero1", "Cajero Turno", "ClaveCajero123", UserRole.Seller);

        var supplier = catalog.CreateSupplier("Proveedor Uno", "prov@test.local", "Alimentos");
        var product = catalog.CreateProduct("Leche 1L", "LEC-030", "Alimentos", supplier.Id, 2m, 4m);
        inventory.RegisterEntry(product.Id, 10, "Ingreso admin");

        var mainVm = provider.GetRequiredService<MainViewModel>();
        var settingsVm = provider.GetRequiredService<SettingsViewModel>();
        var suppliersVm = provider.GetRequiredService<SuppliersViewModel>();
        var auditVm = provider.GetRequiredService<AuditViewModel>();
        var reportsVm = provider.GetRequiredService<ReportsViewModel>();
        var movementsVm = provider.GetRequiredService<MovementsViewModel>();
        var inventoryVm = provider.GetRequiredService<InventoryViewModel>();

        mainVm.StartSession();
        mainVm.ShowSuppliersCommand.Execute(null);
        mainVm.ShowAuditCommand.Execute(null);
        mainVm.ShowReportsCommand.Execute(null);
        mainVm.ShowSalesCommand.Execute(null);
        mainVm.ShowSettingsCommand.Execute(null);

        var usersVm = Assert.IsType<UserManagementViewModel>(settingsVm.Users);
        usersVm.NewUsername = "temporal";
        usersVm.NewDisplayName = "Temporal";
        usersVm.NewPassword = "PasswordSecreta1";
        usersVm.ResetPasswordText = "ResetSecreta2";
        usersVm.GeneratedRecoveryKey = "ABCD-EFGH-IJKL-MNOP";
        suppliersVm.SearchText = "Proveedor";
        auditVm.SearchQuery = "Leche";
        movementsVm.SearchText = "Ingreso";
        inventoryVm.SearchText = "LEC-030";

        Assert.NotEmpty(usersVm.Users);
        Assert.NotEmpty(suppliersVm.Suppliers);
        Assert.NotEmpty(movementsVm.Movements);

        mainVm.LogoutCommand.Execute(null);

        Assert.Equal(string.Empty, usersVm.NewUsername);
        Assert.Equal(string.Empty, usersVm.NewDisplayName);
        Assert.Equal(string.Empty, usersVm.NewPassword);
        Assert.Equal(string.Empty, usersVm.ResetPasswordText);
        Assert.Equal(string.Empty, usersVm.GeneratedRecoveryKey);
        Assert.Empty(usersVm.Users);
        Assert.Empty(suppliersVm.Suppliers);
        Assert.Empty(auditVm.AuditEvents);
        Assert.Empty(reportsVm.LowRotationItems);
        Assert.Empty(movementsVm.Movements);
        Assert.Equal(string.Empty, suppliersVm.SearchText);
        Assert.Equal(string.Empty, auditVm.SearchQuery);
        Assert.Equal(string.Empty, movementsVm.SearchText);
        Assert.Equal(string.Empty, inventoryVm.SearchText);

        // Switch to Seller session and verify clean start with zero retained admin data or filters.
        var seller = auth.Login("cajero1", "ClaveCajero123");
        Assert.NotNull(seller);
        mainVm.StartSession();

        Assert.False(mainVm.CanAccessSettings);
        Assert.False(mainVm.CanAccessSuppliers);
        Assert.False(mainVm.CanAccessAudit);
        Assert.Equal(string.Empty, inventoryVm.SearchText);
        Assert.Equal(string.Empty, usersVm.NewPassword);
        Assert.Empty(usersVm.Users);
        Assert.Empty(suppliersVm.Suppliers);
        Assert.Empty(auditVm.AuditEvents);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
