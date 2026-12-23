namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

public static partial class SqliteSchemaMigrator
{
    private static SchemaMigration[] GetMigrationsV25ToV26() =>
    [
        new SchemaMigration(
            Version: 25,
            Description: "Add CashClosures table for per-employee shift cash reconciliation snapshots",
            Sql: """
                CREATE TABLE IF NOT EXISTS CashClosures (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    EmployeeGuid TEXT NOT NULL,
                    EmployeeName TEXT NOT NULL,
                    PeriodStart TEXT NOT NULL,
                    PeriodEnd TEXT NOT NULL,
                    ClosedAt TEXT NOT NULL,
                    CurrencyCode TEXT NOT NULL DEFAULT 'USD',
                    OpeningFloat TEXT NOT NULL DEFAULT '0',
                    CashSalesAmount TEXT NOT NULL DEFAULT '0',
                    CashCreditPaymentsAmount TEXT NOT NULL DEFAULT '0',
                    CashRefundsAmount TEXT NOT NULL DEFAULT '0',
                    ExpectedCash TEXT NOT NULL DEFAULT '0',
                    CountedCash TEXT NOT NULL DEFAULT '0',
                    CashDifference TEXT NOT NULL DEFAULT '0',
                    TransferAmount TEXT NOT NULL DEFAULT '0',
                    CardAmount TEXT NOT NULL DEFAULT '0',
                    AddiAmount TEXT NOT NULL DEFAULT '0',
                    SistecreditoAmount TEXT NOT NULL DEFAULT '0',
                    StoreCreditSalesAmount TEXT NOT NULL DEFAULT '0',
                    SalesCount INTEGER NOT NULL DEFAULT 0 CHECK (SalesCount >= 0),
                    CreditPaymentsCount INTEGER NOT NULL DEFAULT 0 CHECK (CreditPaymentsCount >= 0),
                    Notes TEXT NOT NULL DEFAULT '',
                    ClosedByGuid TEXT NOT NULL DEFAULT '',
                    ClosedByName TEXT NOT NULL DEFAULT 'Sistema'
                );

                CREATE INDEX IF NOT EXISTS IX_CashClosures_EmployeeGuid
                    ON CashClosures (EmployeeGuid COLLATE NOCASE);

                CREATE INDEX IF NOT EXISTS IX_CashClosures_ClosedAt
                    ON CashClosures (ClosedAt);

                CREATE INDEX IF NOT EXISTS IX_CashClosures_EmployeePeriodEnd
                    ON CashClosures (EmployeeGuid COLLATE NOCASE, PeriodEnd);
                """)
    ];
}
