using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Manages versioned SQLite schema migrations using the <c>SchemaVersions</c> tracking table.
/// </summary>
public static class SqliteSchemaMigrator
{
    private sealed record SchemaMigration(int Version, string Description, string Sql, bool RequiresForeignKeysDisabled = false);

    private static readonly IReadOnlyList<SchemaMigration> Migrations =
    [
        new SchemaMigration(
            Version: 1,
            Description: "Initial relational schema for Suppliers, Products, StockMovements, and Settings",
            Sql: """
                CREATE TABLE IF NOT EXISTS Suppliers (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Code TEXT NOT NULL COLLATE NOCASE UNIQUE,
                    Name TEXT NOT NULL COLLATE NOCASE,
                    Contact TEXT NOT NULL,
                    MainCategory TEXT NOT NULL,
                    Status INTEGER NOT NULL CHECK (Status IN (0, 1))
                );

                CREATE INDEX IF NOT EXISTS IX_Suppliers_Name
                    ON Suppliers (Name);

                CREATE TABLE IF NOT EXISTS Products (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    SKU TEXT NOT NULL COLLATE NOCASE UNIQUE,
                    Category TEXT NOT NULL,
                    SupplierId INTEGER NULL,
                    PurchasePrice TEXT NOT NULL,
                    SalePrice TEXT NOT NULL,
                    MinStock INTEGER NOT NULL DEFAULT 0 CHECK (MinStock >= 0),
                    FOREIGN KEY (SupplierId) REFERENCES Suppliers (Id) ON DELETE RESTRICT
                );

                CREATE INDEX IF NOT EXISTS IX_Products_SupplierId
                    ON Products (SupplierId);

                CREATE INDEX IF NOT EXISTS IX_Products_Category
                    ON Products (Category);

                CREATE TABLE IF NOT EXISTS StockMovements (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Date TEXT NOT NULL,
                    ProductId INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL CHECK (Quantity > 0),
                    MovementType INTEGER NOT NULL CHECK (MovementType IN (0, 1)),
                    Notes TEXT NOT NULL DEFAULT '',
                    FOREIGN KEY (ProductId) REFERENCES Products (Id) ON DELETE RESTRICT
                );

                CREATE INDEX IF NOT EXISTS IX_StockMovements_ProductId
                    ON StockMovements (ProductId);

                CREATE INDEX IF NOT EXISTS IX_StockMovements_Date
                    ON StockMovements (Date);

                CREATE INDEX IF NOT EXISTS IX_StockMovements_MovementType
                    ON StockMovements (MovementType);

                CREATE TABLE IF NOT EXISTS Settings (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    BusinessName TEXT NOT NULL,
                    CurrencyCode TEXT NOT NULL,
                    DefaultLowStockThreshold INTEGER NOT NULL CHECK (DefaultLowStockThreshold >= 0)
                );
                """),
        new SchemaMigration(
            Version: 2,
            Description: "Add ThemeMode preference to Settings",
            Sql: """
                ALTER TABLE Settings ADD COLUMN ThemeMode TEXT NOT NULL DEFAULT 'Light';
                """),
        new SchemaMigration(
            Version: 3,
            Description: "Add Users table for local authentication and roles",
            Sql: """
                CREATE TABLE IF NOT EXISTS Users (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Username TEXT NOT NULL COLLATE NOCASE UNIQUE,
                    DisplayName TEXT NOT NULL,
                    PasswordHash TEXT NOT NULL,
                    Role INTEGER NOT NULL CHECK (Role IN (0, 1)),
                    IsActive INTEGER NOT NULL DEFAULT 1 CHECK (IsActive IN (0, 1)),
                    CreatedAtUtc TEXT NOT NULL
                );
                """),
        new SchemaMigration(
            Version: 4,
            Description: "Add ProductModifications audit table for stock adjustments, dispatches, and catalog changes",
            Sql: """
                CREATE TABLE IF NOT EXISTS ProductModifications (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Date TEXT NOT NULL,
                    ProductId INTEGER NOT NULL,
                    ProductSku TEXT NOT NULL,
                    ProductName TEXT NOT NULL,
                    ActionType TEXT NOT NULL,
                    QuantityDelta INTEGER NOT NULL,
                    PreviousStock INTEGER NOT NULL,
                    NewStock INTEGER NOT NULL,
                    PerformedBy TEXT NOT NULL DEFAULT 'Sistema',
                    Notes TEXT NOT NULL DEFAULT ''
                );

                CREATE INDEX IF NOT EXISTS IX_ProductModifications_Date
                    ON ProductModifications (Date);

                CREATE INDEX IF NOT EXISTS IX_ProductModifications_ProductId
                    ON ProductModifications (ProductId);
                """),
        new SchemaMigration(
            Version: 5,
            Description: "Add owner shipping rate criteria to Settings and Dispatches table for shipment rectification",
            Sql: """
                ALTER TABLE Settings ADD COLUMN ShippingBaseFee TEXT NOT NULL DEFAULT '0';
                ALTER TABLE Settings ADD COLUMN ShippingRatePerKm TEXT NOT NULL DEFAULT '0';
                ALTER TABLE Settings ADD COLUMN ShippingRatePerMinute TEXT NOT NULL DEFAULT '0';

                CREATE TABLE IF NOT EXISTS Dispatches (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CreatedAt TEXT NOT NULL,
                    UpdatedAt TEXT NOT NULL,
                    MovementId INTEGER NOT NULL,
                    ProductId INTEGER NOT NULL,
                    ProductSku TEXT NOT NULL,
                    ProductName TEXT NOT NULL,
                    Quantity INTEGER NOT NULL CHECK (Quantity > 0),
                    UnitPrice TEXT NOT NULL,
                    SubtotalAmount TEXT NOT NULL,
                    DistanceKm TEXT NOT NULL DEFAULT '0',
                    EstimatedMinutes INTEGER NOT NULL DEFAULT 0,
                    ShippingFee TEXT NOT NULL DEFAULT '0',
                    TotalAmount TEXT NOT NULL,
                    PaymentMethod INTEGER NOT NULL CHECK (PaymentMethod IN (0, 1)),
                    Status INTEGER NOT NULL CHECK (Status IN (0, 1, 2, 3, 4)),
                    RecipientName TEXT NOT NULL,
                    DestinationAddress TEXT NOT NULL,
                    ReferenceCode TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    CreatedBy TEXT NOT NULL DEFAULT 'Sistema',
                    ReviewedBy TEXT NOT NULL DEFAULT '',
                    ReviewNotes TEXT NOT NULL DEFAULT '',
                    StockRestored INTEGER NOT NULL DEFAULT 0 CHECK (StockRestored IN (0, 1))
                );

                CREATE INDEX IF NOT EXISTS IX_Dispatches_Status
                    ON Dispatches (Status);

                CREATE INDEX IF NOT EXISTS IX_Dispatches_CreatedAt
                    ON Dispatches (CreatedAt);
                """),
        new SchemaMigration(
            Version: 6,
            Description: "Add origin channel, payment platform, proof file path, courier name, and COD shipping collection mode to Dispatches",
            Sql: """
                ALTER TABLE Dispatches ADD COLUMN OriginChannel TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN PaymentPlatform TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN ProofFilePath TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN CourierName TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN ShippingPaidByCustomerOnDelivery INTEGER NOT NULL DEFAULT 0 CHECK (ShippingPaidByCustomerOnDelivery IN (0, 1));
                """),
        new SchemaMigration(
            Version: 7,
            Description: "Add immutable UserGuid to Users and actor GUID attribution to StockMovements, ProductModifications, and Dispatches for per-employee audits",
            Sql: """
                ALTER TABLE Users ADD COLUMN UserGuid TEXT NOT NULL DEFAULT '';
                UPDATE Users
                SET UserGuid = lower(
                    hex(randomblob(4)) || '-' ||
                    hex(randomblob(2)) || '-4' ||
                    substr(hex(randomblob(2)), 2) || '-' ||
                    substr('89ab', abs(random()) % 4 + 1, 1) ||
                    substr(hex(randomblob(2)), 2) || '-' ||
                    hex(randomblob(6)))
                WHERE UserGuid = '';

                CREATE UNIQUE INDEX IF NOT EXISTS IX_Users_UserGuid
                    ON Users (UserGuid);

                ALTER TABLE StockMovements ADD COLUMN PerformedByGuid TEXT NOT NULL DEFAULT '';
                ALTER TABLE StockMovements ADD COLUMN PerformedByName TEXT NOT NULL DEFAULT 'Sistema';

                CREATE INDEX IF NOT EXISTS IX_StockMovements_PerformedByGuid
                    ON StockMovements (PerformedByGuid);

                ALTER TABLE ProductModifications ADD COLUMN PerformedByGuid TEXT NOT NULL DEFAULT '';

                CREATE INDEX IF NOT EXISTS IX_ProductModifications_PerformedByGuid
                    ON ProductModifications (PerformedByGuid);

                ALTER TABLE Dispatches ADD COLUMN CreatedByGuid TEXT NOT NULL DEFAULT '';
                ALTER TABLE Dispatches ADD COLUMN ReviewedByGuid TEXT NOT NULL DEFAULT '';

                CREATE INDEX IF NOT EXISTS IX_Dispatches_CreatedByGuid
                    ON Dispatches (CreatedByGuid);
                """),
        new SchemaMigration(
            Version: 8,
            Description: "Add SecurityKeys table storing the per-store secret key for HMAC-SHA256 QR authentication",
            Sql: """
                CREATE TABLE IF NOT EXISTS SecurityKeys (
                    Name TEXT PRIMARY KEY,
                    SecretHex TEXT NOT NULL,
                    CreatedAtUtc TEXT NOT NULL
                );
                """),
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
                """),
        new SchemaMigration(
            Version: 18,
            Description: "Harden Users UserGuid index collation, add AppMetadata table, and enforce FKs, UNIQUE indexes, and CHECK constraints on financial tables",
            RequiresForeignKeysDisabled: true,
            Sql: """
                CREATE TABLE IF NOT EXISTS AppMetadata (
                    Key TEXT PRIMARY KEY,
                    Value TEXT NOT NULL
                );

                DROP INDEX IF EXISTS IX_Users_UserGuid;
                CREATE UNIQUE INDEX IF NOT EXISTS IX_Users_UserGuid
                    ON Users (UserGuid COLLATE NOCASE);

                CREATE TABLE StockMovements_New (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Date TEXT NOT NULL,
                    ProductId INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL CHECK (Quantity > 0),
                    MovementType INTEGER NOT NULL CHECK (MovementType IN (0, 1)),
                    Notes TEXT NOT NULL DEFAULT '',
                    PerformedByGuid TEXT NOT NULL DEFAULT '',
                    PerformedByName TEXT NOT NULL DEFAULT 'Sistema',
                    PaymentMethod INTEGER NOT NULL DEFAULT 0 CHECK (PaymentMethod IN (0, 1, 2, 3, 4, 5)),
                    PaymentReference TEXT NOT NULL DEFAULT '',
                    CustomerName TEXT NOT NULL DEFAULT '',
                    CommissionPercent TEXT NOT NULL DEFAULT '0',
                    CommissionAmount TEXT NOT NULL DEFAULT '0',
                    NetAmount TEXT NOT NULL DEFAULT '0',
                    FeeAddedToCustomer INTEGER NOT NULL DEFAULT 0 CHECK (FeeAddedToCustomer IN (0, 1)),
                    UnitPrice TEXT NULL,
                    CurrencyCode TEXT NOT NULL DEFAULT '',
                    ProductSku TEXT NOT NULL DEFAULT '',
                    FOREIGN KEY (ProductId) REFERENCES Products (Id) ON DELETE RESTRICT
                );
                INSERT INTO StockMovements_New (
                    Id, Date, ProductId, Quantity, MovementType, Notes, PerformedByGuid, PerformedByName,
                    PaymentMethod, PaymentReference, CustomerName, CommissionPercent, CommissionAmount, NetAmount,
                    FeeAddedToCustomer, UnitPrice, CurrencyCode, ProductSku
                )
                SELECT
                    Id, Date, ProductId, Quantity, MovementType, Notes, PerformedByGuid, PerformedByName,
                    PaymentMethod, PaymentReference, CustomerName, CommissionPercent, CommissionAmount, NetAmount,
                    FeeAddedToCustomer, UnitPrice, CurrencyCode, ProductSku
                FROM StockMovements;
                DROP TABLE StockMovements;
                ALTER TABLE StockMovements_New RENAME TO StockMovements;
                CREATE INDEX IF NOT EXISTS IX_StockMovements_ProductId ON StockMovements (ProductId);
                CREATE INDEX IF NOT EXISTS IX_StockMovements_Date ON StockMovements (Date);
                CREATE INDEX IF NOT EXISTS IX_StockMovements_MovementType ON StockMovements (MovementType);
                CREATE INDEX IF NOT EXISTS IX_StockMovements_PerformedByGuid ON StockMovements (PerformedByGuid);
                CREATE INDEX IF NOT EXISTS IX_StockMovements_PaymentMethod ON StockMovements (PaymentMethod);

                CREATE TABLE Dispatches_New (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CreatedAt TEXT NOT NULL,
                    UpdatedAt TEXT NOT NULL,
                    MovementId INTEGER NOT NULL,
                    ProductId INTEGER NOT NULL,
                    ProductSku TEXT NOT NULL,
                    ProductName TEXT NOT NULL,
                    Quantity INTEGER NOT NULL CHECK (Quantity > 0),
                    UnitPrice TEXT NOT NULL,
                    SubtotalAmount TEXT NOT NULL,
                    DistanceKm TEXT NOT NULL DEFAULT '0',
                    EstimatedMinutes INTEGER NOT NULL DEFAULT 0 CHECK (EstimatedMinutes >= 0),
                    ShippingFee TEXT NOT NULL DEFAULT '0',
                    TotalAmount TEXT NOT NULL,
                    PaymentMethod INTEGER NOT NULL CHECK (PaymentMethod IN (0, 1)),
                    Status INTEGER NOT NULL CHECK (Status IN (0, 1, 2, 3, 4)),
                    RecipientName TEXT NOT NULL,
                    DestinationAddress TEXT NOT NULL,
                    ReferenceCode TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    CreatedBy TEXT NOT NULL DEFAULT 'Sistema',
                    ReviewedBy TEXT NOT NULL DEFAULT '',
                    ReviewNotes TEXT NOT NULL DEFAULT '',
                    StockRestored INTEGER NOT NULL DEFAULT 0 CHECK (StockRestored IN (0, 1)),
                    OriginChannel TEXT NOT NULL DEFAULT '',
                    PaymentPlatform TEXT NOT NULL DEFAULT '',
                    ProofFilePath TEXT NOT NULL DEFAULT '',
                    CourierName TEXT NOT NULL DEFAULT '',
                    ShippingPaidByCustomerOnDelivery INTEGER NOT NULL DEFAULT 0 CHECK (ShippingPaidByCustomerOnDelivery IN (0, 1)),
                    CreatedByGuid TEXT NOT NULL DEFAULT '',
                    ReviewedByGuid TEXT NOT NULL DEFAULT '',
                    SalePaymentMethod INTEGER NOT NULL DEFAULT 0 CHECK (SalePaymentMethod IN (0, 1, 2, 3, 4, 5)),
                    CommissionPercent TEXT NOT NULL DEFAULT '0',
                    CommissionAmount TEXT NOT NULL DEFAULT '0',
                    FeeAddedToCustomer INTEGER NOT NULL DEFAULT 0 CHECK (FeeAddedToCustomer IN (0, 1)),
                    CurrencyCode TEXT NOT NULL DEFAULT '',
                    FOREIGN KEY (MovementId) REFERENCES StockMovements (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (ProductId) REFERENCES Products (Id) ON DELETE RESTRICT
                );
                INSERT INTO Dispatches_New (
                    Id, CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity,
                    UnitPrice, SubtotalAmount, DistanceKm, EstimatedMinutes, ShippingFee, TotalAmount,
                    PaymentMethod, Status, RecipientName, DestinationAddress, ReferenceCode, Notes,
                    CreatedBy, ReviewedBy, ReviewNotes, StockRestored, OriginChannel, PaymentPlatform,
                    ProofFilePath, CourierName, ShippingPaidByCustomerOnDelivery, CreatedByGuid, ReviewedByGuid,
                    SalePaymentMethod, CommissionPercent, CommissionAmount, FeeAddedToCustomer, CurrencyCode
                )
                SELECT
                    Id, CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity,
                    UnitPrice, SubtotalAmount, DistanceKm, EstimatedMinutes, ShippingFee, TotalAmount,
                    PaymentMethod, Status, RecipientName, DestinationAddress, ReferenceCode, Notes,
                    CreatedBy, ReviewedBy, ReviewNotes, StockRestored, OriginChannel, PaymentPlatform,
                    ProofFilePath, CourierName, ShippingPaidByCustomerOnDelivery, CreatedByGuid, ReviewedByGuid,
                    SalePaymentMethod, CommissionPercent, CommissionAmount, FeeAddedToCustomer, CurrencyCode
                FROM Dispatches;
                DROP TABLE Dispatches;
                ALTER TABLE Dispatches_New RENAME TO Dispatches;
                CREATE INDEX IF NOT EXISTS IX_Dispatches_Status ON Dispatches (Status);
                CREATE INDEX IF NOT EXISTS IX_Dispatches_CreatedAt ON Dispatches (CreatedAt);
                CREATE INDEX IF NOT EXISTS IX_Dispatches_CreatedByGuid ON Dispatches (CreatedByGuid);
                CREATE UNIQUE INDEX IF NOT EXISTS UX_Dispatches_MovementId ON Dispatches (MovementId);
                CREATE INDEX IF NOT EXISTS IX_Dispatches_ProductId ON Dispatches (ProductId);

                CREATE TABLE StoreCreditAccounts_New (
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
                    CreatedByName TEXT NOT NULL DEFAULT 'Sistema',
                    CurrencyCode TEXT NOT NULL DEFAULT '',
                    InstallmentCount INTEGER NOT NULL DEFAULT 1 CHECK (InstallmentCount >= 1 AND InstallmentCount <= 24),
                    InstallmentFrequency INTEGER NOT NULL DEFAULT 0 CHECK (InstallmentFrequency IN (0, 1)),
                    SettledAt TEXT NOT NULL DEFAULT '',
                    CustomerCreditBalance TEXT NOT NULL DEFAULT '0',
                    Version INTEGER NOT NULL DEFAULT 1,
                    FOREIGN KEY (MovementId) REFERENCES StockMovements (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (DispatchId) REFERENCES Dispatches (Id) ON DELETE RESTRICT
                );
                INSERT INTO StoreCreditAccounts_New (
                    Id, CustomerName, CustomerDocument, CustomerPhone, MovementId, DispatchId, ProductSummary,
                    OriginalAmount, PaidAmount, Status, CreatedAt, DueDate, UpdatedAt, Notes, CreatedByGuid, CreatedByName,
                    CurrencyCode, InstallmentCount, InstallmentFrequency, SettledAt, CustomerCreditBalance, Version
                )
                SELECT
                    Id, CustomerName, CustomerDocument, CustomerPhone, MovementId, DispatchId, ProductSummary,
                    OriginalAmount, PaidAmount, Status, CreatedAt, DueDate, UpdatedAt, Notes, CreatedByGuid, CreatedByName,
                    CurrencyCode, InstallmentCount, InstallmentFrequency, SettledAt, CustomerCreditBalance, Version
                FROM StoreCreditAccounts;
                DROP TABLE StoreCreditAccounts;
                ALTER TABLE StoreCreditAccounts_New RENAME TO StoreCreditAccounts;
                CREATE INDEX IF NOT EXISTS IX_StoreCreditAccounts_Status ON StoreCreditAccounts (Status);
                CREATE INDEX IF NOT EXISTS IX_StoreCreditAccounts_CustomerName ON StoreCreditAccounts (CustomerName);
                CREATE INDEX IF NOT EXISTS IX_StoreCreditAccounts_DispatchId ON StoreCreditAccounts (DispatchId);
                CREATE UNIQUE INDEX IF NOT EXISTS UX_StoreCreditAccounts_DispatchId ON StoreCreditAccounts (DispatchId) WHERE DispatchId IS NOT NULL;
                CREATE INDEX IF NOT EXISTS IX_StoreCreditAccounts_MovementId ON StoreCreditAccounts (MovementId);

                CREATE TABLE StoreCreditPayments_New (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    StoreCreditAccountId INTEGER NOT NULL,
                    Date TEXT NOT NULL,
                    Amount TEXT NOT NULL,
                    PaymentMethod INTEGER NOT NULL DEFAULT 0 CHECK (PaymentMethod IN (0, 1, 2, 3, 4)),
                    ReferenceCode TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    ReceivedByGuid TEXT NOT NULL DEFAULT '',
                    ReceivedByName TEXT NOT NULL DEFAULT 'Sistema',
                    CurrencyCode TEXT NOT NULL DEFAULT '',
                    EntryKind INTEGER NOT NULL DEFAULT 0,
                    OperationId TEXT NOT NULL DEFAULT '',
                    ReversedPaymentId INTEGER NULL,
                    ReceiptCode TEXT NOT NULL DEFAULT '',
                    TenderedAmount TEXT NOT NULL DEFAULT '',
                    ExcessAmount TEXT NOT NULL DEFAULT '0',
                    OverpaymentMode INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (StoreCreditAccountId) REFERENCES StoreCreditAccounts (Id) ON DELETE CASCADE
                );
                INSERT INTO StoreCreditPayments_New (
                    Id, StoreCreditAccountId, Date, Amount, PaymentMethod, ReferenceCode, Notes,
                    ReceivedByGuid, ReceivedByName, CurrencyCode, EntryKind, OperationId, ReversedPaymentId,
                    ReceiptCode, TenderedAmount, ExcessAmount, OverpaymentMode
                )
                SELECT
                    Id, StoreCreditAccountId, Date, Amount, PaymentMethod, ReferenceCode, Notes,
                    ReceivedByGuid, ReceivedByName, CurrencyCode, EntryKind, OperationId, ReversedPaymentId,
                    ReceiptCode, TenderedAmount, ExcessAmount, OverpaymentMode
                FROM StoreCreditPayments;
                DROP TABLE StoreCreditPayments;
                ALTER TABLE StoreCreditPayments_New RENAME TO StoreCreditPayments;
                CREATE INDEX IF NOT EXISTS IX_StoreCreditPayments_AccountId ON StoreCreditPayments (StoreCreditAccountId);
                CREATE INDEX IF NOT EXISTS IX_StoreCreditPayments_Date ON StoreCreditPayments (Date);
                CREATE UNIQUE INDEX IF NOT EXISTS UX_StoreCreditPayments_OperationId ON StoreCreditPayments (OperationId) WHERE OperationId <> '';
                CREATE UNIQUE INDEX IF NOT EXISTS UX_StoreCreditPayments_ReversedPaymentId ON StoreCreditPayments (ReversedPaymentId) WHERE ReversedPaymentId IS NOT NULL;
                """),
        new SchemaMigration(
            Version: 19,
            Description: "Add OriginType and ShippingFee to StockMovements and backfill existing dispatch, quick adjustment, and restore rows",
            Sql: """
                ALTER TABLE StockMovements ADD COLUMN OriginType INTEGER NOT NULL DEFAULT 0 CHECK (OriginType IN (0, 1, 2, 3));
                ALTER TABLE StockMovements ADD COLUMN ShippingFee TEXT NOT NULL DEFAULT '0';

                UPDATE StockMovements
                SET OriginType = 1,
                    ShippingFee = COALESCE(
                        (SELECT CASE WHEN d.ShippingPaidByCustomerOnDelivery = 1 THEN '0' ELSE d.ShippingFee END
                         FROM Dispatches d
                         WHERE d.MovementId = StockMovements.Id),
                        '0')
                WHERE EXISTS (SELECT 1 FROM Dispatches d WHERE d.MovementId = StockMovements.Id);

                UPDATE StockMovements
                SET OriginType = 2
                WHERE OriginType = 0
                  AND (Notes LIKE 'Suma rápida%' OR Notes LIKE 'Reducción rápida%');

                UPDATE StockMovements
                SET OriginType = 3
                WHERE OriginType = 0
                  AND (Notes LIKE 'Reintegro por envío detenido%' OR Notes LIKE 'Devolución de envío%');
                """),
        new SchemaMigration(
            Version: 20,
            Description: "Enforce single administrator invariant at database level via partial unique index on Users(Role)",
            Sql: """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_Users_SingleAdmin
                    ON Users (Role)
                    WHERE Role = 0;
                """),
        new SchemaMigration(
            Version: 21,
            Description: "Extend StockMovements.OriginType CHECK constraint to allow InitialStock (4)",
            RequiresForeignKeysDisabled: true,
            Sql: """
                CREATE TABLE StockMovements_New (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Date TEXT NOT NULL,
                    ProductId INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL CHECK (Quantity > 0),
                    MovementType INTEGER NOT NULL CHECK (MovementType IN (0, 1)),
                    Notes TEXT NOT NULL DEFAULT '',
                    PerformedByGuid TEXT NOT NULL DEFAULT '',
                    PerformedByName TEXT NOT NULL DEFAULT 'Sistema',
                    PaymentMethod INTEGER NOT NULL DEFAULT 0 CHECK (PaymentMethod IN (0, 1, 2, 3, 4, 5)),
                    PaymentReference TEXT NOT NULL DEFAULT '',
                    CustomerName TEXT NOT NULL DEFAULT '',
                    CommissionPercent TEXT NOT NULL DEFAULT '0',
                    CommissionAmount TEXT NOT NULL DEFAULT '0',
                    NetAmount TEXT NOT NULL DEFAULT '0',
                    FeeAddedToCustomer INTEGER NOT NULL DEFAULT 0 CHECK (FeeAddedToCustomer IN (0, 1)),
                    UnitPrice TEXT NULL,
                    CurrencyCode TEXT NOT NULL DEFAULT '',
                    ProductSku TEXT NOT NULL DEFAULT '',
                    OriginType INTEGER NOT NULL DEFAULT 0 CHECK (OriginType IN (0, 1, 2, 3, 4)),
                    ShippingFee TEXT NOT NULL DEFAULT '0',
                    FOREIGN KEY (ProductId) REFERENCES Products (Id) ON DELETE RESTRICT
                );
                INSERT INTO StockMovements_New (
                    Id, Date, ProductId, Quantity, MovementType, Notes, PerformedByGuid, PerformedByName,
                    PaymentMethod, PaymentReference, CustomerName, CommissionPercent, CommissionAmount, NetAmount,
                    FeeAddedToCustomer, UnitPrice, CurrencyCode, ProductSku, OriginType, ShippingFee
                )
                SELECT
                    Id, Date, ProductId, Quantity, MovementType, Notes, PerformedByGuid, PerformedByName,
                    PaymentMethod, PaymentReference, CustomerName, CommissionPercent, CommissionAmount, NetAmount,
                    FeeAddedToCustomer, UnitPrice, CurrencyCode, ProductSku, OriginType, ShippingFee
                FROM StockMovements;
                DROP TABLE StockMovements;
                ALTER TABLE StockMovements_New RENAME TO StockMovements;
                CREATE INDEX IF NOT EXISTS IX_StockMovements_ProductId ON StockMovements (ProductId);
                CREATE INDEX IF NOT EXISTS IX_StockMovements_Date ON StockMovements (Date);
                CREATE INDEX IF NOT EXISTS IX_StockMovements_MovementType ON StockMovements (MovementType);
                CREATE INDEX IF NOT EXISTS IX_StockMovements_PerformedByGuid ON StockMovements (PerformedByGuid);
                CREATE INDEX IF NOT EXISTS IX_StockMovements_PaymentMethod ON StockMovements (PaymentMethod);
                """),
        new SchemaMigration(
            Version: 22,
            Description: "Add MarketComboComponents table to persist market combo recipes with referential integrity",
            Sql: """
                CREATE TABLE IF NOT EXISTS MarketComboComponents (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ComboProductId INTEGER NOT NULL,
                    ComponentProductId INTEGER NOT NULL,
                    QuantityPerCombo INTEGER NOT NULL CHECK (QuantityPerCombo > 0),
                    FOREIGN KEY (ComboProductId) REFERENCES Products (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (ComponentProductId) REFERENCES Products (Id) ON DELETE RESTRICT,
                    CHECK (ComboProductId <> ComponentProductId)
                );

                CREATE UNIQUE INDEX IF NOT EXISTS UX_MarketComboComponents_Pair
                    ON MarketComboComponents (ComboProductId, ComponentProductId);

                CREATE INDEX IF NOT EXISTS IX_MarketComboComponents_ComponentProductId
                    ON MarketComboComponents (ComponentProductId);
                """),
        new SchemaMigration(
            Version: 23,
            Description: "Add StoreCreditStockMovements link table with idempotent restore tracking and backfill legacy manual credit exits",
            Sql: """
                CREATE TABLE IF NOT EXISTS StoreCreditStockMovements (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    StoreCreditAccountId INTEGER NOT NULL,
                    ExitMovementId INTEGER NOT NULL,
                    ProductId INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL CHECK (Quantity > 0),
                    RestoredMovementId INTEGER NULL,
                    RestoredAt TEXT NOT NULL DEFAULT '',
                    FOREIGN KEY (StoreCreditAccountId) REFERENCES StoreCreditAccounts (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (ExitMovementId) REFERENCES StockMovements (Id) ON DELETE RESTRICT,
                    FOREIGN KEY (RestoredMovementId) REFERENCES StockMovements (Id) ON DELETE RESTRICT
                );

                CREATE UNIQUE INDEX IF NOT EXISTS UX_StoreCreditStockMovements_ExitMovementId
                    ON StoreCreditStockMovements (ExitMovementId);

                CREATE UNIQUE INDEX IF NOT EXISTS UX_StoreCreditStockMovements_RestoredMovementId
                    ON StoreCreditStockMovements (RestoredMovementId)
                    WHERE RestoredMovementId IS NOT NULL;

                CREATE INDEX IF NOT EXISTS IX_StoreCreditStockMovements_AccountId
                    ON StoreCreditStockMovements (StoreCreditAccountId);

                INSERT OR IGNORE INTO StoreCreditStockMovements (
                    StoreCreditAccountId, ExitMovementId, ProductId, Quantity
                )
                SELECT
                    a.Id,
                    m.Id,
                    m.ProductId,
                    m.Quantity
                FROM StoreCreditAccounts a
                INNER JOIN StockMovements m
                    ON m.MovementType = 1
                    AND m.PaymentMethod = 5
                    AND m.OriginType = 0
                    AND m.PaymentReference = ('#CR-' || printf('%04d', a.Id))
                WHERE a.MovementId IS NULL
                  AND a.DispatchId IS NULL;
                """),
        new SchemaMigration(
            Version: 24,
            Description: "Track SourceStoreCreditAccountId on StoreCreditPayments for internal credit balance transfers and backfill legacy FAV-CR links",
            Sql: """
                ALTER TABLE StoreCreditPayments ADD COLUMN SourceStoreCreditAccountId INTEGER NULL;

                CREATE INDEX IF NOT EXISTS IX_StoreCreditPayments_SourceAccountId
                    ON StoreCreditPayments (SourceStoreCreditAccountId)
                    WHERE SourceStoreCreditAccountId IS NOT NULL;

                UPDATE StoreCreditPayments
                SET SourceStoreCreditAccountId = CAST(substr(ReferenceCode, 8) AS INTEGER)
                WHERE SourceStoreCreditAccountId IS NULL
                  AND ReferenceCode LIKE 'FAV-CR-%'
                  AND CAST(substr(ReferenceCode, 8) AS INTEGER) > 0
                  AND CAST(substr(ReferenceCode, 8) AS INTEGER) <> StoreCreditAccountId
                  AND EXISTS (
                      SELECT 1
                      FROM StoreCreditAccounts a
                      WHERE a.Id = CAST(substr(ReferenceCode, 8) AS INTEGER)
                  );
                """)
    ];

    /// <summary>
    /// Creates the <c>SchemaVersions</c> table if needed and applies all pending schema migrations transactionally.
    /// </summary>
    public static void Migrate(SqliteDataContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        using var connection = context.CreateRawOpenConnection();
        EnsureVersionTable(connection);

        var appliedVersions = ReadAppliedVersions(connection).ToHashSet();

        foreach (var migration in Migrations.OrderBy(m => m.Version))
        {
            if (appliedVersions.Contains(migration.Version))
                continue;

            var ranForeignKeyDisabledMigration = false;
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

                transaction.Commit();
                ranForeignKeyDisabledMigration = migration.RequiresForeignKeysDisabled;
            }
            finally
            {
                if (migration.RequiresForeignKeysDisabled)
                    ExecutePragma(connection, "PRAGMA foreign_keys = ON;");
            }

            if (ranForeignKeyDisabledMigration)
                VerifyForeignKeysAfterRebuild(connection);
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

    private static void VerifyForeignKeysAfterRebuild(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_key_check;";
        using var reader = command.ExecuteReader();
        if (reader.Read())
            throw new InvalidOperationException("La verificación de integridad referencial falló tras la migración del esquema.");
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

    private static void BackfillLegacyStoreCreditAuditLogs(SqliteConnection connection, SqliteTransaction transaction)
    {
        var accountsWithCreation = new HashSet<int>();
        var accountsWithCancellation = new HashSet<int>();
        var auditedPaymentIds = new HashSet<int>();

        using (var existingCmd = connection.CreateCommand())
        {
            existingCmd.Transaction = transaction;
            existingCmd.CommandText = "SELECT StoreCreditAccountId, PaymentId, EventType FROM StoreCreditAuditLogs;";
            using var reader = existingCmd.ExecuteReader();
            while (reader.Read())
            {
                var accountId = reader.GetInt32(0);
                if (!reader.IsDBNull(1))
                    auditedPaymentIds.Add(reader.GetInt32(1));

                var eventType = reader.GetString(2);
                if (string.Equals(eventType, "Creation", StringComparison.OrdinalIgnoreCase))
                    accountsWithCreation.Add(accountId);
                else if (string.Equals(eventType, "Cancellation", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(eventType, "Refund", StringComparison.OrdinalIgnoreCase))
                    accountsWithCancellation.Add(accountId);
            }
        }

        var accounts = new List<(int Id, decimal OriginalAmount, int Status, string CreatedAt, string UpdatedAt, string ProductSummary, string Notes, string CreatedByGuid, string CreatedByName, string CurrencyCode)>();
        using (var accountsCmd = connection.CreateCommand())
        {
            accountsCmd.Transaction = transaction;
            accountsCmd.CommandText = """
                SELECT Id, OriginalAmount, Status, CreatedAt, UpdatedAt, ProductSummary, Notes, CreatedByGuid, CreatedByName, CurrencyCode
                FROM StoreCreditAccounts
                ORDER BY Id;
                """;
            using var reader = accountsCmd.ExecuteReader();
            while (reader.Read())
            {
                accounts.Add((
                    reader.GetInt32(0),
                    decimal.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.GetString(8),
                    reader.IsDBNull(9) ? string.Empty : reader.GetString(9)));
            }
        }

        foreach (var account in accounts)
        {
            if (!accountsWithCreation.Contains(account.Id))
            {
                InsertBackfillAuditRow(
                    connection,
                    transaction,
                    transactionId: $"MIG-CRT-{account.Id}",
                    accountId: account.Id,
                    paymentId: null,
                    eventType: "Creation",
                    occurredAt: account.CreatedAt,
                    actorGuid: account.CreatedByGuid,
                    actorName: account.CreatedByName,
                    previousBalance: 0m,
                    newBalance: account.OriginalAmount,
                    amount: account.OriginalAmount,
                    paymentMethod: 5,
                    previousStatus: 0,
                    newStatus: 0,
                    receiptReference: $"#CR-{account.Id:0000}",
                    notes: string.IsNullOrWhiteSpace(account.Notes) ? account.ProductSummary : account.Notes,
                    currencyCode: account.CurrencyCode);
            }

            var payments = new List<(int Id, string Date, decimal Amount, int PaymentMethod, string ReferenceCode, string Notes, string ReceivedByGuid, string ReceivedByName, string CurrencyCode, int EntryKind, string ReceiptCode)>();
            using (var payCmd = connection.CreateCommand())
            {
                payCmd.Transaction = transaction;
                payCmd.CommandText = """
                    SELECT Id, Date, Amount, PaymentMethod, ReferenceCode, Notes, ReceivedByGuid, ReceivedByName, CurrencyCode, EntryKind, ReceiptCode
                    FROM StoreCreditPayments
                    WHERE StoreCreditAccountId = @AccountId
                    ORDER BY Date ASC, Id ASC;
                    """;
                payCmd.Parameters.AddWithValue("@AccountId", account.Id);
                using var reader = payCmd.ExecuteReader();
                while (reader.Read())
                {
                    payments.Add((
                        reader.GetInt32(0),
                        reader.GetString(1),
                        decimal.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                        reader.GetInt32(3),
                        reader.GetString(4),
                        reader.GetString(5),
                        reader.GetString(6),
                        reader.GetString(7),
                        reader.IsDBNull(8) ? account.CurrencyCode : reader.GetString(8),
                        reader.IsDBNull(9) ? 0 : reader.GetInt32(9),
                        reader.IsDBNull(10) ? string.Empty : reader.GetString(10)));
                }
            }

            var runningPaid = 0m;
            var runningStatus = 0; // Open
            foreach (var payment in payments)
            {
                var prevBalance = Math.Max(0m, account.OriginalAmount - runningPaid);
                var prevStatus = runningStatus;
                runningPaid = Math.Clamp(runningPaid + payment.Amount, 0m, account.OriginalAmount);
                var newBalance = Math.Max(0m, account.OriginalAmount - runningPaid);

                int newStatus;
                string eventType;
                if (payment.Amount < 0m)
                {
                    eventType = payment.EntryKind == 2 ? (prevStatus == 1 ? "Reactivation" : "Reversal") : "Refund";
                    newStatus = payment.EntryKind == 2 ? (newBalance > 0m ? 0 : 1) : 2;
                }
                else if (newBalance <= 0m)
                {
                    eventType = "Settlement";
                    newStatus = 1;
                }
                else
                {
                    eventType = "Payment";
                    newStatus = 0;
                }

                runningStatus = newStatus;

                if (auditedPaymentIds.Contains(payment.Id))
                    continue;

                var receiptRef = !string.IsNullOrWhiteSpace(payment.ReceiptCode)
                    ? payment.ReceiptCode
                    : (eventType == "Settlement" ? $"#LIQ-{account.Id:0000}-{payment.Id:0000}" : payment.ReferenceCode);

                InsertBackfillAuditRow(
                    connection,
                    transaction,
                    transactionId: $"MIG-PAY-{payment.Id}",
                    accountId: account.Id,
                    paymentId: payment.Id,
                    eventType: eventType,
                    occurredAt: payment.Date,
                    actorGuid: payment.ReceivedByGuid,
                    actorName: payment.ReceivedByName,
                    previousBalance: prevBalance,
                    newBalance: newBalance,
                    amount: payment.Amount,
                    paymentMethod: payment.PaymentMethod,
                    previousStatus: prevStatus,
                    newStatus: newStatus,
                    receiptReference: receiptRef,
                    notes: payment.Notes,
                    currencyCode: payment.CurrencyCode);
            }

            if (account.Status == 2 && !accountsWithCancellation.Contains(account.Id) && runningStatus != 2)
            {
                var prevBalance = Math.Max(0m, account.OriginalAmount - runningPaid);
                InsertBackfillAuditRow(
                    connection,
                    transaction,
                    transactionId: $"MIG-CAN-{account.Id}",
                    accountId: account.Id,
                    paymentId: null,
                    eventType: "Cancellation",
                    occurredAt: account.UpdatedAt,
                    actorGuid: account.CreatedByGuid,
                    actorName: account.CreatedByName,
                    previousBalance: prevBalance,
                    newBalance: 0m,
                    amount: 0m,
                    paymentMethod: null,
                    previousStatus: runningStatus,
                    newStatus: 2,
                    receiptReference: $"#CR-{account.Id:0000}",
                    notes: account.Notes,
                    currencyCode: account.CurrencyCode);
            }
        }
    }

    private static void InsertBackfillAuditRow(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string transactionId,
        int accountId,
        int? paymentId,
        string eventType,
        string occurredAt,
        string actorGuid,
        string actorName,
        decimal previousBalance,
        decimal newBalance,
        decimal amount,
        int? paymentMethod,
        int previousStatus,
        int newStatus,
        string receiptReference,
        string notes,
        string currencyCode)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT OR IGNORE INTO StoreCreditAuditLogs (
                TransactionId, StoreCreditAccountId, PaymentId, EventType, OccurredAt, ActorGuid, ActorName,
                PreviousBalance, NewBalance, Amount, PaymentMethod, PreviousStatus, NewStatus, ReceiptReference, Notes, CurrencyCode
            )
            VALUES (
                @TransactionId, @StoreCreditAccountId, @PaymentId, @EventType, @OccurredAt, @ActorGuid, @ActorName,
                @PreviousBalance, @NewBalance, @Amount, @PaymentMethod, @PreviousStatus, @NewStatus, @ReceiptReference, @Notes, @CurrencyCode
            );
            """;
        cmd.Parameters.AddWithValue("@TransactionId", transactionId);
        cmd.Parameters.AddWithValue("@StoreCreditAccountId", accountId);
        cmd.Parameters.AddWithValue("@PaymentId", paymentId.HasValue ? paymentId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@EventType", eventType);
        cmd.Parameters.AddWithValue("@OccurredAt", occurredAt);
        cmd.Parameters.AddWithValue("@ActorGuid", actorGuid ?? string.Empty);
        cmd.Parameters.AddWithValue("@ActorName", string.IsNullOrWhiteSpace(actorName) ? "Sistema" : actorName);
        cmd.Parameters.AddWithValue("@PreviousBalance", previousBalance.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@NewBalance", newBalance.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@Amount", amount.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@PaymentMethod", paymentMethod.HasValue ? paymentMethod.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@PreviousStatus", previousStatus);
        cmd.Parameters.AddWithValue("@NewStatus", newStatus);
        cmd.Parameters.AddWithValue("@ReceiptReference", receiptReference ?? string.Empty);
        cmd.Parameters.AddWithValue("@Notes", notes ?? string.Empty);
        cmd.Parameters.AddWithValue("@CurrencyCode", currencyCode ?? string.Empty);
        cmd.ExecuteNonQuery();
    }
}

