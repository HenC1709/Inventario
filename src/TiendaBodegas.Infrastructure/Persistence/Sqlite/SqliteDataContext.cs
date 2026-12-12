using System.Data;
using System.IO;
using Microsoft.Data.Sqlite;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

/// <summary>
/// SQLite-backed data context managing the local database path, connection lifecycle,
/// ambient transactions, and schema initialization.
/// </summary>
public class SqliteDataContext : IDisposable
{
    private sealed record AmbientTransaction(SqliteConnection Connection, SqliteTransaction Transaction);

    private readonly object _schemaLock = new();
    private readonly AsyncLocal<AmbientTransaction?> _ambientTransaction = new();
    private bool _schemaInitialized;
    private bool _disposed;

    /// <summary>
    /// Gets the directory containing the local SQLite database file.
    /// </summary>
    public string DataDirectory { get; }

    /// <summary>
    /// Gets the full path to the <c>tiendabodegas.db</c> SQLite database file.
    /// </summary>
    public string DatabasePath { get; }

    /// <summary>
    /// Gets the SQLite connection string configured with pooling disabled to prevent file locking on Windows.
    /// </summary>
    public string ConnectionString { get; }

    /// <summary>
    /// Initializes a new SQLite data context targeting the given directory, or the default application data folder.
    /// </summary>
    public SqliteDataContext(string? dataDirectory = null)
    {
        DataDirectory = AppDataPaths.ResolveDataDirectory(dataDirectory);

        DatabasePath = Path.Combine(DataDirectory, "tiendabodegas.db");
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
    }

    /// <summary>
    /// Ensures that the versioned relational schema has been created and migrated to the latest version.
    /// </summary>
    public void InitializeSchema()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_schemaInitialized)
            return;

        lock (_schemaLock)
        {
            if (_schemaInitialized)
                return;

            EnableWalMode();
            SqliteSchemaMigrator.Migrate(this);
            _schemaInitialized = true;
        }
    }

    /// <summary>
    /// Ensures schema initialization and returns an open <see cref="SqliteConnection"/> with foreign keys enabled.
    /// </summary>
    public SqliteConnection CreateOpenConnection()
    {
        InitializeSchema();
        return CreateRawOpenConnection();
    }

    /// <summary>
    /// Executes <paramref name="work"/> inside a <c>BEGIN IMMEDIATE</c> transaction, joining an active outer transaction if present.
    /// </summary>
    public void ExecuteInTransaction(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        ExecuteInTransaction(() =>
        {
            work();
            return true;
        });
    }

    /// <summary>
    /// Executes <paramref name="work"/> inside a <c>BEGIN IMMEDIATE</c> transaction and returns its result,
    /// joining an active outer transaction if present.
    /// </summary>
    public T ExecuteInTransaction<T>(Func<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_ambientTransaction.Value != null)
            return work();

        InitializeSchema();

        using var connection = CreateRawOpenConnection();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable, deferred: false);
        _ambientTransaction.Value = new AmbientTransaction(connection, transaction);

        try
        {
            var result = work();
            transaction.Commit();
            return result;
        }
        catch
        {
            try
            {
                transaction.Rollback();
            }
            catch (InvalidOperationException)
            {
                // Transaction was already completed or rolled back by SQLite.
            }

            throw;
        }
        finally
        {
            _ambientTransaction.Value = null;
        }
    }

    /// <summary>
    /// Returns a lease over the active ambient transaction connection, or opens a dedicated connection when outside a transaction.
    /// </summary>
    internal SqliteConnectionLease AcquireConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var ambient = _ambientTransaction.Value;
        if (ambient != null)
            return new SqliteConnectionLease(ambient.Connection, ambient.Transaction, ownsConnection: false);

        return new SqliteConnectionLease(CreateOpenConnection(), transaction: null, ownsConnection: true);
    }

    /// <summary>
    /// Opens a <see cref="SqliteConnection"/> with foreign keys and busy timeout configured without triggering recursive schema checks.
    /// </summary>
    internal SqliteConnection CreateRawOpenConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var connection = new SqliteConnection(ConnectionString);
        connection.Open();

        using var pragmaCommand = connection.CreateCommand();
        pragmaCommand.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = NORMAL;";
        pragmaCommand.ExecuteNonQuery();

        return connection;
    }

    /// <summary>
    /// Reads a persisted application metadata value by key, participating in any active ambient transaction.
    /// </summary>
    public string? GetMetadata(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        using var lease = AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "SELECT Value FROM AppMetadata WHERE Key = @Key;";
        command.Parameters.AddWithValue("@Key", key);
        return command.ExecuteScalar() as string;
    }

    /// <summary>
    /// Persists an application metadata value by key, participating in any active ambient transaction.
    /// </summary>
    public void SetMetadata(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        using var lease = AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO AppMetadata (Key, Value)
            VALUES (@Key, @Value);
            """;
        command.Parameters.AddWithValue("@Key", key);
        command.Parameters.AddWithValue("@Value", value);
        command.ExecuteNonQuery();
    }

    private void EnableWalMode()
    {
        using var connection = CreateRawOpenConnection();
        using var pragmaCommand = connection.CreateCommand();
        pragmaCommand.CommandText = "PRAGMA journal_mode = WAL;";
        pragmaCommand.ExecuteNonQuery();
    }

    internal static void TryCheckpointWal(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Clears any residual SQLite connection pools and marks the context as disposed.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        SqliteConnection.ClearAllPools();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Lightweight connection lease that automatically attaches commands to any active ambient <see cref="SqliteTransaction"/>
/// and only disposes the underlying connection when owned by the caller.
/// </summary>
internal readonly struct SqliteConnectionLease : IDisposable
{
    private readonly bool _ownsConnection;

    public SqliteConnection Connection { get; }
    public SqliteTransaction? Transaction { get; }

    public SqliteConnectionLease(SqliteConnection connection, SqliteTransaction? transaction, bool ownsConnection)
    {
        Connection = connection;
        Transaction = transaction;
        _ownsConnection = ownsConnection;
    }

    public SqliteCommand CreateCommand()
    {
        var command = Connection.CreateCommand();
        command.Transaction = Transaction;
        return command;
    }

    public void Dispose()
    {
        if (_ownsConnection)
            Connection.Dispose();
    }
}
