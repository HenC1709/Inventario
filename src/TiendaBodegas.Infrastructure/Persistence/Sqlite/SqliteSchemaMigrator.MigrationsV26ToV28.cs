namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

public static partial class SqliteSchemaMigrator
{
    private static SchemaMigration[] GetMigrationsV26ToV28() =>
    [
        new SchemaMigration(
            Version: 26,
            Description: "Add User.IsOwner single-owner guard, Customers, CustomerCreditLines, and CreditAuthorizationRequests tables",
            Sql: """
                ALTER TABLE Users ADD COLUMN IsOwner INTEGER NOT NULL DEFAULT 0 CHECK (IsOwner IN (0, 1));

                UPDATE Users
                SET IsOwner = 1
                WHERE Role = 0;

                CREATE UNIQUE INDEX IF NOT EXISTS UX_Users_SingleOwner
                    ON Users (IsOwner)
                    WHERE IsOwner = 1;

                CREATE TABLE IF NOT EXISTS Customers (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CustomerGuid TEXT NOT NULL,
                    DocumentType INTEGER NOT NULL CHECK (DocumentType IN (0, 1)),
                    DocumentNumber TEXT NOT NULL,
                    CanonicalDocument TEXT NOT NULL,
                    FullName TEXT NOT NULL,
                    Phone TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    CreatedAtUtc TEXT NOT NULL,
                    UpdatedAtUtc TEXT NOT NULL,
                    CreatedByGuid TEXT NOT NULL DEFAULT '',
                    CreatedByName TEXT NOT NULL DEFAULT 'Sistema'
                );

                CREATE UNIQUE INDEX IF NOT EXISTS UX_Customers_CustomerGuid
                    ON Customers (CustomerGuid COLLATE NOCASE);

                CREATE UNIQUE INDEX IF NOT EXISTS UX_Customers_CanonicalDocument
                    ON Customers (CanonicalDocument COLLATE NOCASE);

                CREATE TABLE IF NOT EXISTS CustomerCreditLines (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CustomerId INTEGER NOT NULL,
                    Status INTEGER NOT NULL DEFAULT 0 CHECK (Status IN (0, 1, 2, 3)),
                    ApprovedLimit TEXT NOT NULL DEFAULT '0',
                    CurrencyCode TEXT NOT NULL DEFAULT 'COP',
                    ApprovedAtUtc TEXT NOT NULL DEFAULT '',
                    OwnerGuid TEXT NOT NULL DEFAULT '',
                    OwnerName TEXT NOT NULL DEFAULT '',
                    ScheduledLimit TEXT NULL,
                    ScheduledEffectiveDate TEXT NOT NULL DEFAULT '',
                    ScheduledByGuid TEXT NOT NULL DEFAULT '',
                    ScheduledByName TEXT NOT NULL DEFAULT '',
                    ScheduledRequestedAtUtc TEXT NOT NULL DEFAULT '',
                    SuspendedAtUtc TEXT NOT NULL DEFAULT '',
                    SuspensionReason TEXT NOT NULL DEFAULT '',
                    Version INTEGER NOT NULL DEFAULT 1,
                    UpdatedAtUtc TEXT NOT NULL,
                    FOREIGN KEY (CustomerId) REFERENCES Customers (Id) ON DELETE RESTRICT
                );

                CREATE UNIQUE INDEX IF NOT EXISTS UX_CustomerCreditLines_CustomerId
                    ON CustomerCreditLines (CustomerId);

                CREATE INDEX IF NOT EXISTS IX_CustomerCreditLines_Status
                    ON CustomerCreditLines (Status);

                CREATE TABLE IF NOT EXISTS CreditAuthorizationRequests (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CustomerId INTEGER NOT NULL,
                    RequestKind INTEGER NOT NULL CHECK (RequestKind IN (0, 1)),
                    Status INTEGER NOT NULL DEFAULT 0 CHECK (Status IN (0, 1, 2, 3)),
                    RequestedLimit TEXT NOT NULL,
                    ApprovedLimit TEXT NULL,
                    CurrencyCode TEXT NOT NULL DEFAULT 'COP',
                    Justification TEXT NOT NULL DEFAULT '',
                    RequestedByGuid TEXT NOT NULL,
                    RequestedByName TEXT NOT NULL,
                    RequestedAtUtc TEXT NOT NULL,
                    ReviewedByGuid TEXT NOT NULL DEFAULT '',
                    ReviewedByName TEXT NOT NULL DEFAULT '',
                    ReviewedAtUtc TEXT NOT NULL DEFAULT '',
                    ReviewNotes TEXT NOT NULL DEFAULT '',
                    FOREIGN KEY (CustomerId) REFERENCES Customers (Id) ON DELETE RESTRICT
                );

                CREATE UNIQUE INDEX IF NOT EXISTS UX_CreditRequests_OnePendingPerCustomer
                    ON CreditAuthorizationRequests (CustomerId)
                    WHERE Status = 0;

                CREATE INDEX IF NOT EXISTS IX_CreditRequests_Status
                    ON CreditAuthorizationRequests (Status, RequestedAtUtc);
                """),
        new SchemaMigration(
            Version: 27,
            Description: "Add owner financing/timezone settings, StoreCreditAccounts financing snapshots, and StoreCreditSaleItems table",
            Sql: """
                ALTER TABLE Settings ADD COLUMN StoreCreditMonthlyFinancingRatePercent TEXT NOT NULL DEFAULT '0';
                ALTER TABLE Settings ADD COLUMN StoreCreditMaxLegalAnnualRatePercent TEXT NOT NULL DEFAULT '29.27';
                ALTER TABLE Settings ADD COLUMN StoreCreditDelinquencyGraceDays INTEGER NOT NULL DEFAULT 0 CHECK (StoreCreditDelinquencyGraceDays >= 0);
                ALTER TABLE Settings ADD COLUMN BusinessTimeZoneId TEXT NOT NULL DEFAULT 'America/Bogota';

                ALTER TABLE StoreCreditAccounts ADD COLUMN CustomerId INTEGER NULL REFERENCES Customers (Id) ON DELETE RESTRICT;
                ALTER TABLE StoreCreditAccounts ADD COLUMN SubtotalAmount TEXT NULL;
                ALTER TABLE StoreCreditAccounts ADD COLUMN FinancingPercent TEXT NOT NULL DEFAULT '0';
                ALTER TABLE StoreCreditAccounts ADD COLUMN FinancingAmount TEXT NOT NULL DEFAULT '0';
                ALTER TABLE StoreCreditAccounts ADD COLUMN TotalFinancedAmount TEXT NULL;
                ALTER TABLE StoreCreditAccounts ADD COLUMN IsLegacyManual INTEGER NOT NULL DEFAULT 0 CHECK (IsLegacyManual IN (0, 1));
                ALTER TABLE StoreCreditAccounts ADD COLUMN OperationId TEXT NOT NULL DEFAULT '';

                UPDATE StoreCreditAccounts
                SET IsLegacyManual = 1
                WHERE CustomerId IS NULL;

                CREATE INDEX IF NOT EXISTS IX_StoreCreditAccounts_CustomerId
                    ON StoreCreditAccounts (CustomerId)
                    WHERE CustomerId IS NOT NULL;

                CREATE UNIQUE INDEX IF NOT EXISTS UX_StoreCreditAccounts_OperationId
                    ON StoreCreditAccounts (OperationId)
                    WHERE OperationId <> '';

                CREATE TABLE IF NOT EXISTS StoreCreditSaleItems (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    StoreCreditAccountId INTEGER NOT NULL,
                    ProductId INTEGER NOT NULL,
                    ProductSku TEXT NOT NULL DEFAULT '',
                    ProductName TEXT NOT NULL,
                    IsCombo INTEGER NOT NULL DEFAULT 0 CHECK (IsCombo IN (0, 1)),
                    Quantity INTEGER NOT NULL CHECK (Quantity > 0),
                    UnitSalePrice TEXT NOT NULL,
                    LineSubtotal TEXT NOT NULL,
                    ExitMovementId INTEGER NOT NULL,
                    FOREIGN KEY (StoreCreditAccountId) REFERENCES StoreCreditAccounts (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (ProductId) REFERENCES Products (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (ExitMovementId) REFERENCES StockMovements (Id) ON DELETE RESTRICT
                );

                CREATE INDEX IF NOT EXISTS IX_StoreCreditSaleItems_AccountId
                    ON StoreCreditSaleItems (StoreCreditAccountId);
                """),
        new SchemaMigration(
            Version: 28,
            Description: "Add append-only CreditGovernanceAuditLogs table for credit lines, rate changes, and unauthorized attempts",
            Sql: """
                CREATE TABLE IF NOT EXISTS CreditGovernanceAuditLogs (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    EventGuid TEXT NOT NULL,
                    OccurredAtUtc TEXT NOT NULL,
                    EventType TEXT NOT NULL,
                    CustomerId INTEGER NULL,
                    CreditLineId INTEGER NULL,
                    RequestId INTEGER NULL,
                    StoreCreditAccountId INTEGER NULL,
                    ActorGuid TEXT NOT NULL DEFAULT '',
                    ActorName TEXT NOT NULL DEFAULT 'Sistema',
                    ActorRole TEXT NOT NULL DEFAULT '',
                    PreviousValueJson TEXT NOT NULL DEFAULT '',
                    NewValueJson TEXT NOT NULL DEFAULT '',
                    CurrencyCode TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    FOREIGN KEY (CustomerId) REFERENCES Customers (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (CreditLineId) REFERENCES CustomerCreditLines (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (RequestId) REFERENCES CreditAuthorizationRequests (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (StoreCreditAccountId) REFERENCES StoreCreditAccounts (Id) ON DELETE RESTRICT
                );

                CREATE UNIQUE INDEX IF NOT EXISTS UX_CreditGovernanceAuditLogs_EventGuid
                    ON CreditGovernanceAuditLogs (EventGuid COLLATE NOCASE);

                CREATE INDEX IF NOT EXISTS IX_CreditGovernanceAuditLogs_OccurredAt
                    ON CreditGovernanceAuditLogs (OccurredAtUtc DESC);

                CREATE INDEX IF NOT EXISTS IX_CreditGovernanceAuditLogs_CustomerId
                    ON CreditGovernanceAuditLogs (CustomerId)
                    WHERE CustomerId IS NOT NULL;
                """)
    ];
}
