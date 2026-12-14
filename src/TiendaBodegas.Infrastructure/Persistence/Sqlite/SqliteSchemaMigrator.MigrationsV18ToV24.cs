namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

public static partial class SqliteSchemaMigrator
{
    private static SchemaMigration[] GetMigrationsV18ToV24() =>
    [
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
}
