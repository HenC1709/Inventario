using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

/// <summary>
/// SQLite implementation of <see cref="IDatabaseBackupService"/> using SQLite's online backup API,
/// full integrity and foreign-key checks, staged migration verification, automatic pre-restore rollback,
/// and active-session revalidation.
/// </summary>
public class SqliteBackupService : IDatabaseBackupService
{
    private const int MinimumSqliteFileSizeBytes = 100;
    private const int RetainedPreRestoreCopies = 5;

    private static readonly byte[] SqliteHeaderMagic = Encoding.ASCII.GetBytes("SQLite format 3\0");
    private static readonly string[] RequiredBaseTables = ["Suppliers", "Products", "StockMovements", "Settings"];
    private static readonly string[] RequiredPostMigrationTables = ["Suppliers", "Products", "StockMovements", "Settings", "Users"];

    private readonly SqliteDataContext _context;
    private readonly IAppLogger? _logger;
    private readonly IAuthService? _authService;
    private readonly Action<SqliteConnection>? _liveRestoreHook;

    /// <inheritdoc />
    public string ActiveDataDirectory => _context.DataDirectory;

    /// <inheritdoc />
    public string ActiveDatabasePath => _context.DatabasePath;

    /// <inheritdoc />
    public event Action? DatabaseRestored;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteBackupService"/>.
    /// </summary>
    public SqliteBackupService(
        SqliteDataContext context,
        IAppLogger? logger = null,
        IAuthService? authService = null)
        : this(context, logger, authService, liveRestoreHook: null)
    {
    }

    internal SqliteBackupService(
        SqliteDataContext context,
        IAppLogger? logger,
        IAuthService? authService,
        Action<SqliteConnection>? liveRestoreHook)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger;
        _authService = authService;
        _liveRestoreHook = liveRestoreHook;
    }

    /// <inheritdoc />
    public void CreateBackup(string destinationFilePath)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanManageBackups, "crear copias de seguridad");

        if (string.IsNullOrWhiteSpace(destinationFilePath))
            throw new ArgumentException("La ruta de destino para la copia de seguridad es obligatoria.", nameof(destinationFilePath));

        var fullDestination = Path.GetFullPath(destinationFilePath);
        var fullActiveDb = Path.GetFullPath(_context.DatabasePath);

        if (string.Equals(fullDestination, fullActiveDb, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("No se puede sobrescribir el archivo de base de datos activo como destino del respaldo.");

        var destinationDirectory = Path.GetDirectoryName(fullDestination);
        if (!string.IsNullOrEmpty(destinationDirectory))
            Directory.CreateDirectory(destinationDirectory);

        var tempDestination = fullDestination + ".tmp";
        if (File.Exists(tempDestination))
            File.Delete(tempDestination);

        try
        {
            using (var sourceConnection = _context.CreateOpenConnection())
            using (var destinationConnection = new SqliteConnection(BuildConnectionString(tempDestination, SqliteOpenMode.ReadWriteCreate)))
            {
                destinationConnection.Open();
                sourceConnection.BackupDatabase(destinationConnection);

                VerifyIntegrityAndForeignKeys(destinationConnection, "La verificación de integridad de la copia de seguridad falló.");
            }

            SqliteConnection.ClearAllPools();
            File.Move(tempDestination, fullDestination, overwrite: true);
            _logger?.Info($"Copia de seguridad creada en {fullDestination}.");
        }
        catch (SqliteException ex)
        {
            _logger?.Error($"Error de SQLite al crear la copia de seguridad en {fullDestination}.", ex);
            throw new InvalidOperationException("No se pudo crear la copia de seguridad por un error en SQLite.", ex);
        }
        catch (Exception ex)
        {
            _logger?.Error($"Error al crear la copia de seguridad en {fullDestination}.", ex);
            throw;
        }
        finally
        {
            TryDeleteFile(tempDestination);
        }
    }

    /// <inheritdoc />
    public void RestoreBackup(string sourceFilePath)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanManageBackups, "restaurar copias de seguridad");

        if (string.IsNullOrWhiteSpace(sourceFilePath))
            throw new ArgumentException("La ruta del archivo de respaldo es obligatoria.", nameof(sourceFilePath));

        var fullSource = Path.GetFullPath(sourceFilePath);
        if (!File.Exists(fullSource))
            throw new FileNotFoundException("El archivo de copia de seguridad seleccionado no existe.", fullSource);

        var fullActiveDb = Path.GetFullPath(_context.DatabasePath);
        if (string.Equals(fullSource, fullActiveDb, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("No se puede restaurar la base de datos desde el archivo activo.");

        ValidateSqliteFileHeader(fullSource);

        var stagingDirectory = Path.Combine(Path.GetTempPath(), $"StockFlow_RestoreStaging_{Guid.NewGuid():N}");
        string? preRestorePath = null;

        try
        {
            // Copy source (plus any external -wal/-shm sidecars) into writable staging so WAL backups on read-only media validate cleanly.
            var stagedSourcePath = CopyBackupCandidateToStaging(fullSource, stagingDirectory);
            ValidateBackupCandidate(stagedSourcePath);

            // Validate migration and full relational integrity in an isolated staging database before touching live data.
            var stagedDatabasePath = PrepareAndMigrateStagingDatabase(stagedSourcePath, stagingDirectory);

            if (File.Exists(_context.DatabasePath))
            {
                var backupsDir = Path.Combine(_context.DataDirectory, "backups");
                Directory.CreateDirectory(backupsDir);
                preRestorePath = Path.Combine(backupsDir, $"pre-restore-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
                CreateBackup(preRestorePath);
                PruneOldPreRestoreBackups(backupsDir);
            }

            try
            {
                using (var stagedConnection = new SqliteConnection(BuildConnectionString(stagedDatabasePath, SqliteOpenMode.ReadOnly)))
                using (var liveConnection = _context.CreateOpenConnection())
                {
                    stagedConnection.Open();
                    stagedConnection.BackupDatabase(liveConnection);
                    SqliteDataContext.TryCheckpointWal(liveConnection);
                    _liveRestoreHook?.Invoke(liveConnection);
                }

                SqliteConnection.ClearAllPools();
            }
            catch (Exception liveEx)
            {
                _logger?.Error($"Error al aplicar la base restaurada desde {fullSource}; iniciando rollback automático.", liveEx);
                TryRollbackFromPreRestore(preRestorePath);

                if (liveEx is SqliteException)
                    throw new InvalidOperationException("No se pudo aplicar la copia de seguridad sobre la base activa. Se restauró automáticamente el respaldo previo.", liveEx);

                throw;
            }

            _authService?.RevalidateCurrentSession();
            _logger?.Info($"Base de datos restaurada correctamente desde {fullSource}.");
            DatabaseRestored?.Invoke();
        }
        catch (SqliteException ex)
        {
            _logger?.Error($"Error de SQLite al restaurar la copia de seguridad desde {fullSource}.", ex);
            throw new InvalidOperationException("La copia de seguridad no pudo validarse o migrarse correctamente.", ex);
        }
        catch (Exception ex)
        {
            _logger?.Error($"Error al restaurar la copia de seguridad desde {fullSource}.", ex);
            throw;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDeleteDirectory(stagingDirectory);
        }
    }

    private string PrepareAndMigrateStagingDatabase(string fullSource, string stagingDirectory)
    {
        Directory.CreateDirectory(stagingDirectory);
        var stagedDbPath = Path.Combine(stagingDirectory, "tiendabodegas.db");

        try
        {
            using (var sourceConnection = new SqliteConnection(BuildConnectionString(fullSource, SqliteOpenMode.ReadOnly)))
            using (var stagingConnection = new SqliteConnection(BuildConnectionString(stagedDbPath, SqliteOpenMode.ReadWriteCreate)))
            {
                sourceConnection.Open();
                stagingConnection.Open();
                sourceConnection.BackupDatabase(stagingConnection);
            }

            SqliteConnection.ClearAllPools();

            using (var stagingContext = new SqliteDataContext(stagingDirectory))
            {
                SqliteSchemaMigrator.Migrate(stagingContext);

                using var verifiedConnection = stagingContext.CreateRawOpenConnection();
                VerifyIntegrityAndForeignKeys(verifiedConnection, "La copia de seguridad presenta errores de integridad tras la migración.");
                VerifyRequiredTables(verifiedConnection, RequiredPostMigrationTables);
                SqliteDataContext.TryCheckpointWal(verifiedConnection);
            }

            SqliteConnection.ClearAllPools();
            return stagedDbPath;
        }
        catch (SqliteException ex)
        {
            throw new InvalidOperationException("La copia de seguridad no pudo migrarse de forma segura; la base activa no fue modificada.", ex);
        }
    }

    private void TryRollbackFromPreRestore(string? preRestorePath)
    {
        if (string.IsNullOrWhiteSpace(preRestorePath) || !File.Exists(preRestorePath))
            return;

        try
        {
            SqliteConnection.ClearAllPools();
            using (var safetyConnection = new SqliteConnection(BuildConnectionString(preRestorePath, SqliteOpenMode.ReadOnly)))
            using (var liveConnection = _context.CreateRawOpenConnection())
            {
                safetyConnection.Open();
                safetyConnection.BackupDatabase(liveConnection);
            }

            SqliteConnection.ClearAllPools();
            _logger?.Warning($"Rollback automático completado usando el respaldo previo {preRestorePath}.");
        }
        catch (Exception rollbackEx)
        {
            _logger?.Error($"Error crítico durante el rollback automático desde {preRestorePath}.", rollbackEx);
        }
    }

    private static string CopyBackupCandidateToStaging(string fullSource, string stagingDirectory)
    {
        var sourceCopyDir = Path.Combine(stagingDirectory, "source");
        Directory.CreateDirectory(sourceCopyDir);

        var stagedSourcePath = Path.Combine(sourceCopyDir, "candidate.db");
        File.Copy(fullSource, stagedSourcePath, overwrite: true);

        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var sidecarSource = fullSource + suffix;
            if (File.Exists(sidecarSource))
                File.Copy(sidecarSource, stagedSourcePath + suffix, overwrite: true);
        }

        return stagedSourcePath;
    }

    private static void ValidateSqliteFileHeader(string candidatePath)
    {
        var fileInfo = new FileInfo(candidatePath);
        if (fileInfo.Length < MinimumSqliteFileSizeBytes)
            throw new InvalidOperationException("El archivo seleccionado no es una copia de seguridad SQLite válida de StockFlow.");

        var header = new byte[SqliteHeaderMagic.Length];
        using var stream = File.OpenRead(candidatePath);
        var bytesRead = stream.Read(header, 0, header.Length);
        if (bytesRead < SqliteHeaderMagic.Length || !header.SequenceEqual(SqliteHeaderMagic))
            throw new InvalidOperationException("El archivo seleccionado no es una copia de seguridad SQLite válida de StockFlow.");
    }

    private static void ValidateBackupCandidate(string candidatePath)
    {
        ValidateSqliteFileHeader(candidatePath);

        try
        {
            using var connection = new SqliteConnection(BuildConnectionString(candidatePath, SqliteOpenMode.ReadWrite));
            connection.Open();

            VerifyIntegrityAndForeignKeys(connection, "El archivo de copia de seguridad está dañado o tiene referencias rotas.");
            VerifyRequiredTables(connection, RequiredBaseTables);
        }
        catch (SqliteException ex)
        {
            throw new InvalidOperationException("El archivo seleccionado no es una base de datos SQLite válida de StockFlow.", ex);
        }
    }

    private static void VerifyIntegrityAndForeignKeys(SqliteConnection connection, string failureMessage)
    {
        using (var integrityCommand = connection.CreateCommand())
        {
            integrityCommand.CommandText = "PRAGMA integrity_check;";
            var result = integrityCommand.ExecuteScalar()?.ToString();
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(failureMessage);
        }

        using (var fkCommand = connection.CreateCommand())
        {
            fkCommand.CommandText = "PRAGMA foreign_key_check;";
            using var reader = fkCommand.ExecuteReader();
            if (reader.Read())
                throw new InvalidOperationException("El archivo de copia de seguridad contiene violaciones de integridad referencial.");
        }
    }

    private static void VerifyRequiredTables(SqliteConnection connection, IReadOnlyList<string> requiredTables)
    {
        var existingTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var tablesCommand = connection.CreateCommand())
        {
            tablesCommand.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            using var reader = tablesCommand.ExecuteReader();
            while (reader.Read())
                existingTables.Add(reader.GetString(0));
        }

        foreach (var requiredTable in requiredTables)
        {
            if (!existingTables.Contains(requiredTable))
                throw new InvalidOperationException("El archivo seleccionado no contiene un esquema válido de StockFlow.");
        }
    }

    private static void PruneOldPreRestoreBackups(string backupsDir)
    {
        var preRestoreFiles = new DirectoryInfo(backupsDir)
            .GetFiles("pre-restore-*.db")
            .OrderByDescending(file => file.CreationTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Skip(RetainedPreRestoreCopies)
            .ToList();

        foreach (var oldFile in preRestoreFiles)
            TryDeleteFile(oldFile.FullName);
    }

    private static void TryDeleteFile(string path)
    {
        if (!File.Exists(path))
            return;

        try
        {
            File.Delete(path);
        }
        catch
        {
            // Ignore best-effort cleanup of temporary or old backup files.
        }
    }

    private static void TryDeleteDirectory(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
            return;

        try
        {
            Directory.Delete(directoryPath, recursive: true);
        }
        catch
        {
            // Ignore best-effort cleanup of temporary staging directories.
        }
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
}
