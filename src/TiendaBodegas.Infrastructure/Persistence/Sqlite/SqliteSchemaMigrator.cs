using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Manages versioned SQLite schema migrations using the <c>SchemaVersions</c> tracking table.
/// </summary>
public static partial class SqliteSchemaMigrator
{
    private sealed record SchemaMigration(int Version, string Description, string Sql, bool RequiresForeignKeysDisabled = false);

    private static readonly IReadOnlyList<SchemaMigration> Migrations =
    [
        .. GetMigrationsV01ToV08(),
        .. GetMigrationsV09ToV17(),
        .. GetMigrationsV18ToV24(),
        .. GetMigrationsV25ToV26(),
        .. GetMigrationsV26ToV28(),
        .. GetMigrationsV29()
    ];

    /// <summary>
    /// Creates the <c>SchemaVersions</c> table if needed and applies all pending schema migrations transactionally.
    /// </summary>
    public static void Migrate(SqliteDataContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        using var connection = context.CreateRawOpenConnection();
        Migrate(connection);
    }

    internal static void Migrate(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        EnsureVersionTable(connection);

        var appliedVersions = ReadAppliedVersions(connection).ToHashSet();

        foreach (var migration in Migrations.OrderBy(m => m.Version))
        {
            if (appliedVersions.Contains(migration.Version))
                continue;

            if (migration.RequiresForeignKeysDisabled)
            {
                // PRAGMA foreign_keys cannot be toggled inside an active SQLite transaction.
                ExecutePragma(connection, "PRAGMA foreign_keys = OFF;");
            }

            try
            {
                using var transaction = connection.BeginTransaction(IsolationLevel.Serializable, deferred: false);
                if (IsVersionApplied(connection, transaction, migration.Version))
                {
                    transaction.Commit();
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(migration.Sql))
                {
                    using var sqlCommand = connection.CreateCommand();
                    sqlCommand.Transaction = transaction;
                    sqlCommand.CommandText = migration.Sql;
                    sqlCommand.ExecuteNonQuery();
                }

                if (migration.Version == 15)
                    BackfillLegacyStoreCreditAuditLogs(connection, transaction);

                using (var versionCommand = connection.CreateCommand())
                {
                    versionCommand.Transaction = transaction;
                    versionCommand.CommandText = """
                        INSERT INTO SchemaVersions (Version, Description, AppliedAtUtc)
                        VALUES (@Version, @Description, @AppliedAtUtc);
                        """;
                    versionCommand.Parameters.AddWithValue("@Version", migration.Version);
                    versionCommand.Parameters.AddWithValue("@Description", migration.Description);
                    versionCommand.Parameters.AddWithValue("@AppliedAtUtc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    versionCommand.ExecuteNonQuery();
                }

                if (migration.RequiresForeignKeysDisabled)
                    VerifyForeignKeysBeforeCommit(connection, transaction, migration.Version);

                transaction.Commit();
            }
            finally
            {
                if (migration.RequiresForeignKeysDisabled)
                    ExecutePragma(connection, "PRAGMA foreign_keys = ON;");
            }
        }
    }

    private static bool IsVersionApplied(SqliteConnection connection, SqliteTransaction transaction, int version)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM SchemaVersions WHERE Version = @Version;";
        command.Parameters.AddWithValue("@Version", version);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static void ExecutePragma(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void VerifyForeignKeysBeforeCommit(SqliteConnection connection, SqliteTransaction transaction, int migrationVersion)
    {
        var details = new List<string>();
        var totalViolations = 0;

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "PRAGMA foreign_key_check;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                totalViolations++;
                if (details.Count < 5)
                {
                    var table = reader.IsDBNull(0) ? "?" : reader.GetString(0);
                    var rowId = reader.IsDBNull(1) ? "NULL" : Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture);
                    var parent = reader.IsDBNull(2) ? "?" : reader.GetString(2);
                    var fkId = reader.IsDBNull(3) ? "?" : Convert.ToString(reader.GetValue(3), CultureInfo.InvariantCulture);
                    details.Add($"{table}(rowid={rowId}) -> {parent}[fk={fkId}]");
                }
            }
        }

        if (totalViolations > 0)
        {
            var suffix = totalViolations > details.Count ? $" (+{totalViolations - details.Count} más)" : string.Empty;
            throw new InvalidOperationException(
                $"La verificación de integridad referencial falló durante la migración v{migrationVersion} ({totalViolations} violación(es)): {string.Join("; ", details)}{suffix}.");
        }
    }

    /// <summary>
    /// Returns the ordered list of schema migration version numbers currently applied in the database.
    /// </summary>
    public static IReadOnlyList<int> GetAppliedVersions(SqliteDataContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        using var connection = context.CreateRawOpenConnection();
        EnsureVersionTable(connection);
        return ReadAppliedVersions(connection);
    }

    private static void EnsureVersionTable(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS SchemaVersions (
                Version INTEGER PRIMARY KEY,
                Description TEXT NOT NULL,
                AppliedAtUtc TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private static List<int> ReadAppliedVersions(SqliteConnection connection)
    {
        var versions = new List<int>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Version FROM SchemaVersions ORDER BY Version;";

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            versions.Add(reader.GetInt32(0));
        }

        return versions;
    }
}
