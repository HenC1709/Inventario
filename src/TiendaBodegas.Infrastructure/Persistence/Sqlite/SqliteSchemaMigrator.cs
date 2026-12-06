using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Manages versioned SQLite schema migrations using the <c>SchemaVersions</c> tracking table.
/// </summary>
public static class SqliteSchemaMigrator
{
    private sealed record SchemaMigration(int Version, string Description, string Sql);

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
            Description: "Add CreditFeeMode setting (AddToCustomer vs DeductFromStore), FeeAddedToCustomer flags, and reference Addi/Sistecredito defaults",
            Sql: """
                ALTER TABLE Settings ADD COLUMN CreditFeeMode INTEGER NOT NULL DEFAULT 0 CHECK (CreditFeeMode IN (0, 1));
                UPDATE Settings SET AddiCommissionPercent = '6' WHERE AddiCommissionPercent = '0';
                UPDATE Settings SET SistecreditoCommissionPercent = '5' WHERE SistecreditoCommissionPercent = '0';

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

            using var transaction = connection.BeginTransaction();

            using (var sqlCommand = connection.CreateCommand())
            {
                sqlCommand.Transaction = transaction;
                sqlCommand.CommandText = migration.Sql;
                sqlCommand.ExecuteNonQuery();
            }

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

