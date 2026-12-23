using System.IO;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Tests for PBKDF2 password hashing, initial administrator registration, sign-in validation,
/// setup retry resilience, and <see cref="PasswordBoxHelper"/> binding behavior.
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class AuthLoginAndRegistrationTests : IDisposable
{
    private readonly string _tempDirectory;

    public AuthLoginAndRegistrationTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasAuthLoginTests_" + Guid.NewGuid().ToString("N"));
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
    /// Verifies the schema migrates to versions 1–3 and persists users through SQLite.
    /// </summary>
    [Fact]
    public void SchemaMigrator_AppliesThemeAndUsersMigrations()
    {
        using var provider = BuildProvider();
        var context = provider.GetRequiredService<SqliteDataContext>();
        context.InitializeSchema();

        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25 }, SqliteSchemaMigrator.GetAppliedVersions(context));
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
}
