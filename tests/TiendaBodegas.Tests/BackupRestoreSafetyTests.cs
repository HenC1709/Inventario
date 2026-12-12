using System.Data.Common;
using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests for AUD-010 covering full integrity and foreign-key validation,
/// isolated staging migration before overwriting live data, automatic pre-restore rollback,
/// AuthManager session revalidation on restore, and DbException capture in SettingsViewModel.
/// </summary>
public sealed class BackupRestoreSafetyTests : IDisposable
{
    private readonly string _tempDirectory;

    public BackupRestoreSafetyTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud010Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void RestoreBackup_WhenCandidateFailsForeignKeyCheck_RejectsBeforeTouchingLiveDatabase()
    {
        var liveDir = Path.Combine(_tempDirectory, "live-fk");
        var badBackup = Path.Combine(_tempDirectory, "orphan-fk.db");

        using var provider = BuildProvider(liveDir);
        var auth = provider.GetRequiredService<IAuthService>();
        var backupService = provider.GetRequiredService<IDatabaseBackupService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        auth.RegisterInitialAdministrator("admin", "Admin", "admin123");

        backupService.CreateBackup(badBackup);

        // Corrupt the backup with a broken foreign key while PRAGMA foreign_keys is off.
        using (var conn = new SqliteConnection($"Data Source={badBackup};Pooling=false"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA foreign_keys = OFF;
                INSERT INTO Products (Name, SKU, Category, SupplierId, PurchasePrice, SalePrice, MinStock)
                VALUES ('Orphan', 'ORP-999', 'Test', 99999, '10', '20', 1);
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        settings.UpdateSettings("Tienda Viva Intacta", "USD", 10);

        var ex = Assert.Throws<InvalidOperationException>(() => backupService.RestoreBackup(badBackup));
        Assert.Contains("integridad referencial", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Tienda Viva Intacta", settings.GetSettings().BusinessName);
    }

    [Fact]
    public void RestoreBackup_WhenCandidateFailsStagingMigration_LeavesLiveDatabaseIntact()
    {
        var liveDir = Path.Combine(_tempDirectory, "live-staging");
        var brokenMigrationBackup = Path.Combine(_tempDirectory, "broken-v2.db");

        using var provider = BuildProvider(liveDir);
        var auth = provider.GetRequiredService<IAuthService>();
        var backupService = provider.GetRequiredService<IDatabaseBackupService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        auth.RegisterInitialAdministrator("admin", "Admin", "admin123");

        settings.UpdateSettings("Bodega Producción Segura", "USD", 12);

        // Build a backup at SchemaVersion 1 where Settings already has ThemeMode so Migration v2 fails.
        using (var conn = new SqliteConnection($"Data Source={brokenMigrationBackup};Pooling=false"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE SchemaVersions (Version INTEGER PRIMARY KEY, Description TEXT NOT NULL, AppliedAtUtc TEXT NOT NULL);
                INSERT INTO SchemaVersions (Version, Description, AppliedAtUtc) VALUES (1, 'v1', '2026-01-01T00:00:00Z');
                CREATE TABLE Suppliers (Id INTEGER PRIMARY KEY AUTOINCREMENT, Code TEXT NOT NULL UNIQUE, Name TEXT NOT NULL, Contact TEXT NOT NULL, MainCategory TEXT NOT NULL, Status INTEGER NOT NULL);
                CREATE TABLE Products (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, SKU TEXT NOT NULL UNIQUE, Category TEXT NOT NULL, SupplierId INTEGER NULL, PurchasePrice TEXT NOT NULL, SalePrice TEXT NOT NULL, MinStock INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE StockMovements (Id INTEGER PRIMARY KEY AUTOINCREMENT, Date TEXT NOT NULL, ProductId INTEGER NOT NULL, Quantity INTEGER NOT NULL, MovementType INTEGER NOT NULL, Notes TEXT NOT NULL DEFAULT '');
                CREATE TABLE Settings (Id INTEGER PRIMARY KEY, BusinessName TEXT NOT NULL, CurrencyCode TEXT NOT NULL, DefaultLowStockThreshold INTEGER NOT NULL, ThemeMode TEXT NOT NULL DEFAULT 'Light');
                INSERT INTO Settings (Id, BusinessName, CurrencyCode, DefaultLowStockThreshold, ThemeMode) VALUES (1, 'Backup Roto', 'USD', 5, 'Light');
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var ex = Assert.Throws<InvalidOperationException>(() => backupService.RestoreBackup(brokenMigrationBackup));
        Assert.Contains("migrarse", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Live database must remain completely untouched.
        Assert.Equal("Bodega Producción Segura", settings.GetSettings().BusinessName);
    }

    [Fact]
    public void RestoreBackup_WhenLiveWriteFailsAfterBackupCopy_AutomaticallyRollsBackFromPreRestore()
    {
        var liveDir = Path.Combine(_tempDirectory, "live-rollback");
        var sourceBackup = Path.Combine(_tempDirectory, "source-other.db");

        using var provider = BuildProvider(liveDir);
        var auth = provider.GetRequiredService<IAuthService>();
        var context = provider.GetRequiredService<SqliteDataContext>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var logger = provider.GetRequiredService<IAppLogger>();
        auth.RegisterInitialAdministrator("admin", "Admin", "admin123");

        // Create a valid backup with "Estado Respaldo".
        settings.UpdateSettings("Estado Respaldo", "USD", 5);
        var normalBackup = new SqliteBackupService(context, logger, auth);
        normalBackup.CreateBackup(sourceBackup);

        // Mutate live DB to "Estado Vivo Actual".
        settings.UpdateSettings("Estado Vivo Actual", "USD", 15);
        Assert.Equal("Estado Vivo Actual", settings.GetSettings().BusinessName);

        // Inject a SQLite failure after live overwrite to verify automatic rollback from pre-restore backup.
        var failingRestoreService = new SqliteBackupService(
            context,
            logger,
            auth,
            liveRestoreHook: _ => throw new SqliteException("simulated I/O failure on live overwrite", 14));

        var ex = Assert.Throws<InvalidOperationException>(() => failingRestoreService.RestoreBackup(sourceBackup));
        Assert.Contains("respaldo previo", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Automatic rollback must have restored "Estado Vivo Actual".
        Assert.Equal("Estado Vivo Actual", settings.GetSettings().BusinessName);
    }

    [Fact]
    public void RestoreBackup_RevalidatesActiveSession_LogsOutForeignUserAndRefreshesMatchingUser()
    {
        var dirA = Path.Combine(_tempDirectory, "install-a");
        var dirB = Path.Combine(_tempDirectory, "install-b");
        var backupA = Path.Combine(_tempDirectory, "backup-a.db");
        var backupB = Path.Combine(_tempDirectory, "backup-b.db");

        using var providerB = BuildProvider(dirB);
        var authB = providerB.GetRequiredService<IAuthService>();
        authB.RegisterInitialAdministrator("admin", "Dueño Instalación B", "clave123");
        providerB.GetRequiredService<IDatabaseBackupService>().CreateBackup(backupB);

        using var providerA = BuildProvider(dirA);
        var authA = providerA.GetRequiredService<IAuthService>();
        var backupServiceA = providerA.GetRequiredService<IDatabaseBackupService>();
        var mainVmA = providerA.GetRequiredService<MainViewModel>();
        var adminA = authA.RegisterInitialAdministrator("admin", "Dueño Instalación A", "clave123");
        mainVmA.StartSession();

        // Save backup A with same user GUID, then restore backup A -> session stays active and synced.
        backupServiceA.CreateBackup(backupA);
        var logoutCount = 0;
        mainVmA.LogoutRequested += () => logoutCount++;

        backupServiceA.RestoreBackup(backupA);
        Assert.NotNull(authA.CurrentUser);
        Assert.Equal(adminA.UserGuid, authA.CurrentUser!.UserGuid);
        Assert.Equal(0, logoutCount);

        // Restore backup B (different UserGuid) -> AuthManager clears CurrentUser and MainViewModel requests re-login.
        backupServiceA.RestoreBackup(backupB);
        Assert.Null(authA.CurrentUser);
        Assert.Equal(1, logoutCount);
    }

    [Fact]
    public void SettingsViewModel_CreateAndRestoreBackup_CapturesDbExceptionWithoutCrashing()
    {
        var liveDir = Path.Combine(_tempDirectory, "vm-dbex");
        using var provider = BuildProvider(liveDir);
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var exchangeService = provider.GetRequiredService<IExchangeRateService>();
        var logger = provider.GetRequiredService<IAppLogger>();

        var dialogStub = new BackupDialogStub
        {
            NextSavePath = Path.Combine(_tempDirectory, "out.db"),
            NextOpenPath = Path.Combine(_tempDirectory, "in.db"),
            ConfirmResult = true
        };

        var vm = new SettingsViewModel(
            settingsService,
            exchangeService,
            new ThrowingDbBackupService(),
            dialogStub,
            logger);

        vm.CreateBackupCommand.Execute(null);
        Assert.True(vm.IsErrorMessage);
        Assert.Contains("No se pudo crear", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        vm.RestoreBackupCommand.Execute(null);
        Assert.True(vm.IsErrorMessage);
        Assert.Contains("No se pudo restaurar", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    private static ServiceProvider BuildProvider(string dataDir)
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(dataDir);
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);
        return provider;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempDirectory))
                Directory.Delete(_tempDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FakeDbException : DbException
    {
        public FakeDbException(string message) : base(message) { }
    }

    private sealed class ThrowingDbBackupService : IDatabaseBackupService
    {
        public string ActiveDataDirectory => string.Empty;
        public string ActiveDatabasePath => string.Empty;
        public event Action? DatabaseRestored { add { } remove { } }

        public void CreateBackup(string destinationFilePath) => throw new FakeDbException("sqlite disk I/O error");
        public void RestoreBackup(string sourceFilePath) => throw new FakeDbException("sqlite database disk image is malformed");
    }

    private sealed class BackupDialogStub : IDialogService
    {
        public string? NextSavePath { get; set; }
        public string? NextOpenPath { get; set; }
        public bool ConfirmResult { get; set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => ConfirmResult;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => NextSavePath;
        public string? ShowOpenFileDialog(string filter) => NextOpenPath;
    }
}
