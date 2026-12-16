using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Tests for master recovery key hashing, anti-enumeration, persistent lockout, single-use rotation,
/// recovery window resources, and accessible login/recovery UI flows.
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class AuthRecoveryTests : IDisposable
{
    private readonly string _tempDirectory;

    public AuthRecoveryTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasAuthRecoveryTests_" + Guid.NewGuid().ToString("N"));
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
    /// Verifies the <see cref="UI.Views.LoginWindow"/> XAML resource compiles and loads its ViewModel cleanly on an STA thread.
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
        Assert.Equal("Configuración inicial", setupVm.Title);
        Assert.DoesNotContain("—", setupVm.Subtitle);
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
        setupVm.RecoveryKeyAcknowledged = true;
        setupVm.CompleteRecoveryKeyRevealCommand.Execute(null);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.Logout();

        var loginVm = provider.GetRequiredService<LoginViewModel>();
        Assert.DoesNotContain("—", loginVm.WindowTitle);
        Assert.Equal("Iniciar sesión", loginVm.Title);
        Assert.Equal("Accede a tu cuenta.", loginVm.Subtitle);

        loginVm.OpenRecoveryCommand.Execute(null);
        Assert.DoesNotContain("—", loginVm.WindowTitle);
        Assert.Equal("Recuperar acceso del empleador", loginVm.Title);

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
}
