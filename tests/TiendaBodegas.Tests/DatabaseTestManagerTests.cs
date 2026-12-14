using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using StockFlow.TestDbCli;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.UI;
using Xunit;

namespace TiendaBodegas.Tests;

public sealed class DatabaseTestManagerTests : IDisposable
{
    private readonly string _sandboxRoot;
    private readonly string _databasesRoot;
    private readonly string _snapshotsRoot;

    public DatabaseTestManagerTests()
    {
        _sandboxRoot = Path.Combine(Path.GetTempPath(), $"StockFlow_TestDbMgr_{Guid.NewGuid():N}");
        _databasesRoot = Path.Combine(_sandboxRoot, "databases");
        _snapshotsRoot = Path.Combine(_sandboxRoot, "snapshots");
        Directory.CreateDirectory(_databasesRoot);
        Directory.CreateDirectory(_snapshotsRoot);
    }

    [Fact]
    public void ResolveStartupDataDirectory_WithoutFlag_UsesDefaultBehavior()
    {
        var empty = App.ResolveStartupDataDirectory([]);
        Assert.True(empty.IsValid);
        Assert.Null(empty.CustomDataDirectory);

        var otherArgs = App.ResolveStartupDataDirectory(["--some-unrelated-arg"]);
        Assert.True(otherArgs.IsValid);
        Assert.Null(otherArgs.CustomDataDirectory);
    }

    [Fact]
    public void ResolveStartupDataDirectory_WithValidSeparateOrEqualsFlag_NormalizesAbsolutePath()
    {
        var dirA = Path.Combine(_databasesRoot, "valid-a");
        var resSeparate = App.ResolveStartupDataDirectory(["--data-dir", dirA + Path.DirectorySeparatorChar]);
        Assert.True(resSeparate.IsValid);
        Assert.Equal(Path.GetFullPath(dirA), resSeparate.CustomDataDirectory);

        var dirB = Path.Combine(_databasesRoot, "valid-b");
        var resEquals = App.ResolveStartupDataDirectory([$"--data-dir={dirB}"]);
        Assert.True(resEquals.IsValid);
        Assert.Equal(Path.GetFullPath(dirB), resEquals.CustomDataDirectory);
    }

    [Theory]
    [InlineData("--data-dir")]
    [InlineData("--data-dir=")]
    [InlineData("--data-dir=   ")]
    [InlineData("--data-dir=relative\\folder")]
    [InlineData("--data-dir=\\root-relative")]
    [InlineData("--data-dir=C:drive-relative")]
    [InlineData("--data-dir=C:\\")]
    [InlineData("--data-dir:C:\\Temp\\bad")]
    public void ResolveStartupDataDirectory_InvalidIncompleteOrAmbiguousFlag_FailsClosed(string singleArg)
    {
        var res = App.ResolveStartupDataDirectory([singleArg]);
        Assert.False(res.IsValid);
        Assert.Null(res.CustomDataDirectory);
        Assert.False(string.IsNullOrWhiteSpace(res.ErrorMessage));
    }

    [Fact]
    public void ResolveStartupDataDirectory_DuplicateFlagNextFlagOrFilePath_FailsClosed()
    {
        var dirA = Path.Combine(_databasesRoot, "dup-a");
        var dirB = Path.Combine(_databasesRoot, "dup-b");

        var dupSeparate = App.ResolveStartupDataDirectory(["--data-dir", dirA, "--data-dir", dirB]);
        Assert.False(dupSeparate.IsValid);

        var dupMixed = App.ResolveStartupDataDirectory(["--data-dir", dirA, $"--DATA-DIR={dirB}"]);
        Assert.False(dupMixed.IsValid);

        var nextIsFlag = App.ResolveStartupDataDirectory(["--data-dir", "--other-flag"]);
        Assert.False(nextIsFlag.IsValid);

        var existingFile = Path.Combine(_sandboxRoot, "not-a-dir.txt");
        File.WriteAllText(existingFile, "x");
        var fileTarget = App.ResolveStartupDataDirectory(["--data-dir", existingFile]);
        Assert.False(fileTarget.IsValid);

        var unquotedSpacePath = App.ResolveStartupDataDirectory(["--data-dir", @"C:\Users\HP", @"VICTUS\StockFlow\db"]);
        Assert.False(unquotedSpacePath.IsValid);

        var quotedSpacePath = Path.Combine(_databasesRoot, "dir with spaces");
        var validWithSpaces = App.ResolveStartupDataDirectory(["--data-dir", quotedSpacePath]);
        Assert.True(validWithSpaces.IsValid);
        Assert.Equal(Path.GetFullPath(quotedSpacePath), validWithSpaces.CustomDataDirectory);
    }

    [Fact]
    public void CreateEmptyDatabase_HasZeroBusinessRecords_AndStockFlowStartupDoesNotAutoSeed()
    {
        var emptyDir = Path.Combine(_databasesRoot, "empty-01");
        var inspection = TestDbOperations.CreateEmptyDatabase(emptyDir, _databasesRoot);

        Assert.Equal("ok", inspection.IntegrityCheck);
        Assert.Equal(0, inspection.ForeignKeyViolations);
        Assert.NotNull(inspection.SchemaVersion);
        Assert.True(inspection.SchemaVersion >= 24);
        Assert.Equal(0L, inspection.TableCounts["Users"]);
        Assert.Equal(0L, inspection.TableCounts["Suppliers"]);
        Assert.Equal(0L, inspection.TableCounts["Products"]);

        // Initializing via StockFlow DI must keep the DB genuinely empty (InitialSeedCompleted = 1).
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(emptyDir);
        services.AddOfflineTestExchangeRates();
        using (var provider = services.BuildServiceProvider())
        {
            DependencyInjection.InitializeDatabase(provider);
            var catalog = provider.GetRequiredService<ICatalogService>();
            var auth = provider.GetRequiredService<IAuthService>();
            var keyProvider = provider.GetRequiredService<IQrSigningKeyProvider>();
            var logger = provider.GetRequiredService<IAppLogger>();

            Assert.Empty(catalog.GetAllSuppliers());
            Assert.Empty(catalog.GetAllProducts());
            Assert.False(auth.HasAnyUser());

            // Verify auxiliary files (logs, QR security key) stay strictly inside emptyDir.
            logger.Info("Verificacion de aislamiento de logs.");
            var key = keyProvider.GetQrHmacKey();
            Assert.Equal(32, key.Length);
        }

        Assert.True(Directory.Exists(Path.Combine(emptyDir, "logs")));
        var afterStartup = TestDbOperations.InspectDatabase(emptyDir);
        Assert.Equal(0L, afterStartup.TableCounts["Users"]);
        Assert.Equal(0L, afterStartup.TableCounts["Suppliers"]);
        Assert.Equal(0L, afterStartup.TableCounts["Products"]);
        Assert.Equal(1L, afterStartup.TableCounts["SecurityKeys"]);
    }

    [Fact]
    public void CreatePopulatedDatabase_IsCoherentCompleteAndPassesIntegrityChecks()
    {
        var popDir = Path.Combine(_databasesRoot, "populated-01");
        var seeded = TestDbOperations.CreatePopulatedDatabase(popDir, _databasesRoot);

        Assert.Equal("ok", seeded.IntegrityCheck);
        Assert.Equal(0, seeded.ForeignKeyViolations);
        Assert.True(seeded.SchemaVersion >= 24);
        Assert.Equal(3, seeded.Credentials.Count);
        Assert.Equal(3L, seeded.TableCounts["Users"]);
        Assert.Equal(4L, seeded.TableCounts["Suppliers"]);
        Assert.True(seeded.TableCounts["Products"] >= 13);
        Assert.True(seeded.TableCounts["MarketComboComponents"] >= 4);
        Assert.True(seeded.TableCounts["StockMovements"] >= 18);
        Assert.Equal(4L, seeded.TableCounts["Dispatches"]);
        Assert.Equal(5L, seeded.TableCounts["StoreCreditAccounts"]);
        Assert.True(seeded.TableCounts["StoreCreditPayments"] >= 3);
        Assert.True(seeded.TableCounts["StoreCreditStockMovements"] >= 5);
        Assert.True(seeded.TableCounts["StoreCreditAuditLogs"] >= 7);
        Assert.True(seeded.TableCounts["ProductModifications"] >= 1);

        // Verify seeded database opens cleanly in StockFlow DI with working credentials and coherent stocks/states.
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(popDir);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        foreach (var cred in seeded.Credentials)
        {
            var user = auth.Login(cred.Username, cred.Password);
            Assert.Equal(cred.Username, user.Username);
            auth.Logout();
        }

        auth.Login("admin_test", "AdminTest123!");
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        var stockSummary = inventory.GetProductStockSummary().ToList();
        Assert.Contains(stockSummary, p => p.TotalStock == 0);
        Assert.Contains(stockSummary, p => p.TotalStock > 0 && p.TotalStock < p.MinStock);
        Assert.Contains(stockSummary, p => p.ProductSku.All(char.IsDigit) && p.ProductSku.Length == 13);

        var dispatchStatuses = dispatches.GetDispatches().Select(d => d.Status).Distinct().ToList();
        Assert.Contains(DispatchStatus.PendingReview, dispatchStatuses);
        Assert.Contains(DispatchStatus.Approved, dispatchStatuses);
        Assert.Contains(DispatchStatus.Dispatched, dispatchStatuses);
        Assert.Contains(DispatchStatus.Stopped, dispatchStatuses);

        var accounts = credits.GetAccounts();
        Assert.Contains(accounts, a => a.Status == StoreCreditStatus.Open && a.PaidAmount == 0m);
        Assert.Contains(accounts, a => a.Status == StoreCreditStatus.Open && a.PaidAmount > 0m && a.RemainingBalance > 0m);
        Assert.Contains(accounts, a => a.Status == StoreCreditStatus.Paid && a.CustomerCreditBalance > 0m);
    }

    [Fact]
    public void MultipleDatabases_AreStrictlyIsolatedWithoutCrossContamination()
    {
        var dbA = Path.Combine(_databasesRoot, "iso-a");
        var dbB = Path.Combine(_databasesRoot, "iso-b");

        TestDbOperations.CreateEmptyDatabase(dbA, _databasesRoot);
        TestDbOperations.CreatePopulatedDatabase(dbB, _databasesRoot);

        var infoA = TestDbOperations.InspectDatabase(dbA);
        var infoB = TestDbOperations.InspectDatabase(dbB);

        Assert.Equal(0L, infoA.TableCounts["Products"]);
        Assert.True(infoB.TableCounts["Products"] >= 13);
    }

    [Fact]
    public void SnapshotCreateAndRestore_PreservesRecordsAndRecoversFromCorruptSnapshot()
    {
        var dbDir = Path.Combine(_databasesRoot, "snap-db");
        TestDbOperations.CreatePopulatedDatabase(dbDir, _databasesRoot);
        var beforeMutation = TestDbOperations.InspectDatabase(dbDir);

        var snapFile = Path.Combine(_snapshotsRoot, "snap-db_20261213-120000.db");
        TestDbOperations.CreateSnapshot(dbDir, snapFile, _databasesRoot, _snapshotsRoot);
        Assert.True(File.Exists(snapFile));

        // Mutate the database after taking the snapshot.
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(dbDir);
        services.AddOfflineTestExchangeRates();
        using (var provider = services.BuildServiceProvider())
        {
            var auth = provider.GetRequiredService<IAuthService>();
            auth.Login("admin_test", "AdminTest123!");
            var catalog = provider.GetRequiredService<ICatalogService>();
            catalog.CreateProduct("Producto Temporal Post-Snapshot", "SKU-TEMP-999", "Hogar", null, 1.00m, 2.00m);
            auth.Logout();
        }

        var mutated = TestDbOperations.InspectDatabase(dbDir);
        Assert.Equal(beforeMutation.TableCounts["Products"] + 1, mutated.TableCounts["Products"]);

        // Corrupt snapshot must fail safely without corrupting the live test DB or leaving temp files.
        var badSnap = Path.Combine(_snapshotsRoot, "corrupt.db");
        File.WriteAllText(badSnap, "not a sqlite file");
        Assert.Throws<InvalidOperationException>(() =>
            TestDbOperations.RestoreSnapshot(dbDir, badSnap, _databasesRoot, _snapshotsRoot));
        Assert.Equal(mutated.TableCounts["Products"], TestDbOperations.InspectDatabase(dbDir).TableCounts["Products"]);
        Assert.Empty(Directory.GetFiles(dbDir, "*.tmp"));

        // Restoring the valid snapshot reverts the post-snapshot mutation cleanly.
        var restored = TestDbOperations.RestoreSnapshot(dbDir, snapFile, _databasesRoot, _snapshotsRoot);
        Assert.Equal("ok", restored.IntegrityCheck);
        Assert.Equal(0, restored.ForeignKeyViolations);
        Assert.Equal(beforeMutation.TableCounts["Products"], restored.TableCounts["Products"]);
        Assert.Empty(Directory.GetFiles(dbDir, "*.tmp"));
    }

    [Fact]
    public void CopyExistingDatabase_PreservesWalDataWithoutModifyingSource()
    {
        var sourceDir = Path.Combine(_sandboxRoot, "external-source");
        Directory.CreateDirectory(sourceDir);

        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(sourceDir);
        services.AddOfflineTestExchangeRates();
        using (var provider = services.BuildServiceProvider())
        {
            var ctx = provider.GetRequiredService<SqliteDataContext>();
            ctx.InitializeSchema();
            ctx.SetMetadata("InitialSeedCompleted", "1");

            var auth = provider.GetRequiredService<IAuthService>();
            auth.RegisterInitialAdministrator("src_admin", "Origen Admin", "SrcAdmin123!");
            var catalog = provider.GetRequiredService<ICatalogService>();
            catalog.CreateProduct("Producto WAL Origen", "SKU-WAL-001", "Alimentos", null, 3.00m, 5.00m);
            File.WriteAllText(Path.Combine(sourceDir, "proof-secret.txt"), "no copiar");
        }

        var sourceDbFile = Path.Combine(sourceDir, "tiendabodegas.db");
        var sourceWriteBefore = File.GetLastWriteTimeUtc(sourceDbFile);

        var destDir = Path.Combine(_databasesRoot, "copied-wal");
        var copyResult = TestDbOperations.CopyExistingDatabase(sourceDbFile, destDir, _databasesRoot);

        Assert.Equal("ok", copyResult.IntegrityCheck);
        Assert.Equal(0, copyResult.ForeignKeyViolations);
        Assert.True(copyResult.ContainsSensitiveData);
        Assert.Equal(sourceWriteBefore, File.GetLastWriteTimeUtc(sourceDbFile));
        Assert.False(File.Exists(Path.Combine(destDir, "proof-secret.txt")));

        var copiedInfo = TestDbOperations.InspectDatabase(destDir);
        Assert.Equal(1L, copiedInfo.TableCounts["Products"]);
        Assert.Equal(1L, copiedInfo.TableCounts["Users"]);

        // Invalid non-SQLite source must fail without leaving partial destination directory.
        var bogusFile = Path.Combine(_sandboxRoot, "bogus.db");
        File.WriteAllText(bogusFile, "invalid");
        var failedDest = Path.Combine(_databasesRoot, "failed-copy");
        Assert.Throws<InvalidOperationException>(() =>
            TestDbOperations.CopyExistingDatabase(bogusFile, failedDest, _databasesRoot));
        Assert.False(Directory.Exists(failedDest));
    }

    [Fact]
    public void SecurityGuards_BlockDuplicatesEscapesProductionDirAndActiveLocks()
    {
        var dbDir = Path.Combine(_databasesRoot, "guarded-db");
        TestDbOperations.CreateEmptyDatabase(dbDir, _databasesRoot);

        // Duplicate name rejected.
        Assert.Throws<InvalidOperationException>(() =>
            TestDbOperations.CreateEmptyDatabase(dbDir, _databasesRoot));

        // Escaping authorized root rejected.
        var outsideDir = Path.Combine(_sandboxRoot, "outside-db");
        Assert.Throws<UnauthorizedAccessException>(() =>
            TestDbOperations.ValidatePathInsideAuthorizedRoot(outsideDir, _databasesRoot));

        // Targeting authorized root itself rejected.
        Assert.Throws<UnauthorizedAccessException>(() =>
            TestDbOperations.ValidatePathInsideAuthorizedRoot(_databasesRoot, _databasesRoot));

        // Targeting production directory rejected even if passed as authorized root.
        var prodDir = AppDataPaths.GetDefaultDataDirectory();
        Assert.Throws<UnauthorizedAccessException>(() =>
            TestDbOperations.ValidatePathInsideAuthorizedRoot(prodDir, Path.GetDirectoryName(prodDir)!));

        // Active StockFlow mutex blocks snapshot, restore, and delete (same Mutex hash as App.xaml.cs).
        var snapFile = Path.Combine(_snapshotsRoot, "guarded_snap.db");
        TestDbOperations.CreateSnapshot(dbDir, snapFile, _databasesRoot, _snapshotsRoot);

        using (var appMutex = App.AcquireDataDirectoryMutex(dbDir, out var acquired))
        {
            Assert.True(acquired);
            Assert.True(DataDirectoryLock.IsInUse(dbDir));

            Assert.Throws<InvalidOperationException>(() =>
                TestDbOperations.CreateSnapshot(dbDir, Path.Combine(_snapshotsRoot, "blocked.db"), _databasesRoot, _snapshotsRoot));
            Assert.Throws<InvalidOperationException>(() =>
                TestDbOperations.RestoreSnapshot(dbDir, snapFile, _databasesRoot, _snapshotsRoot));
            Assert.Throws<InvalidOperationException>(() =>
                TestDbOperations.DeleteDatabase(dbDir, _databasesRoot));

            appMutex.ReleaseMutex();
        }

        Assert.False(DataDirectoryLock.IsInUse(dbDir));

        // After StockFlow closes (mutex released), delete succeeds cleanly.
        TestDbOperations.DeleteDatabase(dbDir, _databasesRoot);
        Assert.False(Directory.Exists(dbDir));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_sandboxRoot))
        {
            try
            {
                Directory.Delete(_sandboxRoot, recursive: true);
            }
            catch
            {
            }
        }
    }
}
