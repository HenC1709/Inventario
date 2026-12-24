namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

public static partial class SqliteSchemaMigrator
{
    private static SchemaMigration[] GetMigrationsV29() =>
    [
        new SchemaMigration(
            Version: 29,
            Description: "Add explicit financial collection, refund attribution, and pre-v29 legacy guard columns to Dispatches",
            Sql: """
                ALTER TABLE Dispatches ADD COLUMN CollectedAt TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN CollectedByGuid TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN CollectedByName TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN CollectedAmount TEXT NULL;
                ALTER TABLE Dispatches ADD COLUMN CollectedPaymentMethod INTEGER NULL;
                ALTER TABLE Dispatches ADD COLUMN RefundedAt TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN RefundedByGuid TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN RefundedByName TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN RefundedPaymentMethod INTEGER NULL;
                ALTER TABLE Dispatches ADD COLUMN IsLegacyPreV29 INTEGER NOT NULL DEFAULT 0 CHECK (IsLegacyPreV29 IN (0, 1));

                UPDATE Dispatches
                SET IsLegacyPreV29 = 1
                WHERE Status IN (1, 2) AND SalePaymentMethod <> 5;

                CREATE INDEX IF NOT EXISTS IX_Dispatches_CollectedByDate
                    ON Dispatches (CollectedByGuid COLLATE NOCASE, CollectedAt)
                    WHERE CollectedAt <> '';

                CREATE INDEX IF NOT EXISTS IX_Dispatches_RefundedByDate
                    ON Dispatches (RefundedByGuid COLLATE NOCASE, RefundedAt)
                    WHERE RefundedAt <> '';
                """)
    ];
}
