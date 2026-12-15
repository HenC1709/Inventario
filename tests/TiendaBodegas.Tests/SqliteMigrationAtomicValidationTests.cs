using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using Xunit;

namespace TiendaBodegas.Tests;

public sealed class SqliteMigrationAtomicValidationTests : IDisposable
{
    private readonly string _tempRoot;

    public SqliteMigrationAtomicValidationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"StockFlow_AtomicMig_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void Migrate_ValidDatabase_AppliesAllVersionsAndRemainsIdempotent()
    {
        var dbDir = Path.Combine(_tempRoot, "valid-db");
        using var context = new SqliteDataContext(dbDir);

        SqliteSchemaMigrator.Migrate(context);
        var versionsFirst = SqliteSchemaMigrator.GetAppliedVersions(context);
        Assert.Equal(Enumerable.Range(1, 24).ToArray(), versionsFirst.ToArray());

        var schemaSnapshotBefore = DumpSchema(context);
        AssertIntegrityAndForeignKeys(context);

        // Re-running on an up-to-date DB must be a clean no-op.
        SqliteSchemaMigrator.Migrate(context);
        Assert.Equal(versionsFirst, SqliteSchemaMigrator.GetAppliedVersions(context));
        Assert.Equal(schemaSnapshotBefore, DumpSchema(context));
        AssertIntegrityAndForeignKeys(context);
    }

    [Fact]
    public void Migrate_V18_WithInvalidLegacyForeignKey_RollsBackAtomicallyRestoresForeignKeysAndSucceedsAfterFix()
    {
        var dbDir = Path.Combine(_tempRoot, "legacy-v17-invalid");
        using var context = new SqliteDataContext(dbDir);

        // Prepare a valid database at v17 (prior to v18 which introduces FKs on Dispatches).
        PrepareDatabaseAtVersion(context, maxVersion: 17);

        // Insert a valid product and an orphan dispatch referencing a non-existent MovementId (9999) and ProductId (8888).
        using (var seedConn = context.CreateRawOpenConnection())
        using (var cmd = seedConn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO Products (Name, SKU, Category, SupplierId, PurchasePrice, SalePrice, MinStock)
                VALUES ('Producto Legacy', 'SKU-LEG-1', 'Alimentos', NULL, '5.00', '9.00', 2);

                INSERT INTO StockMovements (Date, ProductId, Quantity, MovementType, Notes)
                VALUES ('2026-01-01T10:00:00', 1, 10, 0, 'Entrada legacy');

                INSERT INTO Dispatches (
                    CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity,
                    UnitPrice, SubtotalAmount, TotalAmount, PaymentMethod, Status, RecipientName, DestinationAddress
                )
                VALUES (
                    '2026-01-02T10:00:00', '2026-01-02T10:00:00', 9999, 8888, 'SKU-ORPHAN', 'Producto Inexistente', 1,
                    '9.00', '9.00', '9.00', 0, 0, 'Cliente Legacy', 'Calle 1'
                );
                """;
            cmd.ExecuteNonQuery();
        }

        var schemaBeforeFailure = DumpSchema(context);
        var dispatchesBeforeFailure = DumpTableRows(context, "SELECT Id, MovementId, ProductId, RecipientName FROM Dispatches ORDER BY Id;");

        // Attempt migration to latest on an explicit connection so we can assert PRAGMA foreign_keys on that exact connection.
        using (var migrationConn = context.CreateRawOpenConnection())
        {
            var ex = Assert.Throws<InvalidOperationException>(() => SqliteSchemaMigrator.Migrate(migrationConn));
            Assert.Contains("v18", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Dispatches", ex.Message, StringComparison.OrdinalIgnoreCase);

            // PRAGMA foreign_keys must be restored to ON even after the exception.
            Assert.Equal(1L, ReadForeignKeysPragma(migrationConn));
            AssertForeignKeyEnforcementActive(migrationConn);
        }

        // v18 must NOT be recorded in SchemaVersions; schema and inconsistent data must be rolled back untouched.
        Assert.Equal(Enumerable.Range(1, 17).ToArray(), SqliteSchemaMigrator.GetAppliedVersions(context).ToArray());
        Assert.Equal(schemaBeforeFailure, DumpSchema(context));
        Assert.Equal(dispatchesBeforeFailure, DumpTableRows(context, "SELECT Id, MovementId, ProductId, RecipientName FROM Dispatches ORDER BY Id;"));
        Assert.False(TableExists(context, "AppMetadata"));

        // Resolve the invalid relation in the test DB and retry migration -> succeeds through v24.
        using (var fixConn = context.CreateRawOpenConnection())
        using (var cmd = fixConn.CreateCommand())
        {
            cmd.CommandText = "UPDATE Dispatches SET MovementId = 1, ProductId = 1 WHERE Id = 1;";
            cmd.ExecuteNonQuery();
        }

        SqliteSchemaMigrator.Migrate(context);
        Assert.Equal(Enumerable.Range(1, 24).ToArray(), SqliteSchemaMigrator.GetAppliedVersions(context).ToArray());
        Assert.True(TableExists(context, "AppMetadata"));
        AssertIntegrityAndForeignKeys(context);

        // Idempotent re-run after recovery.
        var schemaAfterRecovery = DumpSchema(context);
        SqliteSchemaMigrator.Migrate(context);
        Assert.Equal(schemaAfterRecovery, DumpSchema(context));
    }

    [Fact]
    public void Migrate_V21_WithInvalidForeignKey_RollsBackAtomicallyRestoresForeignKeysAndSucceedsAfterFix()
    {
        var dbDir = Path.Combine(_tempRoot, "legacy-v20-invalid");
        using var context = new SqliteDataContext(dbDir);

        // Prepare a valid database at v20 (prior to v21 which rebuilds StockMovements with foreign_keys = OFF).
        PrepareDatabaseAtVersion(context, maxVersion: 20);

        // Inject an inconsistent legacy StockMovements row pointing to a non-existent ProductId (7777).
        using (var seedConn = context.CreateRawOpenConnection())
        {
            using (var fkOff = seedConn.CreateCommand())
            {
                fkOff.CommandText = "PRAGMA foreign_keys = OFF;";
                fkOff.ExecuteNonQuery();
            }

            using (var insertCmd = seedConn.CreateCommand())
            {
                insertCmd.CommandText = """
                    INSERT INTO Products (Name, SKU, Category, SupplierId, PurchasePrice, SalePrice, MinStock)
                    VALUES ('Producto V20', 'SKU-V20-1', 'Hogar', NULL, '2.00', '4.00', 1);

                    INSERT INTO StockMovements (Date, ProductId, Quantity, MovementType, OriginType, Notes)
                    VALUES ('2026-01-01T10:00:00', 1, 5, 0, 0, 'Movimiento valido');

                    INSERT INTO StockMovements (Date, ProductId, Quantity, MovementType, OriginType, Notes)
                    VALUES ('2026-01-02T10:00:00', 7777, 2, 0, 0, 'Movimiento huerfano');
                    """;
                insertCmd.ExecuteNonQuery();
            }

            using (var fkOn = seedConn.CreateCommand())
            {
                fkOn.CommandText = "PRAGMA foreign_keys = ON;";
                fkOn.ExecuteNonQuery();
            }
        }

        var schemaBeforeFailure = DumpSchema(context);
        var movementsBeforeFailure = DumpTableRows(context, "SELECT Id, ProductId, Quantity, Notes FROM StockMovements ORDER BY Id;");

        using (var migrationConn = context.CreateRawOpenConnection())
        {
            var ex = Assert.Throws<InvalidOperationException>(() => SqliteSchemaMigrator.Migrate(migrationConn));
            Assert.Contains("v21", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("StockMovements", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Products", ex.Message, StringComparison.OrdinalIgnoreCase);

            // PRAGMA foreign_keys must be restored to ON on the exact same connection.
            Assert.Equal(1L, ReadForeignKeysPragma(migrationConn));
            AssertForeignKeyEnforcementActive(migrationConn);
        }

        // v21 must NOT be in SchemaVersions; v20 schema and rows (including the orphan row) must remain untouched.
        Assert.Equal(Enumerable.Range(1, 20).ToArray(), SqliteSchemaMigrator.GetAppliedVersions(context).ToArray());
        Assert.Equal(schemaBeforeFailure, DumpSchema(context));
        Assert.Equal(movementsBeforeFailure, DumpTableRows(context, "SELECT Id, ProductId, Quantity, Notes FROM StockMovements ORDER BY Id;"));
        Assert.False(TableExists(context, "StockMovements_New"));

        // Confirm v21 CHECK (OriginType = 4) was rolled back (still rejects OriginType = 4 under v19/v20 schema).
        using (var checkConn = context.CreateRawOpenConnection())
        using (var cmd = checkConn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO StockMovements (Date, ProductId, Quantity, MovementType, OriginType) VALUES ('2026-01-03', 1, 1, 0, 4);";
            Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
        }

        // Fix the orphan record and retry -> succeeds cleanly through v24 and enables OriginType = 4.
        using (var fixConn = context.CreateRawOpenConnection())
        using (var cmd = fixConn.CreateCommand())
        {
            cmd.CommandText = "UPDATE StockMovements SET ProductId = 1 WHERE ProductId = 7777;";
            cmd.ExecuteNonQuery();
        }

        SqliteSchemaMigrator.Migrate(context);
        Assert.Equal(Enumerable.Range(1, 24).ToArray(), SqliteSchemaMigrator.GetAppliedVersions(context).ToArray());
        AssertIntegrityAndForeignKeys(context);

        using (var postConn = context.CreateRawOpenConnection())
        using (var cmd = postConn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO StockMovements (Date, ProductId, Quantity, MovementType, OriginType) VALUES ('2026-01-03', 1, 1, 0, 4);";
            cmd.ExecuteNonQuery();
        }
    }

    private static void PrepareDatabaseAtVersion(SqliteDataContext context, int maxVersion)
    {
        // Pre-seed SchemaVersions with versions > maxVersion so Migrate applies only 1..maxVersion cleanly,
        // then remove the placeholder rows > maxVersion to yield a real database paused at maxVersion.
        using var conn = context.CreateRawOpenConnection();
        using (var createCmd = conn.CreateCommand())
        {
            createCmd.CommandText = """
                CREATE TABLE IF NOT EXISTS SchemaVersions (
                    Version INTEGER PRIMARY KEY,
                    Description TEXT NOT NULL,
                    AppliedAtUtc TEXT NOT NULL
                );
                """;
            createCmd.ExecuteNonQuery();
        }

        for (var v = maxVersion + 1; v <= 24; v++)
        {
            using var skipCmd = conn.CreateCommand();
            skipCmd.CommandText = "INSERT INTO SchemaVersions (Version, Description, AppliedAtUtc) VALUES (@V, 'placeholder', '2026-01-01T00:00:00Z');";
            skipCmd.Parameters.AddWithValue("@V", v);
            skipCmd.ExecuteNonQuery();
        }

        SqliteSchemaMigrator.Migrate(conn);

        using (var cleanCmd = conn.CreateCommand())
        {
            cleanCmd.CommandText = "DELETE FROM SchemaVersions WHERE Version > @MaxVersion;";
            cleanCmd.Parameters.AddWithValue("@MaxVersion", maxVersion);
            cleanCmd.ExecuteNonQuery();
        }

        Assert.Equal(Enumerable.Range(1, maxVersion).ToArray(), SqliteSchemaMigrator.GetAppliedVersions(context).ToArray());
    }

    private static long ReadForeignKeysPragma(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys;";
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void AssertForeignKeyEnforcementActive(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT INTO StockMovements (Date, ProductId, Quantity, MovementType) VALUES ('2026-01-05', 999999, 1, 0);";
        Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
    }

    private static void AssertIntegrityAndForeignKeys(SqliteDataContext context)
    {
        using var conn = context.CreateRawOpenConnection();
        using (var integrity = conn.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check;";
            Assert.Equal("ok", Convert.ToString(integrity.ExecuteScalar(), CultureInfo.InvariantCulture));
        }

        using (var fk = conn.CreateCommand())
        {
            fk.CommandText = "PRAGMA foreign_key_check;";
            using var reader = fk.ExecuteReader();
            Assert.False(reader.Read(), "PRAGMA foreign_key_check detecto violaciones.");
        }
    }

    private static bool TableExists(SqliteDataContext context, string tableName)
    {
        using var conn = context.CreateRawOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @Name;";
        cmd.Parameters.AddWithValue("@Name", tableName);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static string DumpSchema(SqliteDataContext context)
    {
        var sb = new StringBuilder();
        using var conn = context.CreateRawOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT type, name, tbl_name, COALESCE(sql, '')
            FROM sqlite_master
            WHERE name NOT LIKE 'sqlite_%'
            ORDER BY type, name;
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            sb.AppendLine($"{reader.GetString(0)}|{reader.GetString(1)}|{reader.GetString(2)}|{reader.GetString(3)}");
        }

        return sb.ToString();
    }

    private static string DumpTableRows(SqliteDataContext context, string sql)
    {
        var sb = new StringBuilder();
        using var conn = context.CreateRawOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var cols = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
                cols[i] = reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? string.Empty;
            sb.AppendLine(string.Join("|", cols));
        }

        return sb.ToString();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch
            {
            }
        }
    }
}
