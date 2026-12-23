using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository for <see cref="DispatchOrder"/> shipment rectification records.
/// </summary>
public class SqliteDispatchRepository : IDispatchRepository
{
    private readonly SqliteDataContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteDispatchRepository"/>.
    /// </summary>
    public SqliteDispatchRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public IEnumerable<DispatchOrder> GetAll()
    {
        var items = new List<DispatchOrder>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT Id, CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity,
                   UnitPrice, SubtotalAmount, DistanceKm, EstimatedMinutes, ShippingFee, TotalAmount,
                   PaymentMethod, Status, RecipientName, DestinationAddress, ReferenceCode, Notes,
                   CreatedBy, ReviewedBy, ReviewNotes, StockRestored,
                   OriginChannel, PaymentPlatform, ProofFilePath, CourierName, ShippingPaidByCustomerOnDelivery,
                   CreatedByGuid, ReviewedByGuid, SalePaymentMethod, CommissionPercent, CommissionAmount, FeeAddedToCustomer, CurrencyCode
            FROM Dispatches
            ORDER BY CreatedAt DESC, Id DESC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(MapOrder(reader));
        }

        return items;
    }

    /// <inheritdoc />
    public DispatchOrder? GetById(int id)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT Id, CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity,
                   UnitPrice, SubtotalAmount, DistanceKm, EstimatedMinutes, ShippingFee, TotalAmount,
                   PaymentMethod, Status, RecipientName, DestinationAddress, ReferenceCode, Notes,
                   CreatedBy, ReviewedBy, ReviewNotes, StockRestored,
                   OriginChannel, PaymentPlatform, ProofFilePath, CourierName, ShippingPaidByCustomerOnDelivery,
                   CreatedByGuid, ReviewedByGuid, SalePaymentMethod, CommissionPercent, CommissionAmount, FeeAddedToCustomer, CurrencyCode
            FROM Dispatches
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapOrder(reader) : null;
    }

    /// <inheritdoc />
    public int CountByStatus(DispatchStatus status)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Dispatches WHERE Status = @Status;";
        command.Parameters.AddWithValue("@Status", (int)status);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public bool ExistsByProductId(int productId)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "SELECT 1 FROM Dispatches WHERE ProductId = @ProductId LIMIT 1;";
        command.Parameters.AddWithValue("@ProductId", productId);
        return command.ExecuteScalar() is not null;
    }

    /// <inheritdoc />
    public IReadOnlySet<int> GetMovementIdsByStatuses(params DispatchStatus[] statuses)
    {
        var ids = new HashSet<int>();
        if (statuses == null || statuses.Length == 0)
            return ids;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        var paramNames = new string[statuses.Length];
        for (var i = 0; i < statuses.Length; i++)
        {
            paramNames[i] = $"@S{i}";
            command.Parameters.AddWithValue(paramNames[i], (int)statuses[i]);
        }

        command.CommandText = $"SELECT MovementId FROM Dispatches WHERE MovementId > 0 AND Status IN ({string.Join(", ", paramNames)});";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ids.Add(reader.GetInt32(0));
        }

        return ids;
    }

    /// <inheritdoc />
    public void Add(DispatchOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO Dispatches (
                CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity,
                UnitPrice, SubtotalAmount, DistanceKm, EstimatedMinutes, ShippingFee, TotalAmount,
                PaymentMethod, Status, RecipientName, DestinationAddress, ReferenceCode, Notes,
                CreatedBy, ReviewedBy, ReviewNotes, StockRestored,
                OriginChannel, PaymentPlatform, ProofFilePath, CourierName, ShippingPaidByCustomerOnDelivery,
                CreatedByGuid, ReviewedByGuid, SalePaymentMethod, CommissionPercent, CommissionAmount, FeeAddedToCustomer, CurrencyCode
            )
            VALUES (
                @CreatedAt, @UpdatedAt, @MovementId, @ProductId, @ProductSku, @ProductName, @Quantity,
                @UnitPrice, @SubtotalAmount, @DistanceKm, @EstimatedMinutes, @ShippingFee, @TotalAmount,
                @PaymentMethod, @Status, @RecipientName, @DestinationAddress, @ReferenceCode, @Notes,
                @CreatedBy, @ReviewedBy, @ReviewNotes, @StockRestored,
                @OriginChannel, @PaymentPlatform, @ProofFilePath, @CourierName, @ShippingPaidByCustomerOnDelivery,
                @CreatedByGuid, @ReviewedByGuid, @SalePaymentMethod, @CommissionPercent, @CommissionAmount, @FeeAddedToCustomer, @CurrencyCode
            );
            SELECT last_insert_rowid();
            """;
        BindParameters(command, order);

        var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        order.AssignId(newId);
    }

    /// <inheritdoc />
    public void Update(DispatchOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            UPDATE Dispatches SET
                UpdatedAt = @UpdatedAt,
                Status = @Status,
                ReviewedBy = @ReviewedBy,
                ReviewedByGuid = @ReviewedByGuid,
                ReviewNotes = @ReviewNotes,
                StockRestored = @StockRestored
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", order.Id);
        command.Parameters.AddWithValue("@UpdatedAt", order.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Status", (int)order.Status);
        command.Parameters.AddWithValue("@ReviewedBy", order.ReviewedBy);
        command.Parameters.AddWithValue("@ReviewedByGuid", order.ReviewedByGuid.HasValue ? order.ReviewedByGuid.Value.ToString("D") : string.Empty);
        command.Parameters.AddWithValue("@ReviewNotes", order.ReviewNotes);
        command.Parameters.AddWithValue("@StockRestored", order.StockRestored ? 1 : 0);
        var rowsAffected = command.ExecuteNonQuery();
        if (rowsAffected == 0)
            throw new InvalidOperationException($"No se encontró el envío Id={order.Id} para actualizar.");
    }

    /// <inheritdoc />
    public void UpdateCurrencyAmountsRange(IEnumerable<DispatchOrder> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);

        var list = orders.ToList();
        if (list.Count == 0)
            return;

        _context.ExecuteInTransaction(() =>
        {
            using var lease = _context.AcquireConnection();
            foreach (var order in list)
            {
                using var command = lease.CreateCommand();
                command.CommandText = """
                    UPDATE Dispatches SET
                        UnitPrice = @UnitPrice,
                        SubtotalAmount = @SubtotalAmount,
                        ShippingFee = @ShippingFee,
                        TotalAmount = @TotalAmount,
                        CommissionAmount = @CommissionAmount,
                        CurrencyCode = @CurrencyCode
                    WHERE Id = @Id;
                    """;
                command.Parameters.AddWithValue("@Id", order.Id);
                command.Parameters.AddWithValue("@UnitPrice", order.UnitPrice.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@SubtotalAmount", order.SubtotalAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@ShippingFee", order.ShippingFee.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@TotalAmount", order.TotalAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@CommissionAmount", order.CommissionAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@CurrencyCode", order.CurrencyCode ?? string.Empty);
                command.ExecuteNonQuery();
            }
        });
    }

    private static void BindParameters(SqliteCommand command, DispatchOrder order)
    {
        command.Parameters.AddWithValue("@CreatedAt", order.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@UpdatedAt", order.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@MovementId", order.MovementId);
        command.Parameters.AddWithValue("@ProductId", order.ProductId);
        command.Parameters.AddWithValue("@ProductSku", order.ProductSku);
        command.Parameters.AddWithValue("@ProductName", order.ProductName);
        command.Parameters.AddWithValue("@Quantity", order.Quantity);
        command.Parameters.AddWithValue("@UnitPrice", order.UnitPrice.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@SubtotalAmount", order.SubtotalAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@DistanceKm", order.DistanceKm.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@EstimatedMinutes", order.EstimatedMinutes);
        command.Parameters.AddWithValue("@ShippingFee", order.ShippingFee.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@TotalAmount", order.TotalAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@PaymentMethod", (int)order.PaymentMethod);
        command.Parameters.AddWithValue("@Status", (int)order.Status);
        command.Parameters.AddWithValue("@RecipientName", order.RecipientName);
        command.Parameters.AddWithValue("@DestinationAddress", order.DestinationAddress);
        command.Parameters.AddWithValue("@ReferenceCode", order.ReferenceCode);
        command.Parameters.AddWithValue("@Notes", order.Notes);
        command.Parameters.AddWithValue("@CreatedBy", order.CreatedBy);
        command.Parameters.AddWithValue("@ReviewedBy", order.ReviewedBy);
        command.Parameters.AddWithValue("@ReviewNotes", order.ReviewNotes);
        command.Parameters.AddWithValue("@StockRestored", order.StockRestored ? 1 : 0);
        command.Parameters.AddWithValue("@OriginChannel", order.OriginChannel);
        command.Parameters.AddWithValue("@PaymentPlatform", order.PaymentPlatform);
        command.Parameters.AddWithValue("@ProofFilePath", order.ProofFilePath);
        command.Parameters.AddWithValue("@CourierName", order.CourierName);
        command.Parameters.AddWithValue("@ShippingPaidByCustomerOnDelivery", order.ShippingPaidByCustomerOnDelivery ? 1 : 0);
        command.Parameters.AddWithValue("@CreatedByGuid", order.CreatedByGuid.HasValue ? order.CreatedByGuid.Value.ToString("D") : string.Empty);
        command.Parameters.AddWithValue("@ReviewedByGuid", order.ReviewedByGuid.HasValue ? order.ReviewedByGuid.Value.ToString("D") : string.Empty);
        command.Parameters.AddWithValue("@SalePaymentMethod", (int)order.SalePaymentMethod);
        command.Parameters.AddWithValue("@CommissionPercent", order.CommissionPercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CommissionAmount", order.CommissionAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@FeeAddedToCustomer", order.FeeAddedToCustomer ? 1 : 0);
        command.Parameters.AddWithValue("@CurrencyCode", order.CurrencyCode ?? string.Empty);
    }

    private static DispatchOrder MapOrder(SqliteDataReader reader)
    {
        var createdGuidText = reader.GetString(29);
        var reviewedGuidText = reader.GetString(30);
        Guid? createdByGuid = Guid.TryParse(createdGuidText, out var parsedCreated) ? parsedCreated : null;
        Guid? reviewedByGuid = Guid.TryParse(reviewedGuidText, out var parsedReviewed) ? parsedReviewed : null;

        return DispatchOrder.Hydrate(
            id: reader.GetInt32(0),
            createdAt: DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            updatedAt: DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            movementId: reader.GetInt32(3),
            productId: reader.GetInt32(4),
            productSku: reader.GetString(5),
            productName: reader.GetString(6),
            quantity: reader.GetInt32(7),
            unitPrice: decimal.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
            subtotalAmount: decimal.Parse(reader.GetString(9), CultureInfo.InvariantCulture),
            distanceKm: decimal.Parse(reader.GetString(10), CultureInfo.InvariantCulture),
            estimatedMinutes: reader.GetInt32(11),
            shippingFee: decimal.Parse(reader.GetString(12), CultureInfo.InvariantCulture),
            totalAmount: decimal.Parse(reader.GetString(13), CultureInfo.InvariantCulture),
            paymentMethod: (DispatchPaymentMethod)reader.GetInt32(14),
            status: (DispatchStatus)reader.GetInt32(15),
            recipientName: reader.GetString(16),
            destinationAddress: reader.GetString(17),
            referenceCode: reader.GetString(18),
            notes: reader.GetString(19),
            createdBy: reader.GetString(20),
            reviewedBy: reader.GetString(21),
            reviewNotes: reader.GetString(22),
            stockRestored: reader.GetInt32(23) != 0,
            originChannel: reader.GetString(24),
            paymentPlatform: reader.GetString(25),
            proofFilePath: reader.GetString(26),
            courierName: reader.GetString(27),
            shippingPaidByCustomerOnDelivery: reader.GetInt32(28) != 0,
            createdByGuid: createdByGuid,
            reviewedByGuid: reviewedByGuid,
            salePaymentMethod: (PaymentMethodType)reader.GetInt32(31),
            commissionPercent: decimal.Parse(reader.GetString(32), CultureInfo.InvariantCulture),
            commissionAmount: decimal.Parse(reader.GetString(33), CultureInfo.InvariantCulture),
            feeAddedToCustomer: reader.GetInt32(34) != 0,
            currencyCode: reader.IsDBNull(35) ? string.Empty : reader.GetString(35));
    }
}
