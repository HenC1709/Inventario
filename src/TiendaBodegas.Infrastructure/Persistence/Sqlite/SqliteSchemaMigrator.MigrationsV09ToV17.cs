namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

public static partial class SqliteSchemaMigrator
{
    private static SchemaMigration[] GetMigrationsV09ToV17() =>
    [
        new SchemaMigration(
            Version: 9,
            Description: "Add configurable POS payment methods, Addi/Sistecredito commission metadata, and StoreCredit ledger tables",
            Sql: """
                ALTER TABLE Settings ADD COLUMN EnabledPaymentMethods TEXT NOT NULL DEFAULT 'Cash,Transfer,Card,Addi,Sistecredito,StoreCredit';
                ALTER TABLE Settings ADD COLUMN AddiCommissionPercent TEXT NOT NULL DEFAULT '0';
                ALTER TABLE Settings ADD COLUMN SistecreditoCommissionPercent TEXT NOT NULL DEFAULT '0';

                ALTER TABLE StockMovements ADD COLUMN PaymentMethod INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE StockMovements ADD COLUMN PaymentReference TEXT NOT NULL DEFAULT '';
                ALTER TABLE StockMovements ADD COLUMN CustomerName TEXT NOT NULL DEFAULT '';
                ALTER TABLE StockMovements ADD COLUMN CommissionPercent TEXT NOT NULL DEFAULT '0';
                ALTER TABLE StockMovements ADD COLUMN CommissionAmount TEXT NOT NULL DEFAULT '0';
                ALTER TABLE StockMovements ADD COLUMN NetAmount TEXT NOT NULL DEFAULT '0';

                CREATE INDEX IF NOT EXISTS IX_StockMovements_PaymentMethod
                    ON StockMovements (PaymentMethod);

                ALTER TABLE Dispatches ADD COLUMN SalePaymentMethod INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE Dispatches ADD COLUMN CommissionPercent TEXT NOT NULL DEFAULT '0';
                ALTER TABLE Dispatches ADD COLUMN CommissionAmount TEXT NOT NULL DEFAULT '0';

                UPDATE Dispatches
                SET SalePaymentMethod = CASE WHEN PaymentMethod = 1 THEN 1 ELSE 0 END;

                CREATE TABLE IF NOT EXISTS StoreCreditAccounts (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CustomerName TEXT NOT NULL,
                    CustomerDocument TEXT NOT NULL DEFAULT '',
                    CustomerPhone TEXT NOT NULL DEFAULT '',
                    MovementId INTEGER NULL,
                    DispatchId INTEGER NULL,
                    ProductSummary TEXT NOT NULL DEFAULT '',
                    OriginalAmount TEXT NOT NULL,
                    PaidAmount TEXT NOT NULL DEFAULT '0',
                    Status INTEGER NOT NULL DEFAULT 0 CHECK (Status IN (0, 1, 2)),
                    CreatedAt TEXT NOT NULL,
                    DueDate TEXT NOT NULL DEFAULT '',
                    UpdatedAt TEXT NOT NULL,
                    Notes TEXT NOT NULL DEFAULT '',
                    CreatedByGuid TEXT NOT NULL DEFAULT '',
                    CreatedByName TEXT NOT NULL DEFAULT 'Sistema'
                );

                CREATE INDEX IF NOT EXISTS IX_StoreCreditAccounts_Status
                    ON StoreCreditAccounts (Status);

                CREATE INDEX IF NOT EXISTS IX_StoreCreditAccounts_CustomerName
                    ON StoreCreditAccounts (CustomerName);

                CREATE INDEX IF NOT EXISTS IX_StoreCreditAccounts_DispatchId
                    ON StoreCreditAccounts (DispatchId);

                CREATE TABLE IF NOT EXISTS StoreCreditPayments (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    StoreCreditAccountId INTEGER NOT NULL,
                    Date TEXT NOT NULL,
                    Amount TEXT NOT NULL,
                    PaymentMethod INTEGER NOT NULL DEFAULT 0,
                    ReferenceCode TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    ReceivedByGuid TEXT NOT NULL DEFAULT '',
                    ReceivedByName TEXT NOT NULL DEFAULT 'Sistema',
                    FOREIGN KEY (StoreCreditAccountId) REFERENCES StoreCreditAccounts (Id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS IX_StoreCreditPayments_AccountId
                    ON StoreCreditPayments (StoreCreditAccountId);

                CREATE INDEX IF NOT EXISTS IX_StoreCreditPayments_Date
                    ON StoreCreditPayments (Date);
                """),
        new SchemaMigration(
            Version: 10,
            Description: "Add CreditFeeMode setting (AddToCustomer vs DeductFromStore) and FeeAddedToCustomer flags",
            Sql: """
                ALTER TABLE Settings ADD COLUMN CreditFeeMode INTEGER NOT NULL DEFAULT 0 CHECK (CreditFeeMode IN (0, 1));

                ALTER TABLE StockMovements ADD COLUMN FeeAddedToCustomer INTEGER NOT NULL DEFAULT 0 CHECK (FeeAddedToCustomer IN (0, 1));
                ALTER TABLE Dispatches ADD COLUMN FeeAddedToCustomer INTEGER NOT NULL DEFAULT 0 CHECK (FeeAddedToCustomer IN (0, 1));
                """),
        new SchemaMigration(
            Version: 11,
            Description: "Add hashed administrator master recovery key and persistent recovery lockout columns to Users",
            Sql: """
                ALTER TABLE Users ADD COLUMN RecoveryKeyHash TEXT NULL;
                ALTER TABLE Users ADD COLUMN RecoveryFailedAttempts INTEGER NOT NULL DEFAULT 0 CHECK (RecoveryFailedAttempts >= 0);
                ALTER TABLE Users ADD COLUMN RecoveryLockedUntilUtc TEXT NULL;
                """),
        new SchemaMigration(
            Version: 12,
            Description: "Add UnitPrice snapshot on StockMovements and CurrencyCode across financial tables",
            Sql: """
                ALTER TABLE StockMovements ADD COLUMN UnitPrice TEXT NULL;
                ALTER TABLE StockMovements ADD COLUMN CurrencyCode TEXT NOT NULL DEFAULT '';
                UPDATE StockMovements
                SET UnitPrice = (
                        SELECT CASE WHEN StockMovements.MovementType = 1 THEN Products.SalePrice ELSE Products.PurchasePrice END
                        FROM Products
                        WHERE Products.Id = StockMovements.ProductId
                    ),
                    CurrencyCode = COALESCE((SELECT CurrencyCode FROM Settings WHERE Id = 1), 'USD')
                WHERE UnitPrice IS NULL;

                ALTER TABLE Dispatches ADD COLUMN CurrencyCode TEXT NOT NULL DEFAULT '';
                UPDATE Dispatches
                SET CurrencyCode = COALESCE((SELECT CurrencyCode FROM Settings WHERE Id = 1), 'USD')
                WHERE CurrencyCode = '';

                ALTER TABLE StoreCreditAccounts ADD COLUMN CurrencyCode TEXT NOT NULL DEFAULT '';
                UPDATE StoreCreditAccounts
                SET CurrencyCode = COALESCE((SELECT CurrencyCode FROM Settings WHERE Id = 1), 'USD')
                WHERE CurrencyCode = '';

                ALTER TABLE StoreCreditPayments ADD COLUMN CurrencyCode TEXT NOT NULL DEFAULT '';
                UPDATE StoreCreditPayments
                SET CurrencyCode = COALESCE((SELECT CurrencyCode FROM Settings WHERE Id = 1), 'USD')
                WHERE CurrencyCode = '';
                """),
        new SchemaMigration(
            Version: 13,
            Description: "Add InstallmentCount and InstallmentFrequency columns to StoreCreditAccounts",
            Sql: """
                ALTER TABLE StoreCreditAccounts ADD COLUMN InstallmentCount INTEGER NOT NULL DEFAULT 1 CHECK (InstallmentCount >= 1 AND InstallmentCount <= 24);
                ALTER TABLE StoreCreditAccounts ADD COLUMN InstallmentFrequency INTEGER NOT NULL DEFAULT 0 CHECK (InstallmentFrequency IN (0, 1));
                """),
        new SchemaMigration(
            Version: 14,
            Description: "Add store credit settlement tracking, idempotency/reversals on StoreCreditPayments, and persistent StoreCreditAuditLogs",
            Sql: """
                ALTER TABLE StoreCreditAccounts ADD COLUMN SettledAt TEXT NOT NULL DEFAULT '';
                UPDATE StoreCreditAccounts SET SettledAt = UpdatedAt WHERE Status = 1 AND SettledAt = '';
                ALTER TABLE StoreCreditAccounts ADD COLUMN CustomerCreditBalance TEXT NOT NULL DEFAULT '0';
                ALTER TABLE StoreCreditAccounts ADD COLUMN Version INTEGER NOT NULL DEFAULT 1;

                ALTER TABLE StoreCreditPayments ADD COLUMN EntryKind INTEGER NOT NULL DEFAULT 0;
                UPDATE StoreCreditPayments SET EntryKind = 3 WHERE CAST(Amount AS REAL) < 0;
                ALTER TABLE StoreCreditPayments ADD COLUMN OperationId TEXT NOT NULL DEFAULT '';
                ALTER TABLE StoreCreditPayments ADD COLUMN ReversedPaymentId INTEGER NULL;
                ALTER TABLE StoreCreditPayments ADD COLUMN ReceiptCode TEXT NOT NULL DEFAULT '';
                ALTER TABLE StoreCreditPayments ADD COLUMN TenderedAmount TEXT NOT NULL DEFAULT '';
                ALTER TABLE StoreCreditPayments ADD COLUMN ExcessAmount TEXT NOT NULL DEFAULT '0';
                ALTER TABLE StoreCreditPayments ADD COLUMN OverpaymentMode INTEGER NOT NULL DEFAULT 0;

                CREATE UNIQUE INDEX IF NOT EXISTS UX_StoreCreditPayments_OperationId
                    ON StoreCreditPayments (OperationId)
                    WHERE OperationId <> '';

                CREATE UNIQUE INDEX IF NOT EXISTS UX_StoreCreditPayments_ReversedPaymentId
                    ON StoreCreditPayments (ReversedPaymentId)
                    WHERE ReversedPaymentId IS NOT NULL;

                CREATE TABLE IF NOT EXISTS StoreCreditAuditLogs (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    TransactionId TEXT NOT NULL UNIQUE,
                    StoreCreditAccountId INTEGER NOT NULL,
                    PaymentId INTEGER NULL,
                    EventType TEXT NOT NULL,
                    OccurredAt TEXT NOT NULL,
                    ActorGuid TEXT NOT NULL DEFAULT '',
                    ActorName TEXT NOT NULL DEFAULT 'Sistema',
                    PreviousBalance TEXT NOT NULL,
                    NewBalance TEXT NOT NULL,
                    Amount TEXT NOT NULL,
                    PaymentMethod INTEGER NULL,
                    PreviousStatus INTEGER NOT NULL,
                    NewStatus INTEGER NOT NULL,
                    ReceiptReference TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    CurrencyCode TEXT NOT NULL DEFAULT '',
                    FOREIGN KEY (StoreCreditAccountId) REFERENCES StoreCreditAccounts (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (PaymentId) REFERENCES StoreCreditPayments (Id) ON DELETE RESTRICT
                );

                CREATE INDEX IF NOT EXISTS IX_StoreCreditAuditLogs_AccountId
                    ON StoreCreditAuditLogs (StoreCreditAccountId);

                CREATE INDEX IF NOT EXISTS IX_StoreCreditAuditLogs_OccurredAt
                    ON StoreCreditAuditLogs (OccurredAt);
                """),
        new SchemaMigration(
            Version: 15,
            Description: "Backfill persistent StoreCreditAuditLogs for legacy pre-v14 store credit accounts and payments",
            Sql: string.Empty),
        new SchemaMigration(
            Version: 16,
            Description: "Add immutable ProductSku snapshot to StockMovements for stable receipt QR verification",
            Sql: """
                ALTER TABLE StockMovements ADD COLUMN ProductSku TEXT NOT NULL DEFAULT '';

                UPDATE StockMovements
                SET ProductSku = COALESCE(
                    (SELECT SKU FROM Products WHERE Products.Id = StockMovements.ProductId),
                    '')
                WHERE ProductSku = '';
                """),
        new SchemaMigration(
            Version: 17,
            Description: "Add persistent failed-login counters and temporary login lockout timestamp to Users",
            Sql: """
                ALTER TABLE Users ADD COLUMN FailedLoginAttempts INTEGER NOT NULL DEFAULT 0 CHECK (FailedLoginAttempts >= 0);
                ALTER TABLE Users ADD COLUMN LoginLockedUntilUtc TEXT NULL;
                """)
    ];
}
