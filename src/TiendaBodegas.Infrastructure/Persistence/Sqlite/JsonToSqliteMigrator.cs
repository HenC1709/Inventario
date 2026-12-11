using System.Data;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Json;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Summary of a JSON-to-SQLite migration attempt, including entity counts and balance reconciliation status.
/// </summary>
public sealed record JsonMigrationResult(
    bool Migrated,
    int SuppliersMigrated,
    int ProductsMigrated,
    int MovementsMigrated,
    bool SettingsMigrated,
    bool BalancesReconciled);

/// <summary>
/// Transactional, idempotent migrator importing legacy JSON files (<c>proveedores.json</c>, <c>productos.json</c>,
/// <c>tickets.json</c>, <c>settings.json</c>) into SQLite while preserving JSON backups.
/// </summary>
public static class JsonToSqliteMigrator
{
    /// <summary>
    /// Migrates JSON data into SQLite once when the SQLite database is empty and JSON files exist.
    /// </summary>
    public static JsonMigrationResult MigrateIfNeeded(string dataDirectory, SqliteDataContext sqliteContext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(sqliteContext);

        sqliteContext.InitializeSchema();

        using var connection = sqliteContext.CreateOpenConnection();
        if (DatabaseHasAnyData(connection))
            return new JsonMigrationResult(false, 0, 0, 0, false, true);

        var suppliersPath = Path.Combine(dataDirectory, "proveedores.json");
        var productsPath = Path.Combine(dataDirectory, "productos.json");
        var movementsPath = Path.Combine(dataDirectory, "tickets.json");
        var settingsPath = Path.Combine(dataDirectory, "settings.json");

        var hasAnyJsonFile = File.Exists(suppliersPath)
            || File.Exists(productsPath)
            || File.Exists(movementsPath)
            || File.Exists(settingsPath);

        if (!hasAnyJsonFile)
            return new JsonMigrationResult(false, 0, 0, 0, false, true);

        var jsonContext = new JsonDataContext(dataDirectory);
        jsonContext.LoadJson();

        var shouldMigrateSettings = File.Exists(settingsPath)
            || jsonContext.Suppliers.Count > 0
            || jsonContext.Products.Count > 0
            || jsonContext.StockMovements.Count > 0;

        ValidateSourceIntegrity(jsonContext, shouldMigrateSettings);

        var productsById = jsonContext.Products.ToDictionary(p => p.Id);
        var defaultCurrencyCode = string.IsNullOrWhiteSpace(jsonContext.Settings?.CurrencyCode)
            ? "USD"
            : jsonContext.Settings.CurrencyCode.Trim().ToUpperInvariant();

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable, deferred: false);
        if (DatabaseHasAnyData(connection, transaction))
        {
            transaction.Rollback();
            return new JsonMigrationResult(false, 0, 0, 0, false, true);
        }

        InsertSuppliers(connection, transaction, jsonContext.Suppliers);
        InsertProducts(connection, transaction, jsonContext.Products);
        InsertMovements(connection, transaction, jsonContext.StockMovements, productsById, defaultCurrencyCode);

        if (shouldMigrateSettings)
            InsertSettings(connection, transaction, jsonContext.Settings!);

        ReconcileCountsAndBalances(connection, transaction, jsonContext);

        using (var metaCommand = connection.CreateCommand())
        {
            metaCommand.Transaction = transaction;
            metaCommand.CommandText = """
                INSERT OR REPLACE INTO AppMetadata (Key, Value)
                VALUES ('InitialSeedCompleted', '1');
                """;
            metaCommand.ExecuteNonQuery();
        }

        transaction.Commit();

        return new JsonMigrationResult(
            Migrated: true,
            SuppliersMigrated: jsonContext.Suppliers.Count,
            ProductsMigrated: jsonContext.Products.Count,
            MovementsMigrated: jsonContext.StockMovements.Count,
            SettingsMigrated: shouldMigrateSettings,
            BalancesReconciled: true);
    }

    private static bool DatabaseHasAnyData(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT CASE
                WHEN EXISTS(SELECT 1 FROM Suppliers)
                  OR EXISTS(SELECT 1 FROM Products)
                  OR EXISTS(SELECT 1 FROM StockMovements)
                  OR EXISTS(SELECT 1 FROM Settings)
                THEN 1 ELSE 0 END;
            """;
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
    }

    private static void ValidateSourceIntegrity(JsonDataContext jsonContext, bool shouldMigrateSettings)
    {
        var supplierIds = new HashSet<int>();
        var supplierCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var supplier in jsonContext.Suppliers)
        {
            if (supplier is null)
                throw new InvalidOperationException("Se encontró un proveedor nulo en proveedores.json.");

            if (supplier.Id <= 0)
                throw new InvalidOperationException($"Proveedor con identificador inválido ({supplier.Id}) durante la migración JSON.");

            if (!supplierIds.Add(supplier.Id))
                throw new InvalidOperationException($"Identificador de proveedor duplicado ({supplier.Id}) en proveedores.json.");

            if (string.IsNullOrWhiteSpace(supplier.Name))
                throw new InvalidOperationException($"El proveedor #{supplier.Id} no tiene un nombre válido en proveedores.json.");

            if (supplier.Contact is null)
                throw new InvalidOperationException($"El proveedor #{supplier.Id} tiene un valor nulo en Contacto en proveedores.json.");

            if (supplier.MainCategory is null)
                throw new InvalidOperationException($"El proveedor #{supplier.Id} tiene un valor nulo en CategoriaPrincipal en proveedores.json.");

            if (!Enum.IsDefined(supplier.Status))
                throw new InvalidOperationException($"El proveedor #{supplier.Id} tiene un estado inválido ({(int)supplier.Status}) en proveedores.json.");

            var resolvedCode = string.IsNullOrWhiteSpace(supplier.Code) ? $"PRV-{supplier.Id:D2}" : supplier.Code.Trim();
            if (!supplierCodes.Add(resolvedCode))
                throw new InvalidOperationException($"Código de proveedor duplicado ({resolvedCode}) en proveedores.json.");
        }

        var productIds = new HashSet<int>();
        var productSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var product in jsonContext.Products)
        {
            if (product is null)
                throw new InvalidOperationException("Se encontró un producto nulo en productos.json.");

            if (product.Id <= 0)
                throw new InvalidOperationException($"Producto con identificador inválido ({product.Id}) durante la migración JSON.");

            if (!productIds.Add(product.Id))
                throw new InvalidOperationException($"Identificador de producto duplicado ({product.Id}) en productos.json.");

            if (string.IsNullOrWhiteSpace(product.Name))
                throw new InvalidOperationException($"El producto #{product.Id} no tiene un nombre válido en productos.json.");

            if (string.IsNullOrWhiteSpace(product.SKU))
                throw new InvalidOperationException($"Producto #{product.Id} sin SKU válido en productos.json.");

            var normalizedSku = product.SKU.Trim();
            if (!productSkus.Add(normalizedSku))
                throw new InvalidOperationException($"SKU duplicado ({normalizedSku}) en productos.json.");

            if (product.Category is null)
                throw new InvalidOperationException($"El producto #{product.Id} ({normalizedSku}) tiene un valor nulo en Categoria en productos.json.");

            if (product.PurchasePrice < 0m)
                throw new InvalidOperationException($"El producto #{product.Id} ({normalizedSku}) tiene un precio de compra negativo ({product.PurchasePrice}).");

            if (product.SalePrice <= 0m)
                throw new InvalidOperationException($"El producto #{product.Id} ({normalizedSku}) tiene un precio de venta inválido ({product.SalePrice}); debe ser mayor a cero.");

            if (product.MinStock < 0)
                throw new InvalidOperationException($"El producto #{product.Id} ({normalizedSku}) tiene un stock mínimo negativo ({product.MinStock}).");

            if (product.SupplierId.HasValue && !supplierIds.Contains(product.SupplierId.Value))
                throw new InvalidOperationException($"El producto #{product.Id} ({normalizedSku}) referencia al proveedor inexistente #{product.SupplierId.Value}.");
        }

        var movementIds = new HashSet<int>();
        foreach (var movement in jsonContext.StockMovements)
        {
            if (movement is null)
                throw new InvalidOperationException("Se encontró un movimiento nulo en tickets.json.");

            if (movement.Id <= 0)
                throw new InvalidOperationException($"Movimiento con identificador inválido ({movement.Id}) durante la migración JSON.");

            if (!movementIds.Add(movement.Id))
                throw new InvalidOperationException($"Identificador de movimiento duplicado ({movement.Id}) en tickets.json.");

            if (!productIds.Contains(movement.ProductId))
                throw new InvalidOperationException($"El movimiento #{movement.Id} referencia al producto inexistente #{movement.ProductId}.");

            if (movement.Quantity <= 0)
                throw new InvalidOperationException($"El movimiento #{movement.Id} tiene una cantidad inválida ({movement.Quantity}).");

            if (!Enum.IsDefined(movement.PaymentMethod))
                throw new InvalidOperationException($"El movimiento #{movement.Id} tiene un medio de pago inválido ({(int)movement.PaymentMethod}).");

            if (movement.CommissionPercent < 0m || movement.CommissionPercent > 100m)
                throw new InvalidOperationException($"El movimiento #{movement.Id} tiene un porcentaje de comisión fuera de rango ({movement.CommissionPercent}).");

            if (movement.CommissionAmount < 0m)
                throw new InvalidOperationException($"El movimiento #{movement.Id} tiene un monto de comisión negativo ({movement.CommissionAmount}).");

            if (movement.NetAmount < 0m)
                throw new InvalidOperationException($"El movimiento #{movement.Id} tiene un monto neto negativo ({movement.NetAmount}).");

            if (movement.UnitPrice.HasValue && movement.UnitPrice.Value < 0m)
                throw new InvalidOperationException($"El movimiento #{movement.Id} tiene un precio unitario negativo ({movement.UnitPrice.Value}).");
        }

        if (shouldMigrateSettings)
        {
            var settings = jsonContext.Settings
                ?? throw new InvalidOperationException("La configuración en settings.json es nula.");

            if (string.IsNullOrWhiteSpace(settings.BusinessName))
                throw new InvalidOperationException("El nombre del negocio en settings.json es obligatorio.");

            if (string.IsNullOrWhiteSpace(settings.CurrencyCode))
                throw new InvalidOperationException("La moneda principal en settings.json es obligatoria.");

            if (settings.DefaultLowStockThreshold < 0)
                throw new InvalidOperationException($"El umbral de bajo stock en settings.json no puede ser negativo ({settings.DefaultLowStockThreshold}).");

            if (settings.ShippingBaseFee < 0m || settings.ShippingRatePerKm < 0m || settings.ShippingRatePerMinute < 0m)
                throw new InvalidOperationException("Las tarifas de envío en settings.json no pueden ser negativas.");

            if (settings.AddiCommissionPercent < 0m || settings.AddiCommissionPercent > 100m
                || settings.SistecreditoCommissionPercent < 0m || settings.SistecreditoCommissionPercent > 100m)
            {
                throw new InvalidOperationException("Los porcentajes de comisión en settings.json deben estar entre 0 y 100.");
            }

            if (!Enum.IsDefined(settings.CreditFeeMode))
                throw new InvalidOperationException($"El modo de comisión de crédito en settings.json no es válido ({(int)settings.CreditFeeMode}).");
        }
    }

    private static void InsertSuppliers(SqliteConnection connection, SqliteTransaction transaction, IReadOnlyList<Supplier> suppliers)
    {
        foreach (var supplier in suppliers)
        {
            var resolvedCode = string.IsNullOrWhiteSpace(supplier.Code)
                ? $"PRV-{supplier.Id:D2}"
                : supplier.Code.Trim();

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Suppliers (Id, Code, Name, Contact, MainCategory, Status)
                VALUES (@Id, @Code, @Name, @Contact, @MainCategory, @Status);
                """;
            command.Parameters.AddWithValue("@Id", supplier.Id);
            command.Parameters.AddWithValue("@Code", resolvedCode);
            command.Parameters.AddWithValue("@Name", supplier.Name.Trim());
            command.Parameters.AddWithValue("@Contact", supplier.Contact.Trim());
            command.Parameters.AddWithValue("@MainCategory", supplier.MainCategory.Trim());
            command.Parameters.AddWithValue("@Status", (int)supplier.Status);
            command.ExecuteNonQuery();
        }
    }

    private static void InsertProducts(SqliteConnection connection, SqliteTransaction transaction, IReadOnlyList<Product> products)
    {
        foreach (var product in products)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Products (Id, Name, SKU, Category, SupplierId, PurchasePrice, SalePrice, MinStock)
                VALUES (@Id, @Name, @Sku, @Category, @SupplierId, @PurchasePrice, @SalePrice, @MinStock);
                """;
            command.Parameters.AddWithValue("@Id", product.Id);
            command.Parameters.AddWithValue("@Name", product.Name.Trim());
            command.Parameters.AddWithValue("@Sku", product.SKU.Trim());
            command.Parameters.AddWithValue("@Category", product.Category.Trim());
            command.Parameters.AddWithValue("@SupplierId", product.SupplierId.HasValue ? product.SupplierId.Value : DBNull.Value);
            command.Parameters.AddWithValue("@PurchasePrice", product.PurchasePrice.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@SalePrice", product.SalePrice.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@MinStock", product.MinStock);
            command.ExecuteNonQuery();
        }
    }

    private static void InsertMovements(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<StockMovement> movements,
        IReadOnlyDictionary<int, Product> productsById,
        string defaultCurrencyCode)
    {
        foreach (var movement in movements)
        {
            var product = productsById[movement.ProductId];
            var resolvedUnitPrice = movement.UnitPrice
                ?? (movement.MovementType == MovementType.Exit ? product.SalePrice : product.PurchasePrice);
            var resolvedCurrencyCode = string.IsNullOrWhiteSpace(movement.CurrencyCode)
                ? defaultCurrencyCode
                : movement.CurrencyCode.Trim().ToUpperInvariant();
            var resolvedProductSku = string.IsNullOrWhiteSpace(movement.ProductSku)
                ? product.SKU.Trim()
                : movement.ProductSku.Trim();
            var resolvedPerformedByGuid = movement.PerformedByGuid.HasValue && movement.PerformedByGuid.Value != Guid.Empty
                ? movement.PerformedByGuid.Value.ToString("D")
                : string.Empty;
            var resolvedPerformedByName = string.IsNullOrWhiteSpace(movement.PerformedByName)
                ? "Sistema"
                : movement.PerformedByName.Trim();
            var resolvedFeeAddedToCustomer = movement.FeeAddedToCustomer && movement.CommissionAmount > 0m ? 1 : 0;

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO StockMovements (
                    Id, Date, ProductId, Quantity, MovementType, Notes,
                    PerformedByGuid, PerformedByName,
                    PaymentMethod, PaymentReference, CustomerName,
                    CommissionPercent, CommissionAmount, NetAmount, FeeAddedToCustomer,
                    UnitPrice, CurrencyCode, ProductSku, OriginType, ShippingFee
                )
                VALUES (
                    @Id, @Date, @ProductId, @Quantity, @MovementType, @Notes,
                    @PerformedByGuid, @PerformedByName,
                    @PaymentMethod, @PaymentReference, @CustomerName,
                    @CommissionPercent, @CommissionAmount, @NetAmount, @FeeAddedToCustomer,
                    @UnitPrice, @CurrencyCode, @ProductSku, @OriginType, @ShippingFee
                );
                """;
            command.Parameters.AddWithValue("@Id", movement.Id);
            command.Parameters.AddWithValue("@Date", movement.Date.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@ProductId", movement.ProductId);
            command.Parameters.AddWithValue("@Quantity", movement.Quantity);
            command.Parameters.AddWithValue("@MovementType", (int)movement.MovementType);
            command.Parameters.AddWithValue("@Notes", movement.Notes ?? string.Empty);
            command.Parameters.AddWithValue("@PerformedByGuid", resolvedPerformedByGuid);
            command.Parameters.AddWithValue("@PerformedByName", resolvedPerformedByName);
            command.Parameters.AddWithValue("@PaymentMethod", (int)movement.PaymentMethod);
            command.Parameters.AddWithValue("@PaymentReference", (movement.PaymentReference ?? string.Empty).Trim());
            command.Parameters.AddWithValue("@CustomerName", (movement.CustomerName ?? string.Empty).Trim());
            command.Parameters.AddWithValue("@CommissionPercent", movement.CommissionPercent.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@CommissionAmount", movement.CommissionAmount.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@NetAmount", movement.NetAmount.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@FeeAddedToCustomer", resolvedFeeAddedToCustomer);
            command.Parameters.AddWithValue("@UnitPrice", resolvedUnitPrice.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@CurrencyCode", resolvedCurrencyCode);
            command.Parameters.AddWithValue("@ProductSku", resolvedProductSku);
            command.Parameters.AddWithValue("@OriginType", (int)movement.OriginType);
            command.Parameters.AddWithValue("@ShippingFee", movement.ShippingFee.ToString(CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
        }
    }

    private static void InsertSettings(SqliteConnection connection, SqliteTransaction transaction, AppSettings settings)
    {
        var normalizedEnabledMethods = PaymentMethodCatalog.SerializeEnabledMethods(
            PaymentMethodCatalog.ParseEnabledMethods(settings.EnabledPaymentMethods));

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Settings (
                Id, BusinessName, CurrencyCode, DefaultLowStockThreshold, ThemeMode,
                ShippingBaseFee, ShippingRatePerKm, ShippingRatePerMinute,
                EnabledPaymentMethods, AddiCommissionPercent, SistecreditoCommissionPercent, CreditFeeMode
            )
            VALUES (
                1, @BusinessName, @CurrencyCode, @Threshold, @ThemeMode,
                @ShippingBaseFee, @ShippingRatePerKm, @ShippingRatePerMinute,
                @EnabledPaymentMethods, @AddiCommissionPercent, @SistecreditoCommissionPercent, @CreditFeeMode
            );
            """;
        command.Parameters.AddWithValue("@BusinessName", settings.BusinessName.Trim());
        command.Parameters.AddWithValue("@CurrencyCode", settings.CurrencyCode.Trim().ToUpperInvariant());
        command.Parameters.AddWithValue("@Threshold", settings.DefaultLowStockThreshold);
        command.Parameters.AddWithValue("@ThemeMode", ThemeModes.Normalize(settings.ThemeMode));
        command.Parameters.AddWithValue("@ShippingBaseFee", settings.ShippingBaseFee.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ShippingRatePerKm", settings.ShippingRatePerKm.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ShippingRatePerMinute", settings.ShippingRatePerMinute.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@EnabledPaymentMethods", normalizedEnabledMethods);
        command.Parameters.AddWithValue("@AddiCommissionPercent", settings.AddiCommissionPercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@SistecreditoCommissionPercent", settings.SistecreditoCommissionPercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CreditFeeMode", (int)settings.CreditFeeMode);
        command.ExecuteNonQuery();
    }

    private static void ReconcileCountsAndBalances(
        SqliteConnection connection,
        SqliteTransaction transaction,
        JsonDataContext jsonContext)
    {
        var supplierCount = ExecuteCount(connection, transaction, "Suppliers");
        var productCount = ExecuteCount(connection, transaction, "Products");
        var movementCount = ExecuteCount(connection, transaction, "StockMovements");

        if (supplierCount != jsonContext.Suppliers.Count
            || productCount != jsonContext.Products.Count
            || movementCount != jsonContext.StockMovements.Count)
        {
            throw new InvalidOperationException("La conciliación de conteos entre JSON y SQLite falló; se revierte la migración.");
        }

        var expectedBalances = jsonContext.Products.ToDictionary(p => p.Id, _ => 0);
        foreach (var movement in jsonContext.StockMovements)
        {
            var delta = movement.MovementType == MovementType.Entry ? movement.Quantity : -movement.Quantity;
            expectedBalances[movement.ProductId] = expectedBalances[movement.ProductId] + delta;
        }

        var actualBalances = new Dictionary<int, int>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT p.Id,
                       COALESCE(SUM(CASE
                           WHEN m.MovementType = 0 THEN m.Quantity
                           WHEN m.MovementType = 1 THEN -m.Quantity
                           ELSE 0
                       END), 0) AS NetStock
                FROM Products p
                LEFT JOIN StockMovements m ON m.ProductId = p.Id
                GROUP BY p.Id;
                """;

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                actualBalances[reader.GetInt32(0)] = reader.GetInt32(1);
            }
        }

        foreach (var (productId, expectedStock) in expectedBalances)
        {
            if (!actualBalances.TryGetValue(productId, out var actualStock) || actualStock != expectedStock)
            {
                throw new InvalidOperationException(
                    $"La conciliación de saldo falló para el producto #{productId}: esperado {expectedStock}, obtenido {actualStock}.");
            }
        }
    }

    private static int ExecuteCount(SqliteConnection connection, SqliteTransaction transaction, string tableName)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT COUNT(*) FROM {tableName};";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
