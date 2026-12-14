using System.IO;
using System.IO.Packaging;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views;
using TiendaBodegas.UI.Views.Controls;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Tests for the dark-mode theme (E2) and local authentication, roles, and user management (E4).
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class AuthAndThemeTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary data directory for each test run.
    /// </summary>
    public AuthAndThemeTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasAuthTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies PBKDF2 hashes are salted, verifiable, and reject wrong or malformed inputs.
    /// </summary>
    [Fact]
    public void Pbkdf2PasswordHasher_HashesWithSaltAndVerifiesCorrectly()
    {
        var hasher = new Pbkdf2PasswordHasher(iterations: 1_000);

        var first = hasher.Hash("secreto123");
        var second = hasher.Hash("secreto123");

        Assert.NotEqual(first, second);
        Assert.StartsWith("PBKDF2$1000$", first);
        Assert.True(hasher.Verify("secreto123", first));
        Assert.False(hasher.Verify("otra-clave", first));
        Assert.False(hasher.Verify("secreto123", "no-es-un-hash"));
        Assert.False(hasher.Verify("secreto123", "PBKDF2$x$$"));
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
    /// Verifies the schema migrates to versions 1–3 and persists users through SQLite.
    /// </summary>
    [Fact]
    public void SchemaMigrator_AppliesThemeAndUsersMigrations()
    {
        using var provider = BuildProvider();
        var context = provider.GetRequiredService<SqliteDataContext>();
        context.InitializeSchema();

        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24 }, SqliteSchemaMigrator.GetAppliedVersions(context));
    }

    /// <summary>
    /// Verifies first-run setup, duplicate-setup rejection, login success/failure, and session state.
    /// </summary>
    [Fact]
    public void AuthManager_SetupLoginAndLogout_ManageSession()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();

        Assert.False(auth.HasAnyUser());

        var admin = auth.RegisterInitialAdministrator("admin", "Administrador", "clave123");
        Assert.True(admin.Id > 0);
        Assert.Equal(UserRole.Administrator, admin.Role);
        Assert.Same(admin, auth.CurrentUser);
        Assert.StartsWith("PBKDF2$", admin.PasswordHash);
        Assert.DoesNotContain("clave123", admin.PasswordHash);

        Assert.Throws<InvalidOperationException>(() => auth.RegisterInitialAdministrator("otro", "Otro", "clave123"));

        auth.Logout();
        Assert.Null(auth.CurrentUser);

        Assert.Equal("Usuario o contraseña incorrectos.",
            Assert.Throws<InvalidOperationException>(() => auth.Login("admin", "mala")).Message);
        Assert.Throws<InvalidOperationException>(() => auth.Login("fantasma", "clave123"));

        var logged = auth.Login("ADMIN", "clave123");
        Assert.Equal(admin.Id, logged.Id);
        Assert.Equal(admin.Id, auth.CurrentUser?.Id);
    }

    /// <summary>
    /// Verifies credential validation rules for username, display name, and password length.
    /// </summary>
    [Fact]
    public void AuthManager_ValidatesCredentialRules()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();

        Assert.Throws<InvalidOperationException>(() => auth.RegisterInitialAdministrator("a", "Admin", "clave123"));
        Assert.Throws<InvalidOperationException>(() => auth.RegisterInitialAdministrator("admin", " ", "clave123"));
        Assert.Throws<InvalidOperationException>(() => auth.RegisterInitialAdministrator("admin", "Admin", "123"));
        Assert.False(auth.HasAnyUser());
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
    /// Verifies <see cref="LoginViewModel"/> switches between employer setup (with currency persistence)
    /// and sign-in modes, remembers the last username, and surfaces validation errors.
    /// </summary>
    [Fact]
    public async Task LoginViewModel_SetupThenLogin_HandlesCurrencyValidationAndSuccess()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var setupVm = provider.GetRequiredService<LoginViewModel>();
        Assert.True(setupVm.IsSetupMode);
        Assert.False(setupVm.IsLoginMode);
        Assert.Equal("Finalizar configuración y crear Empleador", setupVm.SubmitText);
        Assert.Contains("Todos los derechos reservados", setupVm.CopyrightPrimaryText);

        bool? closeResult = null;
        setupVm.RequestClose += result => closeResult = result;

        setupVm.Username = "admin";
        setupVm.DisplayName = "Henry";
        setupVm.SelectCurrencyCommand.Execute("EUR");
        Assert.Equal("EUR", setupVm.SelectedCurrencyCode);

        setupVm.Password = "clave123";
        setupVm.ConfirmPassword = "distinta";
        Assert.True(setupVm.PasswordsMismatch);
        await setupVm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Las contraseñas no coinciden.", setupVm.ErrorMessage);
        Assert.True(setupVm.HasError);
        Assert.Null(closeResult);

        setupVm.Password = "clave123";
        setupVm.ConfirmPassword = "clave123";
        Assert.True(setupVm.PasswordsMatch);
        Assert.True(setupVm.HasMinPasswordLength);
        await setupVm.SubmitCommand.ExecuteAsync(null);
        Assert.True(setupVm.IsRecoveryKeyRevealMode);
        Assert.False(string.IsNullOrWhiteSpace(setupVm.GeneratedRecoveryKey));
        Assert.Null(closeResult);

        setupVm.CompleteRecoveryKeyRevealCommand.Execute(null);
        Assert.True(setupVm.HasError);
        Assert.Null(closeResult);

        setupVm.RecoveryKeyAcknowledged = true;
        setupVm.CompleteRecoveryKeyRevealCommand.Execute(null);
        Assert.True(closeResult);
        Assert.Equal(string.Empty, setupVm.GeneratedRecoveryKey);

        var settings = provider.GetRequiredService<ISettingsService>().GetSettings();
        Assert.Equal("EUR", settings.CurrencyCode);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.Logout();

        var loginVm = provider.GetRequiredService<LoginViewModel>();
        Assert.False(loginVm.IsSetupMode);
        Assert.True(loginVm.IsLoginMode);
        Assert.Equal("admin", loginVm.Username);

        bool? loginResult = null;
        loginVm.RequestClose += result => loginResult = result;
        loginVm.Password = "incorrecta";
        await loginVm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Usuario o contraseña incorrectos.", loginVm.ErrorMessage);
        Assert.Null(loginResult);

        loginVm.RememberUsername = false;
        loginVm.Password = "clave123";
        await loginVm.SubmitCommand.ExecuteAsync(null);
        Assert.True(loginResult);
        Assert.Equal(string.Empty, loginVm.ErrorMessage);
        Assert.Null(auth.GetRememberedUsername());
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
        Assert.Equal("Administrador", main.CurrentUserRole);
        Assert.False(main.HasDistinctUserRole);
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
    /// Verifies high-entropy master recovery keys are stored only as PBKDF2 hashes, never write <c>recovery-code.txt</c>,
    /// prevent account/role enumeration, enforce persistent lockout across restarts, rotate on use, and respect RBAC.
    /// </summary>
    [Fact]
    public void MasterRecoveryKey_EnforcesHashStorageAntiEnumerationLockoutAndSingleUseRotation()
    {
        using var provider = BuildProvider();
        var userRepo = provider.GetRequiredService<IUserRepository>();
        var hasher = provider.GetRequiredService<IPasswordHasher>();
        var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);

        var legacyRecoveryPath = Path.Combine(_tempDirectory, "recovery-code.txt");
        Directory.CreateDirectory(_tempDirectory);
        File.WriteAllText(legacyRecoveryPath, "legacy plaintext code");

        var auth = new AuthManager(userRepo, hasher, _tempDirectory, () => now);
        Assert.False(File.Exists(legacyRecoveryPath));

        var admin = auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        var initialKey = auth.ConsumePendingRecoveryKey();
        Assert.NotNull(initialKey);
        Assert.Matches(@"^[A-HJ-NP-Z2-9]{4}(-[A-HJ-NP-Z2-9]{4}){6}$", initialKey);
        Assert.Null(auth.ConsumePendingRecoveryKey());
        Assert.False(File.Exists(legacyRecoveryPath));

        var persistedAdmin = userRepo.GetByUsername("admin")!;
        Assert.True(persistedAdmin.HasRecoveryKey);
        Assert.NotEqual(initialKey, persistedAdmin.RecoveryKeyHash);
        Assert.StartsWith("PBKDF2$", persistedAdmin.RecoveryKeyHash, StringComparison.Ordinal);

        auth.CreateUser("empleado1", "Empleado Uno", "emp12345", UserRole.Seller);
        auth.Logout();

        // Unauthenticated and seller callers cannot inspect or rotate the employer recovery key.
        Assert.Throws<InvalidOperationException>(() => auth.HasAdminRecoveryKey());
        Assert.Throws<InvalidOperationException>(() => auth.RotateAdminRecoveryKey());
        auth.Login("empleado1", "emp12345");
        Assert.Throws<InvalidOperationException>(() => auth.HasAdminRecoveryKey());
        Assert.Throws<InvalidOperationException>(() => auth.RotateAdminRecoveryKey());
        auth.Logout();

        // Identical generic failure message for seller, unknown user, and wrong key (no user/role enumeration).
        var sellerErr = Assert.Throws<InvalidOperationException>(() =>
            auth.ResetAdminPasswordWithRecoveryKey("empleado1", initialKey!, "nuevaClave123"));
        var unknownErr = Assert.Throws<InvalidOperationException>(() =>
            auth.ResetAdminPasswordWithRecoveryKey("noexiste", initialKey!, "nuevaClave123"));
        var wrongKeyErr = Assert.Throws<InvalidOperationException>(() =>
            auth.ResetAdminPasswordWithRecoveryKey("admin", "AAAA-BBBB-CCCC-DDDD-EEEE-FFFF-GGGG", "nuevaClave123"));
        Assert.Equal(sellerErr.Message, unknownErr.Message);
        Assert.Equal(unknownErr.Message, wrongKeyErr.Message);

        // Two more failures trigger persistent 15-minute lockout across a fresh AuthManager instance.
        Assert.Throws<InvalidOperationException>(() =>
            auth.ResetAdminPasswordWithRecoveryKey("admin", "XXXX-YYYY-ZZZZ-2222-3333-4444-5555", "nuevaClave123"));
        Assert.Throws<InvalidOperationException>(() =>
            auth.ResetAdminPasswordWithRecoveryKey("admin", "XXXX-YYYY-ZZZZ-2222-3333-4444-6666", "nuevaClave123"));

        var restartedAuth = new AuthManager(userRepo, hasher, _tempDirectory, () => now);
        var lockedAdminErr = Assert.Throws<InvalidOperationException>(() =>
            restartedAuth.ResetAdminPasswordWithRecoveryKey("admin", initialKey!, "nuevaClave123"));
        var lockedUnknownErr = Assert.Throws<InvalidOperationException>(() =>
            restartedAuth.ResetAdminPasswordWithRecoveryKey("otro_usuario", initialKey!, "nuevaClave123"));
        Assert.Contains("Demasiados intentos", lockedAdminErr.Message, StringComparison.Ordinal);
        Assert.Equal(lockedAdminErr.Message, lockedUnknownErr.Message);

        // After cooldown expires, recovery succeeds with normalized key (lowercase, no dashes) and rotates the key.
        now = now.AddMinutes(16);
        var normalizedInput = initialKey!.Replace("-", string.Empty).ToLowerInvariant();
        var rotatedKey = restartedAuth.ResetAdminPasswordWithRecoveryKey("admin", normalizedInput, "nuevaClave123");
        Assert.Matches(@"^[A-HJ-NP-Z2-9]{4}(-[A-HJ-NP-Z2-9]{4}){6}$", rotatedKey);
        Assert.NotEqual(initialKey, rotatedKey);
        Assert.False(File.Exists(legacyRecoveryPath));

        // Old key cannot be replayed; new password works; administrator can rotate key from Settings.
        Assert.Throws<InvalidOperationException>(() =>
            restartedAuth.ResetAdminPasswordWithRecoveryKey("admin", initialKey!, "otraClave999"));
        Assert.Throws<InvalidOperationException>(() => restartedAuth.Login("admin", "clave123"));
        var logged = restartedAuth.Login("admin", "nuevaClave123");
        Assert.Equal("admin", logged.Username);
        Assert.True(restartedAuth.HasAdminRecoveryKey());

        var manuallyRotated = restartedAuth.RotateAdminRecoveryKey();
        Assert.NotEqual(rotatedKey, manuallyRotated);
        restartedAuth.Logout();
        Assert.Throws<InvalidOperationException>(() =>
            restartedAuth.ResetAdminPasswordWithRecoveryKey("admin", rotatedKey, "claveFinal123"));

        // Deactivated administrator cannot be reactivated through recovery.
        var deactivatedAdmin = userRepo.GetById(admin.Id)!;
        deactivatedAdmin.SetActive(false);
        userRepo.Update(deactivatedAdmin);
        var inactiveErr = Assert.Throws<InvalidOperationException>(() =>
            restartedAuth.ResetAdminPasswordWithRecoveryKey("admin", manuallyRotated, "claveFinal123"));
        Assert.Equal(wrongKeyErr.Message, inactiveErr.Message);
        Assert.False(userRepo.GetById(admin.Id)!.IsActive);
    }

    /// <summary>
    /// Verifies <see cref="PasswordBoxHelper"/> updates bound ViewModel properties even when they start as empty strings.
    /// </summary>
    [Fact]
    public void PasswordBoxHelper_UpdatesViewModelPropertyWhenInitialValueIsEmpty()
    {
        Exception? threadException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                using var provider = BuildProvider();
                var vm = provider.GetRequiredService<LoginViewModel>();
                Assert.Equal(string.Empty, vm.Password);

                var box = new PasswordBox();
                box.SetBinding(PasswordBoxHelper.BoundPasswordProperty, new Binding(nameof(LoginViewModel.Password))
                {
                    Source = vm,
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                });

                Assert.True(PasswordBoxHelper.GetIsEmpty(box));
                box.Password = "clave123";

                Assert.False(PasswordBoxHelper.GetIsEmpty(box));
                Assert.Equal("clave123", vm.Password);
                Assert.True(vm.HasMinPasswordLength);
                Assert.Equal("✓ 8 car.", vm.PasswordLengthCaption);

                box.Password = string.Empty;
                Assert.True(PasswordBoxHelper.GetIsEmpty(box));
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (threadException != null)
            throw threadException;
    }

    /// <summary>
    /// Verifies <see cref="ModernDateSelector"/> loads cleanly on an STA thread, selects dates, and clears to null.
    /// </summary>
    [Fact]
    public void ModernDateSelector_LoadsSelectsAndClearsOnStaThread()
    {
        Exception? threadException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                WpfTestResources.EnsurePackAndResourceAssembly();

                var selector = new ModernDateSelector { Placeholder = "Seleccionar" };
                Assert.Null(selector.SelectedDate);

                var target = new DateTime(2026, 11, 15);
                selector.SelectedDate = target;
                Assert.Equal(target, selector.SelectedDate);

                selector.SelectedDate = null;
                Assert.Null(selector.SelectedDate);
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (threadException != null)
            throw threadException;
    }

    /// <summary>
    /// Verifies quick dark/light theme toggles in both <see cref="MainViewModel"/> and <see cref="LoginViewModel"/>
    /// persist changes and keep <see cref="SettingsViewModel"/> synchronized.
    /// </summary>
    [Fact]
    public void QuickThemeToggle_UpdatesPersistedThemeAndSyncsSettingsViewModel()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var settings = provider.GetRequiredService<ISettingsService>();
        var main = provider.GetRequiredService<MainViewModel>();
        var settingsVm = provider.GetRequiredService<SettingsViewModel>();
        var loginVm = provider.GetRequiredService<LoginViewModel>();

        Assert.False(main.IsDarkTheme);
        Assert.Equal("Modo oscuro", main.ThemeToggleText);
        Assert.Equal("Cambiar a modo oscuro", main.ThemeToggleTooltip);
        Assert.Equal(ThemeModes.Light, settingsVm.SelectedThemeMode);

        main.ToggleThemeCommand.Execute(null);
        Assert.True(main.IsDarkTheme);
        Assert.Equal("Modo claro", main.ThemeToggleText);
        Assert.Equal("Cambiar a modo claro", main.ThemeToggleTooltip);
        Assert.True(loginVm.IsDarkTheme);
        Assert.Equal(ThemeModes.Dark, settings.GetSettings().ThemeMode);
        Assert.Equal(ThemeModes.Dark, settingsVm.SelectedThemeMode);

        loginVm.ToggleThemeCommand.Execute(null);
        Assert.False(main.IsDarkTheme);
        Assert.Equal(ThemeModes.Light, settings.GetSettings().ThemeMode);
        Assert.Equal(ThemeModes.Light, settingsVm.SelectedThemeMode);
    }

    /// <summary>
    /// Verifies <see cref="ToastService"/> caps simultaneous items at 3, supports manual dismissal,
    /// and auto-dismisses notifications after their configured duration.
    /// </summary>
    [Fact]
    public async Task ToastService_ShowsAutoDismissesAndCapsActiveQueue()
    {
        using var service = new ToastService();

        var first = service.Show("Primero", ToastKind.Success, duration: TimeSpan.FromSeconds(10));
        service.Show("Segundo", ToastKind.Info, duration: TimeSpan.FromSeconds(10));
        service.Show("Tercero", ToastKind.Error, duration: TimeSpan.FromSeconds(10));
        var fourth = service.Show("Cuarto", ToastKind.Success, duration: TimeSpan.FromSeconds(10));

        Assert.Equal(3, service.Toasts.Count);
        Assert.DoesNotContain(first, service.Toasts);
        Assert.Contains(fourth, service.Toasts);
        Assert.Equal("Operación completada", fourth.Title);

        service.Dismiss(fourth);
        Assert.Equal(2, service.Toasts.Count);

        var dismissed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ToastItem? transient = null;
        service.Toasts.CollectionChanged += (_, args) =>
        {
            if (transient != null
                && args.OldItems != null
                && args.OldItems.Contains(transient))
            {
                dismissed.TrySetResult();
            }
        };

        transient = service.Show("Temporal", ToastKind.Success, duration: TimeSpan.FromMilliseconds(40));
        Assert.Contains(transient, service.Toasts);

        var completed = await Task.WhenAny(dismissed.Task, Task.Delay(TimeSpan.FromSeconds(3)));
        Assert.Same(dismissed.Task, completed);
        Assert.DoesNotContain(transient, service.Toasts);
    }

    /// <summary>
    /// Verifies <see cref="MainViewModel"/> exposes location context (business, section, description, currency)
    /// and forwards section status messages and theme toggles as floating toast notifications.
    /// </summary>
    [Fact]
    public void MainViewModel_LocationContextAndStatusToasts_UpdateAcrossNavigationAndActions()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var main = provider.GetRequiredService<MainViewModel>();
        var settingsVm = provider.GetRequiredService<SettingsViewModel>();
        var reportsVm = provider.GetRequiredService<ReportsViewModel>();

        Assert.Equal("Inventario", main.CurrentSectionTitle);
        Assert.Contains("Catálogo", main.CurrentSectionDescription);
        Assert.Equal("Almacén Central", main.CurrentBusinessName);
        Assert.Equal("USD", main.CurrentCurrencyCode);

        main.ShowDashboardCommand.Execute(null);
        Assert.Equal("Dashboard", main.CurrentSectionTitle);
        Assert.Contains("Resumen", main.CurrentSectionDescription);

        main.ShowSalesCommand.Execute(null);
        Assert.Equal("Ventas", main.CurrentSectionTitle);
        Assert.Contains("Historial", main.CurrentSectionDescription);

        main.ToggleThemeCommand.Execute(null);
        Assert.Contains(main.Toasts, t => t.IsInfo && t.Message.Contains("Modo oscuro"));

        reportsVm.GenerateLowRotationReportCommand.Execute(null);
        Assert.Contains(main.Toasts, t => t.IsSuccess && t.Title == "Reportes");

        settingsVm.BusinessName = "Tienda Norte";
        settingsVm.SaveSettingsCommand.Execute(null);
        Assert.Equal("Tienda Norte", main.CurrentBusinessName);
        Assert.Contains(main.Toasts, t => t.IsSuccess && t.Title == "Ajustes");
    }

    /// <summary>
    /// Verifies the <see cref="LoginWindow"/> XAML resource compiles and loads its ViewModel cleanly on an STA thread.
    /// </summary>
    [Fact]
    public void LoginWindow_ResourceAndRecoveryFlow_LoadCleanly()
    {
        Exception? threadException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                WpfTestResources.EnsurePackAndResourceAssembly();

                using var resourceStream = typeof(App).Assembly.GetManifestResourceStream("StockFlow.g.resources");
                Assert.NotNull(resourceStream);
                using var reader = new System.Resources.ResourceReader(resourceStream);
                var hasLoginBaml = reader.Cast<System.Collections.DictionaryEntry>()
                    .Any(entry => string.Equals(entry.Key as string, "views/loginwindow.baml", StringComparison.OrdinalIgnoreCase));
                Assert.True(hasLoginBaml);

                using var provider = BuildProvider();
                var auth = provider.GetRequiredService<IAuthService>();
                auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
                var initialKey = auth.ConsumePendingRecoveryKey();
                Assert.False(string.IsNullOrWhiteSpace(initialKey));
                auth.Logout();

                var exportPath = Path.Combine(_tempDirectory, "clave-exportada.txt");
                var dialogSpy = new RecoveryDialogSpy { SaveFilePath = exportPath };
                var vm = new LoginViewModel(auth, provider.GetRequiredService<ISettingsService>(), dialogSpy);
                vm.Username = "admin";
                vm.OpenRecoveryCommand.Execute(null);
                Assert.True(vm.IsRecoveryMode);
                Assert.True(vm.ShowRecoveryForm);

                vm.RecoveryCode = initialKey!;
                vm.RecoveryNewPassword = "claveNueva99";
                vm.RecoveryConfirmPassword = "claveNueva99";
                vm.ConfirmRecoveryCommand.Execute(null);

                Assert.False(vm.IsRecoveryMode);
                Assert.True(vm.IsRecoveryKeyRevealMode);
                Assert.False(string.IsNullOrWhiteSpace(vm.GeneratedRecoveryKey));
                Assert.NotEqual(initialKey, vm.GeneratedRecoveryKey);
                Assert.DoesNotContain("—", vm.WindowTitle);
                Assert.DoesNotContain("—", vm.Subtitle);

                vm.CopyRecoveryKeyCommand.Execute(null);
                Assert.Equal(vm.GeneratedRecoveryKey, dialogSpy.CopiedText);

                vm.SaveRecoveryKeyToFileCommand.Execute(null);
                Assert.True(File.Exists(exportPath));
                Assert.Contains(vm.GeneratedRecoveryKey, File.ReadAllText(exportPath));
                Assert.DoesNotContain("—", File.ReadAllText(exportPath));

                vm.RecoveryKeyAcknowledged = true;
                vm.CompleteRecoveryKeyRevealCommand.Execute(null);

                Assert.False(vm.IsRecoveryKeyRevealMode);
                Assert.Equal(string.Empty, vm.GeneratedRecoveryKey);
                Assert.False(vm.HasError);
                Assert.True(vm.HasInfo);
                Assert.Equal("admin", auth.Login("admin", "claveNueva99").Username);
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (threadException != null)
            throw threadException;
    }

    /// <summary>
    /// Verifies <see cref="LoginViewModel"/> exposes accessible copy without em dashes,
    /// strength labels, dynamic visibility tooltips, and <see cref="LoginViewModel.ValidationFailed"/>.
    /// </summary>
    [Fact]
    public async Task LoginViewModel_ExposesAccessibleCopyTooltipsStrengthLabelsAndValidationEvent()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var setupVm = provider.GetRequiredService<LoginViewModel>();
        Assert.DoesNotContain("—", setupVm.WindowTitle);
        Assert.Equal("Inicialización del sistema", setupVm.WelcomeTitle);
        Assert.Equal("Mínimo 8 caracteres (letras y números)", setupVm.PasswordStrengthLabel);
        Assert.Equal("Mostrar contraseña", setupVm.PasswordVisibilityTooltip);
        Assert.Equal("Mostrar confirmación", setupVm.ConfirmPasswordVisibilityTooltip);

        setupVm.Password = "abc";
        Assert.Equal("Fortaleza: débil", setupVm.PasswordStrengthLabel);
        setupVm.Password = "abcdefgh";
        Assert.Equal("Fortaleza: aceptable", setupVm.PasswordStrengthLabel);
        setupVm.Password = "abcdefg1";
        Assert.Equal("Fortaleza: buena", setupVm.PasswordStrengthLabel);
        setupVm.Password = "Abcdefg1";
        Assert.Equal("Fortaleza: fuerte", setupVm.PasswordStrengthLabel);

        setupVm.TogglePasswordVisibilityCommand.Execute(null);
        setupVm.ToggleConfirmPasswordVisibilityCommand.Execute(null);
        Assert.Equal("Ocultar contraseña", setupVm.PasswordVisibilityTooltip);
        Assert.Equal("Ocultar confirmación", setupVm.ConfirmPasswordVisibilityTooltip);

        var validationFailures = 0;
        setupVm.ValidationFailed += () => validationFailures++;
        setupVm.Username = "admin";
        setupVm.DisplayName = "Henry";
        setupVm.ConfirmPassword = "distinta";
        await setupVm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(1, validationFailures);

        setupVm.ConfirmPassword = setupVm.Password;
        await setupVm.SubmitCommand.ExecuteAsync(null);
        Assert.True(setupVm.IsRecoveryKeyRevealMode);
        Assert.DoesNotContain("—", setupVm.WindowTitle);
        Assert.DoesNotContain("—", setupVm.Subtitle);
        Assert.DoesNotContain("—", setupVm.WelcomeMessage);
        setupVm.RecoveryKeyAcknowledged = true;
        setupVm.CompleteRecoveryKeyRevealCommand.Execute(null);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.Logout();

        var loginVm = provider.GetRequiredService<LoginViewModel>();
        Assert.DoesNotContain("—", loginVm.WindowTitle);
        Assert.Equal("Bienvenido a StockFlow", loginVm.WelcomeTitle);

        loginVm.OpenRecoveryCommand.Execute(null);
        Assert.DoesNotContain("—", loginVm.WindowTitle);
        Assert.Equal("Verificación de titularidad", loginVm.WelcomeTitle);

        // Verify administrator rotation and hide flow inside UserManagementViewModel.
        auth.Login("admin", "Abcdefg1");
        var dialogSpy = new RecoveryDialogSpy { ConfirmResult = true };
        var usersVm = new UserManagementViewModel(
            provider.GetRequiredService<IUserService>(),
            auth,
            dialogSpy);
        usersVm.LoadData();
        Assert.True(usersVm.HasAdminRecoveryKey);
        Assert.Equal("Configurada", usersVm.RecoveryKeyStatusLabel);
        usersVm.RotateRecoveryKeyCommand.Execute(null);
        Assert.True(usersVm.HasGeneratedRecoveryKey);
        usersVm.CopyGeneratedRecoveryKeyCommand.Execute(null);
        Assert.Equal(usersVm.GeneratedRecoveryKey, dialogSpy.CopiedText);
        usersVm.DismissGeneratedRecoveryKeyCommand.Execute(null);
        Assert.False(usersVm.HasGeneratedRecoveryKey);
    }

    /// <summary>
    /// Verifies <see cref="AnimationHelper"/> executes entrance, directional, feedback,
    /// scale, and exit helpers cleanly in both full-motion and reduced-motion modes.
    /// </summary>
    [Fact]
    public void AnimationHelper_ExecutesTransitionsAndRespectsReducedMotionOnStaThread()
    {
        Exception? threadException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                var panel = new Border();
                var icon = new System.Windows.Shapes.Path();
                var bar = new Border();

                AnimationHelper.ReducedMotionOverride = false;
                AnimationHelper.PlayStaggeredEntrance(panel, delayMs: 40, offsetX: -8, offsetY: 6, durationMs: 120);
                AnimationHelper.PlayDirectionalTransition(panel, offsetX: 12, offsetY: 0, fromOpacity: 0.1, durationMs: 120);
                AnimationHelper.PlayBannerReveal(panel, durationMs: 100);
                AnimationHelper.PlayErrorShake(panel, durationMs: 120);
                AnimationHelper.PlayMicroSwap(icon, fromAngle: -24, durationMs: 100);
                AnimationHelper.AnimateScaleX(bar, 1.0, durationMs: 100);

                var exitCalledWhenHidden = false;
                AnimationHelper.PlayExitTransition(panel, () => exitCalledWhenHidden = true, durationMs: 80);
                Assert.True(exitCalledWhenHidden);

                AnimationHelper.ReducedMotionOverride = true;
                Assert.True(AnimationHelper.ShouldReduceMotion);

                AnimationHelper.PlayStaggeredEntrance(panel, delayMs: 40, offsetX: -8, offsetY: 6, durationMs: 120);
                Assert.Equal(1.0, panel.Opacity);
                var translate = Assert.IsType<TranslateTransform>(panel.RenderTransform);
                Assert.Equal(0.0, translate.X);
                Assert.Equal(0.0, translate.Y);

                AnimationHelper.PlayErrorShake(panel, durationMs: 120);
                Assert.Equal(0.0, translate.X);

                AnimationHelper.PlayMicroSwap(icon, fromAngle: -24, durationMs: 100);
                Assert.Equal(1.0, icon.Opacity);
                var rotate = Assert.IsType<RotateTransform>(icon.RenderTransform);
                Assert.Equal(0.0, rotate.Angle);

                AnimationHelper.AnimateScaleX(bar, 1.0, durationMs: 100);
                var scale = Assert.IsType<ScaleTransform>(bar.RenderTransform);
                Assert.Equal(1.0, scale.ScaleX);

                var exitCalledInReduced = false;
                AnimationHelper.PlayExitTransition(panel, () => exitCalledInReduced = true, durationMs: 80);
                Assert.True(exitCalledInReduced);
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
            finally
            {
                AnimationHelper.ReducedMotionOverride = null;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (threadException != null)
            throw threadException;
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
    /// Verifies the theme preference persists, validates, and resolves dark mode correctly.
    /// </summary>
    [Fact]
    public void Settings_PersistThemeModeAndResolveDarkMode()
    {
        using var provider = BuildProvider();
        var settings = provider.GetRequiredService<ISettingsService>();

        Assert.Equal(ThemeModes.Light, settings.GetSettings().ThemeMode);

        settings.UpdateSettings("Negocio", "USD", 10, "Dark");
        Assert.Equal(ThemeModes.Dark, settings.GetSettings().ThemeMode);

        settings.UpdateSettings("Negocio Renombrado", "USD", 12);
        Assert.Equal(ThemeModes.Dark, settings.GetSettings().ThemeMode);

        Assert.Throws<ArgumentException>(() => settings.UpdateSettings("Negocio", "USD", 10, "Neon"));

        Assert.False(ThemeService.ResolveIsDark("Light"));
        Assert.True(ThemeService.ResolveIsDark("Dark"));
        Assert.True(ThemeService.ResolveIsDark("System", () => true));
        Assert.False(ThemeService.ResolveIsDark("System", () => false));
        Assert.False(ThemeService.ResolveIsDark("???"));
    }

    /// <summary>
    /// Verifies the palette swap mutates brushes in place (even after styles were instantiated) and restores light mode.
    /// </summary>
    [Fact]
    public void ThemeService_ApplyPalette_SwitchesBrushesInPlaceBetweenLightAndDark()
    {
        Exception? threadException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                WpfTestResources.EnsurePackAndResourceAssembly();

                var resources = new ResourceDictionary();
                resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Colors.xaml", UriKind.Absolute)
                });
                resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Controls.xaml", UriKind.Absolute)
                });

                var button = new Button { Style = (Style)resources["PrimaryButtonStyle"], Content = "Prueba" };
                Assert.True(button.ApplyTemplate());
                var textBox = new TextBox { Style = (Style)resources["ModernTextBoxStyle"] };
                Assert.True(textBox.ApplyTemplate());
                var password = new PasswordBox { Style = (Style)resources["ModernPasswordBoxStyle"] };
                Assert.True(password.ApplyTemplate());

                static Color Brush(ResourceDictionary r, string key) => Assert.IsType<SolidColorBrush>(r[key]).Color;

                ThemeService.ApplyPalette(resources, isDark: true);
                Assert.Equal(Color.FromRgb(0x16, 0x20, 0x36), Brush(resources, "SurfaceWhiteBrush"));
                Assert.Equal(Color.FromRgb(0x0E, 0x17, 0x2B), Brush(resources, "Pearl100Brush"));
                Assert.Equal(Color.FromRgb(0x25, 0x63, 0xEB), Brush(resources, "PrimaryActionBrush"));
                Assert.Equal(Color.FromRgb(0xF9, 0x73, 0x16), Brush(resources, "Warm500Brush"));
                var darkGradient = Assert.IsType<LinearGradientBrush>(resources["AppBackgroundBrush"]);
                Assert.Equal(Color.FromRgb(0x09, 0x0F, 0x1D), darkGradient.GradientStops[0].Color);
                Assert.Equal(Color.FromRgb(0xFF, 0xFF, 0xFF), Brush(resources, "OnAccentBrush"));
                Assert.Equal(Color.FromRgb(0x16, 0x20, 0x36), (Color)resources["SurfaceWhiteColor"]);

                ThemeService.ApplyPalette(resources, isDark: false);
                Assert.Equal(Color.FromRgb(0xFF, 0xFF, 0xFF), Brush(resources, "SurfaceWhiteBrush"));
                Assert.Equal(Color.FromRgb(0xF9, 0xF7, 0xF4), Brush(resources, "Pearl100Brush"));
                var lightGradient = Assert.IsType<LinearGradientBrush>(resources["AppBackgroundBrush"]);
                Assert.Equal(Color.FromRgb(0xFD, 0xFC, 0xFB), lightGradient.GradientStops[0].Color);

                // Live elements must follow the palette change through DynamicResource.
                var live = new Border();
                live.SetResourceReference(Border.BackgroundProperty, "SurfaceWhiteBrush");
                live.Resources.MergedDictionaries.Add(resources);
                Assert.Equal(Color.FromRgb(0xFF, 0xFF, 0xFF), ((SolidColorBrush)live.Background).Color);
                ThemeService.ApplyPalette(resources, isDark: true);
                Assert.Equal(Color.FromRgb(0x16, 0x20, 0x36), ((SolidColorBrush)live.Background).Color);
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (threadException != null)
            throw threadException;
    }

    /// <summary>
    /// Regression test for AUD-029: ToastService must never mutate Toasts from a ThreadPool thread
    /// once its WPF Dispatcher has started or finished shutting down.
    /// </summary>
    [Fact]
    public async Task ToastService_DoesNotMutateToastsOffUiThread_WhenDispatcherIsShuttingDown()
    {
        var ready = new ManualResetEventSlim(false);
        System.Windows.Threading.Dispatcher? staDispatcher = null;
        var staThreadId = 0;

        var staThread = new Thread(() =>
        {
            staThreadId = Environment.CurrentManagedThreadId;
            staDispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        ready.Wait();

        var crossThreadMutationDetected = false;
        using var service = new ToastService(() => staDispatcher);
        service.Toasts.CollectionChanged += (_, _) =>
        {
            if (Environment.CurrentManagedThreadId != staThreadId)
                crossThreadMutationDetected = true;
        };

        ToastItem? shown = null;
        staDispatcher!.Invoke(() =>
        {
            shown = service.Show("Cierre seguro", ToastKind.Info, duration: TimeSpan.FromMilliseconds(60));
        });

        Assert.NotNull(shown);
        Assert.Single(service.Toasts);

        // Shut down the STA dispatcher before the 60 ms auto-dismiss timer elapses.
        staDispatcher.InvokeShutdown();
        staThread.Join();

        // Wait past timer expiration and also invoke Dismiss/Clear from a non-UI thread.
        await Task.Delay(180);
        service.Dismiss(shown);
        service.Clear();

        Assert.False(crossThreadMutationDetected);
    }

    /// <summary>
    /// Regression test for AUD-029: if UpdateSettingsAsync fails during initial setup after the administrator
    /// was registered, retrying SubmitAsync must skip re-registering the administrator and complete setup cleanly.
    /// </summary>
    [Fact]
    public async Task LoginViewModel_SetupRetryAfterSettingsFailure_RetriesOnlySettingsAndRevealsRecoveryKey()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var realSettings = provider.GetRequiredService<ISettingsService>();
        var flakySettings = new FailOnceSettingsService(realSettings);

        using var setupVm = new LoginViewModel(auth, flakySettings);
        Assert.True(setupVm.IsSetupMode);

        setupVm.Username = "admin";
        setupVm.DisplayName = "Henry Admin";
        setupVm.Password = "ClaveSegura123";
        setupVm.ConfirmPassword = "ClaveSegura123";
        setupVm.SelectCurrencyCommand.Execute("COP");

        // Attempt 1: administrator is created, then UpdateSettingsAsync fails transiently.
        await setupVm.SubmitAsync();
        Assert.True(auth.HasAnyUser());
        Assert.True(setupVm.HasError);
        Assert.Contains("Fallo transitorio", setupVm.ErrorMessage);
        Assert.False(setupVm.IsRecoveryKeyRevealMode);
        Assert.Equal(1, flakySettings.UpdateCalls);

        // Attempt 2: retries only UpdateSettingsAsync without throwing "Ya existe una cuenta registrada".
        await setupVm.SubmitAsync();
        Assert.False(setupVm.HasError);
        Assert.Equal(2, flakySettings.UpdateCalls);
        Assert.Equal("COP", realSettings.GetSettings().CurrencyCode);
        Assert.True(setupVm.IsRecoveryKeyRevealMode);
        Assert.False(string.IsNullOrWhiteSpace(setupVm.GeneratedRecoveryKey));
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

    /// <summary>
    /// Cleans up the temporary test directory after execution.
    /// </summary>
    public void Dispose()
    {
        SqliteDataContextCleanup();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class RecoveryDialogSpy : IDialogService
    {
        public string? OpenedFilePath { get; private set; }
        public string? CopiedText { get; private set; }
        public string? SaveFilePath { get; set; }
        public bool ConfirmResult { get; set; } = true;
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => ConfirmResult;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => SaveFilePath;
        public void OpenLocalFile(string filePath) => OpenedFilePath = filePath;
        public void CopyTextToClipboard(string text) => CopiedText = text;
    }

    private sealed class FailOnceSettingsService : ISettingsService
    {
        private readonly ISettingsService _inner;
        public int UpdateCalls { get; private set; }

        public FailOnceSettingsService(ISettingsService inner) => _inner = inner;

        public event Action<AppSettings>? SettingsChanged
        {
            add => _inner.SettingsChanged += value;
            remove => _inner.SettingsChanged -= value;
        }

        public AppSettings GetSettings() => _inner.GetSettings();

        public AppSettings UpdateSettings(
            string businessName,
            string currencyCode,
            int defaultLowStockThreshold,
            string? themeMode = null,
            decimal? shippingBaseFee = null,
            decimal? shippingRatePerKm = null,
            decimal? shippingRatePerMinute = null,
            string? enabledPaymentMethods = null,
            decimal? addiCommissionPercent = null,
            decimal? sistecreditoCommissionPercent = null,
            CreditFeeMode? creditFeeMode = null) =>
            _inner.UpdateSettings(
                businessName, currencyCode, defaultLowStockThreshold, themeMode,
                shippingBaseFee, shippingRatePerKm, shippingRatePerMinute,
                enabledPaymentMethods, addiCommissionPercent, sistecreditoCommissionPercent, creditFeeMode);

        public Task<TiendaBodegas.Application.DTOs.SettingsUpdateResult> UpdateSettingsAsync(
            string businessName,
            string currencyCode,
            int defaultLowStockThreshold,
            string? themeMode = null,
            CancellationToken cancellationToken = default,
            decimal? shippingBaseFee = null,
            decimal? shippingRatePerKm = null,
            decimal? shippingRatePerMinute = null,
            string? enabledPaymentMethods = null,
            decimal? addiCommissionPercent = null,
            decimal? sistecreditoCommissionPercent = null,
            CreditFeeMode? creditFeeMode = null,
            bool allowFallbackRate = false)
        {
            UpdateCalls++;
            if (UpdateCalls == 1)
                throw new InvalidOperationException("Fallo transitorio al guardar la moneda inicial.");

            return _inner.UpdateSettingsAsync(
                businessName, currencyCode, defaultLowStockThreshold, themeMode, cancellationToken,
                shippingBaseFee, shippingRatePerKm, shippingRatePerMinute,
                enabledPaymentMethods, addiCommissionPercent, sistecreditoCommissionPercent, creditFeeMode,
                allowFallbackRate);
        }

        public AppSettings UpdateThemeMode(string themeMode) => _inner.UpdateThemeMode(themeMode);
    }

    private static void SqliteDataContextCleanup() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
}
