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

        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, SqliteSchemaMigrator.GetAppliedVersions(context));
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
        users.ResetPassword(seller.Id, "nueva-clave");
        auth.Logout();

        Assert.Throws<InvalidOperationException>(() => auth.Login("ventas", "venta123"));
        auth.Login("ventas", "nueva-clave");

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
        Assert.Contains("Licencia MIT", setupVm.CopyrightPrimaryText);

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
        Assert.True(closeResult);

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
    /// Verifies temporary recovery codes expire after 5 minutes, reject employees,
    /// and reset the employer password when valid while deleting <c>recovery-code.txt</c>.
    /// </summary>
    [Fact]
    public void PasswordRecovery_GeneratesCodeWithFiveMinuteExpiryAndResetsAdminPassword()
    {
        using var provider = BuildProvider();
        var userRepo = provider.GetRequiredService<IUserRepository>();
        var hasher = provider.GetRequiredService<IPasswordHasher>();
        var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);
        var auth = new AuthManager(userRepo, hasher, _tempDirectory, () => now);

        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        auth.CreateUser("empleado1", "Empleado Uno", "emp123", UserRole.Seller);
        auth.Logout();

        Assert.Throws<InvalidOperationException>(() => auth.RequestAdminRecoveryCode("empleado1"));
        Assert.Throws<InvalidOperationException>(() => auth.RequestAdminRecoveryCode("noexiste"));

        var recoveryPath = auth.RequestAdminRecoveryCode("admin");
        Assert.True(File.Exists(recoveryPath));
        var firstCode = ExtractSixDigitCode(File.ReadAllText(recoveryPath));

        now = now.AddMinutes(6);
        Assert.Throws<InvalidOperationException>(() =>
            auth.ResetAdminPasswordWithCode("admin", firstCode, "nuevaClave123"));

        var secondPath = auth.RequestAdminRecoveryCode("admin");
        var secondCode = ExtractSixDigitCode(File.ReadAllText(secondPath));

        Assert.Throws<InvalidOperationException>(() =>
            auth.ResetAdminPasswordWithCode("admin", "000000", "nuevaClave123"));

        auth.ResetAdminPasswordWithCode("admin", secondCode, "nuevaClave123");
        Assert.False(File.Exists(secondPath));

        Assert.Throws<InvalidOperationException>(() => auth.Login("admin", "clave123"));
        var logged = auth.Login("admin", "nuevaClave123");
        Assert.Equal("admin", logged.Username);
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
                if (!UriParser.IsKnownScheme("pack"))
                    _ = PackUriHelper.UriSchemePack;

                System.Windows.Application.ResourceAssembly ??= typeof(App).Assembly;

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

        var transient = service.Show("Temporal", ToastKind.Success, duration: TimeSpan.FromMilliseconds(80));
        Assert.Contains(transient, service.Toasts);

        await Task.Delay(350);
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
                if (!UriParser.IsKnownScheme("pack"))
                    _ = PackUriHelper.UriSchemePack;

                System.Windows.Application.ResourceAssembly ??= typeof(App).Assembly;

                using var resourceStream = typeof(App).Assembly.GetManifestResourceStream("StockFlow.g.resources");
                Assert.NotNull(resourceStream);
                using var reader = new System.Resources.ResourceReader(resourceStream);
                var hasLoginBaml = reader.Cast<System.Collections.DictionaryEntry>()
                    .Any(entry => string.Equals(entry.Key as string, "views/loginwindow.baml", StringComparison.OrdinalIgnoreCase));
                Assert.True(hasLoginBaml);

                using var provider = BuildProvider();
                var auth = provider.GetRequiredService<IAuthService>();
                auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
                auth.Logout();

                var dialogSpy = new RecoveryDialogSpy();
                var vm = new LoginViewModel(auth, provider.GetRequiredService<ISettingsService>(), dialogSpy);
                vm.Username = "admin";
                vm.OpenRecoveryCommand.Execute(null);
                Assert.True(vm.IsRecoveryMode);

                vm.GenerateRecoveryCodeCommand.Execute(null);
                Assert.True(vm.HasRecoveryFile);
                vm.OpenRecoveryFileCommand.Execute(null);
                Assert.Equal(vm.RecoveryFilePath, dialogSpy.OpenedFilePath);

                var code = ExtractSixDigitCode(File.ReadAllText(vm.RecoveryFilePath));
                vm.RecoveryCode = code;
                vm.RecoveryNewPassword = "claveNueva99";
                vm.RecoveryConfirmPassword = "claveNueva99";
                vm.ConfirmRecoveryCommand.Execute(null);

                Assert.False(vm.IsRecoveryMode);
                Assert.False(vm.HasError);
                Assert.True(vm.HasInfo);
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
        Assert.Equal("Mínimo 6 caracteres", setupVm.PasswordStrengthLabel);
        Assert.Equal("Mostrar contraseña", setupVm.PasswordVisibilityTooltip);
        Assert.Equal("Mostrar confirmación", setupVm.ConfirmPasswordVisibilityTooltip);

        setupVm.Password = "abc";
        Assert.Equal("Fortaleza: débil", setupVm.PasswordStrengthLabel);
        setupVm.Password = "abcdef";
        Assert.Equal("Fortaleza: aceptable", setupVm.PasswordStrengthLabel);
        setupVm.Password = "abcde1";
        Assert.Equal("Fortaleza: buena", setupVm.PasswordStrengthLabel);
        setupVm.Password = "Abcde1";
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

        var auth = provider.GetRequiredService<IAuthService>();
        auth.Logout();

        var loginVm = provider.GetRequiredService<LoginViewModel>();
        Assert.DoesNotContain("—", loginVm.WindowTitle);
        Assert.Equal("Bienvenido a StockFlow", loginVm.WelcomeTitle);

        loginVm.OpenRecoveryCommand.Execute(null);
        Assert.DoesNotContain("—", loginVm.WindowTitle);
        Assert.Equal("Verificación de titularidad", loginVm.WelcomeTitle);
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
                if (!UriParser.IsKnownScheme("pack"))
                    _ = PackUriHelper.UriSchemePack;

                System.Windows.Application.ResourceAssembly ??= typeof(App).Assembly;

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
                Assert.Equal(Color.FromRgb(0x23, 0x20, 0x1E), Brush(resources, "SurfaceWhiteBrush"));
                Assert.Equal(Color.FromRgb(0x17, 0x15, 0x13), Brush(resources, "Pearl100Brush"));
                var darkGradient = Assert.IsType<LinearGradientBrush>(resources["AppBackgroundBrush"]);
                Assert.Equal(Color.FromRgb(0x1B, 0x19, 0x17), darkGradient.GradientStops[0].Color);
                Assert.Equal(Color.FromRgb(0xFF, 0xFF, 0xFF), Brush(resources, "OnAccentBrush"));
                Assert.Equal(Color.FromRgb(0x23, 0x20, 0x1E), (Color)resources["SurfaceWhiteColor"]);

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
                Assert.Equal(Color.FromRgb(0x23, 0x20, 0x1E), ((SolidColorBrush)live.Background).Color);            }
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

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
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

    private static string ExtractSixDigitCode(string content)
    {
        var match = Regex.Match(content, @"\b(\d{6})\b");
        Assert.True(match.Success, "No se encontró el código temporal de 6 dígitos en recovery-code.txt.");
        return match.Groups[1].Value;
    }

    private sealed class RecoveryDialogSpy : IDialogService
    {
        public string? OpenedFilePath { get; private set; }
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => false;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
        public void OpenLocalFile(string filePath) => OpenedFilePath = filePath;
    }

    private static void SqliteDataContextCleanup() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
}
