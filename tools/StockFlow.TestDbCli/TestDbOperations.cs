using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Infrastructure.Persistence;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;

namespace StockFlow.TestDbCli;

internal sealed record DatabaseInspectionResult(
    string Name,
    string DirectoryPath,
    string DatabasePath,
    long SizeBytes,
    DateTime CreatedAtLocal,
    DateTime ModifiedAtLocal,
    int? SchemaVersion,
    IReadOnlyList<int> AppliedMigrations,
    string IntegrityCheck,
    int ForeignKeyViolations,
    bool IsInUse,
    IReadOnlyDictionary<string, long> TableCounts);

internal sealed record CopyExistingResult(
    string DatabasePath,
    int? SchemaVersion,
    string IntegrityCheck,
    int ForeignKeyViolations,
    bool ContainsSensitiveData);

internal sealed record SeedCredential(string Role, string Username, string Password, string DisplayName);

internal sealed record SeedResult(
    string DatabasePath,
    int SchemaVersion,
    string IntegrityCheck,
    int ForeignKeyViolations,
    IReadOnlyList<SeedCredential> Credentials,
    IReadOnlyDictionary<string, long> TableCounts);

internal sealed class DataDirectoryLock : IDisposable
{
    private Mutex? _mutex;

    private DataDirectoryLock(Mutex mutex)
    {
        _mutex = mutex;
    }

    public static string BuildMutexName(string dataDirectory)
    {
        var normalizedPath = Path.GetFullPath(dataDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        var hashHex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)));
        return $"Local\\StockFlow_{hashHex}";
    }

    public static DataDirectoryLock? TryAcquire(string dataDirectory)
    {
        var mutex = new Mutex(initiallyOwned: true, name: BuildMutexName(dataDirectory), out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }

        return new DataDirectoryLock(mutex);
    }

    public static bool IsInUse(string dataDirectory)
    {
        using var acquired = TryAcquire(dataDirectory);
        return acquired == null;
    }

    public void Dispose()
    {
        var mutex = Interlocked.Exchange(ref _mutex, null);
        if (mutex == null)
            return;

        try
        {
            mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }

        mutex.Dispose();
    }
}

internal static class TestDbOperations
{
    private const int MinimumSqliteFileSizeBytes = 100;
    private static readonly byte[] SqliteHeaderMagic = Encoding.ASCII.GetBytes("SQLite format 3\0");

    private static readonly string[] InspectedTables =
    [
        "Users",
        "Suppliers",
        "Products",
        "MarketComboComponents",
        "StockMovements",
        "ProductModifications",
        "Dispatches",
        "StoreCreditAccounts",
        "StoreCreditPayments",
        "StoreCreditStockMovements",
        "StoreCreditAuditLogs",
        "Settings",
        "SecurityKeys"
    ];

    public static string ValidatePathInsideAuthorizedRoot(string candidatePath, string authorizedRoot, bool mustNotEqualRoot = true)
    {
        if (string.IsNullOrWhiteSpace(candidatePath))
            throw new ArgumentException("La ruta objetivo es obligatoria.", nameof(candidatePath));
        if (string.IsNullOrWhiteSpace(authorizedRoot))
            throw new ArgumentException("La ruta autorizada es obligatoria.", nameof(authorizedRoot));

        var fullRoot = NormalizeDirectoryPath(authorizedRoot);
        var fullCandidate = NormalizeDirectoryPath(candidatePath);

        EnsureNoReparsePointsOnChain(fullRoot);

        var defaultProdDir = NormalizeDirectoryPath(AppDataPaths.GetDefaultDataDirectory());
        if (IsSameOrSubPath(fullCandidate, defaultProdDir) || IsSameOrSubPath(defaultProdDir, fullCandidate))
            throw new UnauthorizedAccessException("Operación bloqueada: la ruta afecta el directorio habitual de producción de StockFlow.");

        if (mustNotEqualRoot && string.Equals(fullCandidate, fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Operación bloqueada: la ruta no puede ser la raíz del entorno de pruebas.");

        if (!IsSameOrSubPath(fullCandidate, fullRoot))
            throw new UnauthorizedAccessException("Operación bloqueada: la ruta escapa del directorio autorizado de pruebas.");

        EnsureNoReparsePointsBetween(fullRoot, fullCandidate);
        return fullCandidate;
    }

    public static DatabaseInspectionResult CreateEmptyDatabase(string targetDir, string authorizedRoot)
    {
        var fullTargetDir = ValidatePathInsideAuthorizedRoot(targetDir, authorizedRoot);
        if (Directory.Exists(fullTargetDir))
            throw new InvalidOperationException($"Ya existe una base de datos en '{fullTargetDir}'.");

        using var dirLock = DataDirectoryLock.TryAcquire(fullTargetDir)
            ?? throw new InvalidOperationException("La base de datos objetivo está en uso por otro proceso.");

        Directory.CreateDirectory(fullTargetDir);
        try
        {
            using (var context = new SqliteDataContext(fullTargetDir))
            {
                context.InitializeSchema();
                context.SetMetadata("InitialSeedCompleted", "1");

                using var conn = context.CreateOpenConnection();
                EnsureIntegrityAndForeignKeys(conn);
                CheckpointWal(conn);
            }

            SqliteConnection.ClearAllPools();
            return InspectDatabaseCore(fullTargetDir, assumeAvailable: true);
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            TryDeleteDirectory(fullTargetDir);
            throw;
        }
    }

    public static SeedResult CreatePopulatedDatabase(string targetDir, string authorizedRoot)
    {
        var fullTargetDir = ValidatePathInsideAuthorizedRoot(targetDir, authorizedRoot);
        if (Directory.Exists(fullTargetDir))
            throw new InvalidOperationException($"Ya existe una base de datos en '{fullTargetDir}'.");

        using var dirLock = DataDirectoryLock.TryAcquire(fullTargetDir)
            ?? throw new InvalidOperationException("La base de datos objetivo está en uso por otro proceso.");

        Directory.CreateDirectory(fullTargetDir);
        try
        {
            var result = TestDataSeeder.Seed(fullTargetDir);
            SqliteConnection.ClearAllPools();
            return result;
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            TryDeleteDirectory(fullTargetDir);
            throw;
        }
    }

    public static CopyExistingResult CopyExistingDatabase(string sourceFilePath, string destDir, string authorizedRoot)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath))
            throw new ArgumentException("La ruta de la base origen es obligatoria.", nameof(sourceFilePath));

        var fullSource = Path.GetFullPath(sourceFilePath);
        if (!File.Exists(fullSource))
            throw new FileNotFoundException("El archivo SQLite origen no existe.", fullSource);

        ValidateSqliteHeader(fullSource);

        var fullDestDir = ValidatePathInsideAuthorizedRoot(destDir, authorizedRoot);
        if (Directory.Exists(fullDestDir))
            throw new InvalidOperationException($"Ya existe una base de datos de prueba en '{fullDestDir}'.");

        var sourceDir = NormalizeDirectoryPath(Path.GetDirectoryName(fullSource) ?? string.Empty);
        if (string.Equals(sourceDir, fullDestDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La carpeta destino no puede coincidir con la carpeta de la base origen.");

        using var dirLock = DataDirectoryLock.TryAcquire(fullDestDir)
            ?? throw new InvalidOperationException("La base de datos destino está en uso por otro proceso.");

        Directory.CreateDirectory(fullDestDir);
        var destDbPath = Path.Combine(fullDestDir, "tiendabodegas.db");
        var tempDestPath = destDbPath + ".tmp";

        try
        {
            BackupSqliteFileSafely(fullSource, tempDestPath);

            int? schemaVersion;
            string integrity;
            int fkViolations;
            bool hasSensitiveData;

            using (var verifyConn = new SqliteConnection(BuildConnectionString(tempDestPath, SqliteOpenMode.ReadOnly)))
            {
                verifyConn.Open();
                integrity = ReadIntegrityCheck(verifyConn);
                if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"La copia no pasó PRAGMA integrity_check: {integrity}");

                fkViolations = CountForeignKeyViolations(verifyConn);
                var versions = ReadAppliedVersionsIfPresent(verifyConn);
                schemaVersion = versions.Count > 0 ? versions[^1] : null;
                hasSensitiveData = TableHasRows(verifyConn, "Users") || TableHasRows(verifyConn, "SecurityKeys");
            }

            SqliteConnection.ClearAllPools();
            File.Move(tempDestPath, destDbPath, overwrite: true);

            return new CopyExistingResult(destDbPath, schemaVersion, integrity, fkViolations, hasSensitiveData);
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            TryDeleteDirectory(fullDestDir);
            throw;
        }
    }

    public static string CreateSnapshot(string dbDir, string snapshotFilePath, string authorizedDbRoot, string authorizedSnapshotsRoot)
    {
        var fullDbDir = ValidatePathInsideAuthorizedRoot(dbDir, authorizedDbRoot);
        var fullSnapshotPath = ValidatePathInsideAuthorizedRoot(snapshotFilePath, authorizedSnapshotsRoot);
        var dbPath = Path.Combine(fullDbDir, "tiendabodegas.db");
        if (!File.Exists(dbPath))
            throw new FileNotFoundException("No se encontró tiendabodegas.db en la base seleccionada.", dbPath);

        if (File.Exists(fullSnapshotPath))
            throw new InvalidOperationException($"Ya existe un snapshot en '{fullSnapshotPath}'.");

        using var dirLock = DataDirectoryLock.TryAcquire(fullDbDir)
            ?? throw new InvalidOperationException("La base de datos está en uso por StockFlow. Ciérrela antes de crear el snapshot.");

        var snapshotDir = Path.GetDirectoryName(fullSnapshotPath)!;
        Directory.CreateDirectory(snapshotDir);
        var tempSnapshot = fullSnapshotPath + ".tmp";

        try
        {
            BackupSqliteFileSafely(dbPath, tempSnapshot);

            using (var verifyConn = new SqliteConnection(BuildConnectionString(tempSnapshot, SqliteOpenMode.ReadOnly)))
            {
                verifyConn.Open();
                EnsureIntegrityAndForeignKeys(verifyConn);
            }

            SqliteConnection.ClearAllPools();
            File.Move(tempSnapshot, fullSnapshotPath, overwrite: false);
            return fullSnapshotPath;
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            TryDeleteFile(tempSnapshot);
            throw;
        }
    }

    public static DatabaseInspectionResult RestoreSnapshot(string dbDir, string snapshotFilePath, string authorizedDbRoot, string authorizedSnapshotsRoot)
    {
        var fullDbDir = ValidatePathInsideAuthorizedRoot(dbDir, authorizedDbRoot);
        var fullSnapshotPath = ValidatePathInsideAuthorizedRoot(snapshotFilePath, authorizedSnapshotsRoot);

        if (!Directory.Exists(fullDbDir))
            throw new DirectoryNotFoundException($"No existe la base de prueba en '{fullDbDir}'.");
        if (!File.Exists(fullSnapshotPath))
            throw new FileNotFoundException("El archivo de snapshot seleccionado no existe.", fullSnapshotPath);

        ValidateSqliteHeader(fullSnapshotPath);

        using var dirLock = DataDirectoryLock.TryAcquire(fullDbDir)
            ?? throw new InvalidOperationException("La base de datos está en uso por StockFlow. No se puede restaurar mientras esté abierta.");

        var dbPath = Path.Combine(fullDbDir, "tiendabodegas.db");
        var stagingRestorePath = Path.Combine(fullDbDir, "tiendabodegas.db.restore.tmp");
        var preRestoreBackupPath = Path.Combine(fullDbDir, "tiendabodegas.db.prerestore.tmp");

        try
        {
            BackupSqliteFileSafely(fullSnapshotPath, stagingRestorePath);
            using (var verifyConn = new SqliteConnection(BuildConnectionString(stagingRestorePath, SqliteOpenMode.ReadOnly)))
            {
                verifyConn.Open();
                EnsureIntegrityAndForeignKeys(verifyConn);
            }

            SqliteConnection.ClearAllPools();

            if (File.Exists(dbPath))
                BackupSqliteFileSafely(dbPath, preRestoreBackupPath);

            try
            {
                RemoveSidecars(dbPath);
                File.Move(stagingRestorePath, dbPath, overwrite: true);
                RemoveSidecars(dbPath);

                using var postConn = new SqliteConnection(BuildConnectionString(dbPath, SqliteOpenMode.ReadOnly));
                postConn.Open();
                EnsureIntegrityAndForeignKeys(postConn);
            }
            catch
            {
                SqliteConnection.ClearAllPools();
                if (File.Exists(preRestoreBackupPath))
                {
                    RemoveSidecars(dbPath);
                    File.Move(preRestoreBackupPath, dbPath, overwrite: true);
                }

                throw;
            }

            SqliteConnection.ClearAllPools();
            TryDeleteFile(preRestoreBackupPath);
            return InspectDatabaseCore(fullDbDir, assumeAvailable: true);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDeleteFile(stagingRestorePath);
            TryDeleteFile(preRestoreBackupPath);
        }
    }

    public static void DeleteDatabase(string dbDir, string authorizedDbRoot)
    {
        var fullDbDir = ValidatePathInsideAuthorizedRoot(dbDir, authorizedDbRoot);
        if (!Directory.Exists(fullDbDir))
            throw new DirectoryNotFoundException($"No existe la base de prueba en '{fullDbDir}'.");

        EnsureNoReparsePointsInSubtree(fullDbDir);

        using var dirLock = DataDirectoryLock.TryAcquire(fullDbDir)
            ?? throw new InvalidOperationException("La base de datos está en uso por StockFlow. Ciérrela antes de eliminarla.");

        SqliteConnection.ClearAllPools();
        Directory.Delete(fullDbDir, recursive: true);
    }

    public static DatabaseInspectionResult InspectDatabase(string dbDir)
    {
        var fullDbDir = NormalizeDirectoryPath(dbDir);
        var isInUse = DataDirectoryLock.IsInUse(fullDbDir);
        return InspectDatabaseCore(fullDbDir, assumeAvailable: !isInUse);
    }

    internal static DatabaseInspectionResult InspectDatabaseCore(string fullDbDir, bool assumeAvailable)
    {
        var dbPath = Path.Combine(fullDbDir, "tiendabodegas.db");
        if (!File.Exists(dbPath))
            throw new FileNotFoundException("No se encontró tiendabodegas.db en el directorio indicado.", dbPath);

        var fileInfo = new FileInfo(dbPath);
        var name = Path.GetFileName(fullDbDir);

        var appliedVersions = new List<int>();
        string integrity;
        int fkViolations;
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);

        // Copy to a short-lived temp file when inspecting an active DB or WAL DB without -shm so inspection never mutates source.
        var readPath = dbPath;
        string? tempInspectDir = null;
        try
        {
            SqliteConnection? conn = null;
            try
            {
                conn = new SqliteConnection(BuildConnectionString(readPath, SqliteOpenMode.ReadOnly));
                conn.Open();
            }
            catch (SqliteException)
            {
                conn?.Dispose();
                tempInspectDir = Path.Combine(Path.GetTempPath(), $"StockFlow_Inspect_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempInspectDir);
                var staged = Path.Combine(tempInspectDir, "inspect.db");
                CopyDbWithSidecars(dbPath, staged);
                conn = new SqliteConnection(BuildConnectionString(staged, SqliteOpenMode.ReadWrite));
                conn.Open();
            }

            using (conn)
            {
                appliedVersions.AddRange(ReadAppliedVersionsIfPresent(conn));
                integrity = ReadIntegrityCheck(conn);
                fkViolations = CountForeignKeyViolations(conn);

                var existingTables = ReadExistingTables(conn);
                foreach (var table in InspectedTables)
                {
                    if (!existingTables.Contains(table))
                        continue;

                    using var countCmd = conn.CreateCommand();
                    countCmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\";";
                    counts[table] = Convert.ToInt64(countCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (tempInspectDir != null)
                TryDeleteDirectory(tempInspectDir);
        }

        int? schemaVersion = appliedVersions.Count > 0 ? appliedVersions[^1] : null;
        return new DatabaseInspectionResult(
            Name: name,
            DirectoryPath: fullDbDir,
            DatabasePath: dbPath,
            SizeBytes: fileInfo.Length,
            CreatedAtLocal: fileInfo.CreationTime,
            ModifiedAtLocal: fileInfo.LastWriteTime,
            SchemaVersion: schemaVersion,
            AppliedMigrations: appliedVersions,
            IntegrityCheck: integrity,
            ForeignKeyViolations: fkViolations,
            IsInUse: !assumeAvailable,
            TableCounts: counts);
    }

    internal static void BackupSqliteFileSafely(string sourceDbPath, string destinationDbPath)
    {
        TryDeleteFile(destinationDbPath);

        try
        {
            using var source = new SqliteConnection(BuildConnectionString(sourceDbPath, SqliteOpenMode.ReadOnly));
            using var dest = new SqliteConnection(BuildConnectionString(destinationDbPath, SqliteOpenMode.ReadWriteCreate));
            source.Open();
            dest.Open();
            source.BackupDatabase(dest);
            CheckpointWal(dest);
            return;
        }
        catch (SqliteException)
        {
            // Fallback for closed WAL databases where -shm is absent and ReadOnly open cannot create it without writing.
            SqliteConnection.ClearAllPools();
            TryDeleteFile(destinationDbPath);
        }

        var stagingDir = Path.Combine(Path.GetTempPath(), $"StockFlow_BackupStage_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);
        try
        {
            var stagedSource = Path.Combine(stagingDir, "source.db");
            CopyDbWithSidecars(sourceDbPath, stagedSource);

            using var source = new SqliteConnection(BuildConnectionString(stagedSource, SqliteOpenMode.ReadWrite));
            using var dest = new SqliteConnection(BuildConnectionString(destinationDbPath, SqliteOpenMode.ReadWriteCreate));
            source.Open();
            dest.Open();
            source.BackupDatabase(dest);
            CheckpointWal(dest);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDeleteDirectory(stagingDir);
        }
    }

    internal static void EnsureIntegrityAndForeignKeys(SqliteConnection connection)
    {
        var integrity = ReadIntegrityCheck(connection);
        if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"PRAGMA integrity_check falló: {integrity}");

        var fkViolations = CountForeignKeyViolations(connection);
        if (fkViolations > 0)
            throw new InvalidOperationException($"PRAGMA foreign_key_check detectó {fkViolations} violación(es).");
    }

    internal static string ReadIntegrityCheck(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "error";
    }

    internal static int CountForeignKeyViolations(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_key_check;";
        using var reader = cmd.ExecuteReader();
        var count = 0;
        while (reader.Read())
            count++;
        return count;
    }

    internal static void CheckpointWal(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        cmd.ExecuteNonQuery();
    }

    private static List<int> ReadAppliedVersionsIfPresent(SqliteConnection connection)
    {
        var tables = ReadExistingTables(connection);
        var versions = new List<int>();
        if (!tables.Contains("SchemaVersions"))
            return versions;

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Version FROM SchemaVersions ORDER BY Version;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            versions.Add(reader.GetInt32(0));

        return versions;
    }

    private static HashSet<string> ReadExistingTables(SqliteConnection connection)
    {
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            tables.Add(reader.GetString(0));
        return tables;
    }

    private static bool TableHasRows(SqliteConnection connection, string tableName)
    {
        if (!ReadExistingTables(connection).Contains(tableName))
            return false;

        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT EXISTS(SELECT 1 FROM \"{tableName}\" LIMIT 1);";
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 1L;
    }

    private static void ValidateSqliteHeader(string path)
    {
        var info = new FileInfo(path);
        if (info.Length < MinimumSqliteFileSizeBytes)
            throw new InvalidOperationException("El archivo seleccionado no es una base de datos SQLite válida.");

        var header = new byte[SqliteHeaderMagic.Length];
        using var stream = File.OpenRead(path);
        var read = stream.Read(header, 0, header.Length);
        if (read < SqliteHeaderMagic.Length || !header.SequenceEqual(SqliteHeaderMagic))
            throw new InvalidOperationException("El archivo seleccionado no tiene cabecera SQLite válida.");
    }

    private static void CopyDbWithSidecars(string sourceDbPath, string destDbPath)
    {
        File.Copy(sourceDbPath, destDbPath, overwrite: true);
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var sidecar = sourceDbPath + suffix;
            if (File.Exists(sidecar))
                File.Copy(sidecar, destDbPath + suffix, overwrite: true);
        }
    }

    private static void RemoveSidecars(string dbPath)
    {
        TryDeleteFile(dbPath + "-wal");
        TryDeleteFile(dbPath + "-shm");
    }

    private static string BuildConnectionString(string path, SqliteOpenMode mode)
    {
        return new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false
        }.ToString();
    }

    private static string NormalizeDirectoryPath(string path)
    {
        return Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool IsSameOrSubPath(string candidate, string root)
    {
        if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase))
            return true;

        return candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureNoReparsePointsOnChain(string path)
    {
        var current = path;
        while (!string.IsNullOrEmpty(current))
        {
            if (Directory.Exists(current) || File.Exists(current))
            {
                var attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException($"Operación bloqueada: se detectó un enlace simbólico o punto de reanálisis en '{current}'.");
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                break;

            current = parent;
        }
    }

    private static void EnsureNoReparsePointsBetween(string root, string candidate)
    {
        var current = candidate;
        while (!string.IsNullOrEmpty(current))
        {
            if (Directory.Exists(current) || File.Exists(current))
            {
                var attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException($"Operación bloqueada: se detectó un enlace simbólico o punto de reanálisis en '{current}'.");
            }

            if (string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
                break;

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                break;

            current = parent;
        }
    }

    private static void EnsureNoReparsePointsInSubtree(string rootDirectory)
    {
        var stack = new Stack<string>();
        stack.Push(rootDirectory);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException($"Operación bloqueada: se detectó un enlace simbólico en '{current}'.");

            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                var attrs = File.GetAttributes(entry);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException($"Operación bloqueada: se detectó un enlace simbólico en '{entry}'.");

                if ((attrs & FileAttributes.Directory) != 0)
                    stack.Push(entry);
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }
}
