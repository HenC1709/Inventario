using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository implementation for <see cref="StockMovement"/> entities.
/// </summary>
public class SqliteStockMovementRepository : IStockMovementRepository
{
    private const string SelectColumns =
        "Id, Date, ProductId, Quantity, MovementType, Notes, PerformedByGuid, PerformedByName, "
        + "PaymentMethod, PaymentReference, CustomerName, CommissionPercent, CommissionAmount, NetAmount, FeeAddedToCustomer, "
        + "UnitPrice, CurrencyCode, ProductSku, OriginType, ShippingFee";

    private readonly SqliteDataContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteStockMovementRepository"/>.
    /// </summary>
    public SqliteStockMovementRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public IEnumerable<StockMovement> GetAll()
    {
        var movements = new List<StockMovement>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM StockMovements
            ORDER BY Id;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            movements.Add(MapMovement(reader));
        }

        return movements;
    }

    /// <inheritdoc />
    public StockMovement? GetById(int id)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM StockMovements
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapMovement(reader) : null;
    }

    /// <inheritdoc />
    public IEnumerable<StockMovement> GetByProductId(int productId)
    {
        var movements = new List<StockMovement>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM StockMovements
            WHERE ProductId = @ProductId
            ORDER BY Id;
            """;
        command.Parameters.AddWithValue("@ProductId", productId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            movements.Add(MapMovement(reader));
        }

        return movements;
    }

    /// <inheritdoc />
    public IEnumerable<StockMovement> GetByMovementType(MovementType movementType)
    {
        var movements = new List<StockMovement>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM StockMovements
            WHERE MovementType = @MovementType
            ORDER BY Id;
            """;
        command.Parameters.AddWithValue("@MovementType", (int)movementType);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            movements.Add(MapMovement(reader));
        }

        return movements;
    }

    /// <inheritdoc />
    public void Add(StockMovement movement)
    {
        ArgumentNullException.ThrowIfNull(movement);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO StockMovements (
                Date, ProductId, Quantity, MovementType, Notes, PerformedByGuid, PerformedByName,
                PaymentMethod, PaymentReference, CustomerName, CommissionPercent, CommissionAmount, NetAmount, FeeAddedToCustomer,
                UnitPrice, CurrencyCode, ProductSku, OriginType, ShippingFee
            )
            VALUES (
                @Date, @ProductId, @Quantity, @MovementType, @Notes, @PerformedByGuid, @PerformedByName,
                @PaymentMethod, @PaymentReference, @CustomerName, @CommissionPercent, @CommissionAmount, @NetAmount, @FeeAddedToCustomer,
                @UnitPrice, @CurrencyCode, @ProductSku, @OriginType, @ShippingFee
            );
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@Date", movement.Date.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ProductId", movement.ProductId);
        command.Parameters.AddWithValue("@Quantity", movement.Quantity);
        command.Parameters.AddWithValue("@MovementType", (int)movement.MovementType);
        command.Parameters.AddWithValue("@Notes", movement.Notes ?? string.Empty);
        command.Parameters.AddWithValue("@PerformedByGuid", movement.PerformedByGuid.HasValue ? movement.PerformedByGuid.Value.ToString("D") : string.Empty);
        command.Parameters.AddWithValue("@PerformedByName", string.IsNullOrWhiteSpace(movement.PerformedByName) ? "Sistema" : movement.PerformedByName);
        command.Parameters.AddWithValue("@PaymentMethod", (int)movement.PaymentMethod);
        command.Parameters.AddWithValue("@PaymentReference", movement.PaymentReference ?? string.Empty);
        command.Parameters.AddWithValue("@CustomerName", movement.CustomerName ?? string.Empty);
        command.Parameters.AddWithValue("@CommissionPercent", movement.CommissionPercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CommissionAmount", movement.CommissionAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@NetAmount", movement.NetAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@FeeAddedToCustomer", movement.FeeAddedToCustomer ? 1 : 0);
        command.Parameters.AddWithValue(
            "@UnitPrice",
            movement.UnitPrice.HasValue ? movement.UnitPrice.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
        command.Parameters.AddWithValue("@CurrencyCode", movement.CurrencyCode ?? string.Empty);
        command.Parameters.AddWithValue("@ProductSku", movement.ProductSku ?? string.Empty);
        command.Parameters.AddWithValue("@OriginType", (int)movement.OriginType);
        command.Parameters.AddWithValue("@ShippingFee", movement.ShippingFee.ToString(CultureInfo.InvariantCulture));

        var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        movement.AssignId(newId);
    }

    /// <inheritdoc />
    public void UpdateCurrencyAmountsRange(IEnumerable<StockMovement> movements)
    {
        ArgumentNullException.ThrowIfNull(movements);

        var list = movements.ToList();
        if (list.Count == 0)
            return;

        _context.ExecuteInTransaction(() =>
        {
            using var lease = _context.AcquireConnection();
            foreach (var movement in list)
            {
                using var command = lease.CreateCommand();
                command.CommandText = """
                    UPDATE StockMovements
                    SET UnitPrice = @UnitPrice,
                        CommissionAmount = @CommissionAmount,
                        NetAmount = @NetAmount,
                        CurrencyCode = @CurrencyCode,
                        ShippingFee = @ShippingFee
                    WHERE Id = @Id;
                    """;
                command.Parameters.AddWithValue("@Id", movement.Id);
                command.Parameters.AddWithValue(
                    "@UnitPrice",
                    movement.UnitPrice.HasValue ? movement.UnitPrice.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
                command.Parameters.AddWithValue("@CommissionAmount", movement.CommissionAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@NetAmount", movement.NetAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@CurrencyCode", movement.CurrencyCode ?? string.Empty);
                command.Parameters.AddWithValue("@ShippingFee", movement.ShippingFee.ToString(CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }
        });
    }

    /// <inheritdoc />
    public int GetStockSumByProductId(int productId)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(CASE
                WHEN MovementType = 0 THEN Quantity
                WHEN MovementType = 1 THEN -Quantity
                ELSE 0
            END), 0)
            FROM StockMovements
            WHERE ProductId = @ProductId AND MovementType IN (0, 1);
            """;
        command.Parameters.AddWithValue("@ProductId", productId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<int, int> GetStockSumsByProduct()
    {
        var totals = new Dictionary<int, int>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT ProductId,
                   COALESCE(SUM(CASE
                       WHEN MovementType = 0 THEN Quantity
                       WHEN MovementType = 1 THEN -Quantity
                       ELSE 0
                   END), 0)
            FROM StockMovements
            WHERE MovementType IN (0, 1)
            GROUP BY ProductId;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            totals[reader.GetInt32(0)] = reader.GetInt32(1);
        }

        return totals;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<int, DateTime> GetLastMovementDateByProduct()
    {
        var latestByProduct = new Dictionary<int, DateTime>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT ProductId, MAX(Date)
            FROM StockMovements
            WHERE MovementType IN (0, 1)
            GROUP BY ProductId;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(1))
                continue;

            var parsed = DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            latestByProduct[reader.GetInt32(0)] = parsed;
        }

        return latestByProduct;
    }

    /// <inheritdoc />
    public void Delete(int id)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "DELETE FROM StockMovements WHERE Id = @Id;";
        command.Parameters.AddWithValue("@Id", id);

        var affected = command.ExecuteNonQuery();
        if (affected == 0)
            throw new InvalidOperationException($"No se encontró el movimiento de stock con ID {id} para eliminar.");
    }

    private static StockMovement MapMovement(SqliteDataReader reader)
    {
        var id = reader.GetInt32(0);
        var date = DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var productId = reader.GetInt32(2);
        var quantity = reader.GetInt32(3);
        var movementType = (MovementType)reader.GetInt32(4);
        var notes = reader.GetString(5);
        var guidText = reader.GetString(6);
        Guid? performedByGuid = Guid.TryParse(guidText, out var parsed) ? parsed : null;
        var performedByName = reader.GetString(7);
        var paymentMethod = (PaymentMethodType)reader.GetInt32(8);
        var paymentReference = reader.GetString(9);
        var customerName = reader.GetString(10);
        var commissionPercent = decimal.Parse(reader.GetString(11), CultureInfo.InvariantCulture);
        var commissionAmount = decimal.Parse(reader.GetString(12), CultureInfo.InvariantCulture);
        var netAmount = decimal.Parse(reader.GetString(13), CultureInfo.InvariantCulture);
        var feeAddedToCustomer = reader.GetInt32(14) != 0;
        decimal? unitPrice = reader.IsDBNull(15)
            ? null
            : decimal.Parse(reader.GetString(15), CultureInfo.InvariantCulture);
        var currencyCode = reader.IsDBNull(16) ? string.Empty : reader.GetString(16);
        var productSku = reader.IsDBNull(17) ? string.Empty : reader.GetString(17);
        var originType = reader.IsDBNull(18) ? MovementOriginType.Standard : (MovementOriginType)reader.GetInt32(18);
        var shippingFee = reader.IsDBNull(19) ? 0m : decimal.Parse(reader.GetString(19), CultureInfo.InvariantCulture);

        var movement = new StockMovement(
            productId,
            quantity,
            movementType,
            notes,
            date,
            performedByGuid,
            performedByName,
            paymentMethod,
            paymentReference,
            customerName,
            commissionPercent,
            commissionAmount,
            netAmount,
            feeAddedToCustomer,
            unitPrice,
            currencyCode,
            productSku,
            originType,
            shippingFee);
        movement.AssignId(id);
        return movement;
    }
}
