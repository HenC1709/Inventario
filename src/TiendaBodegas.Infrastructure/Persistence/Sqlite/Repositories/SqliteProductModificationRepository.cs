using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository for <see cref="ProductModification"/> audit records.
/// </summary>
public class SqliteProductModificationRepository : IProductModificationRepository
{
    private readonly SqliteDataContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteProductModificationRepository"/>.
    /// </summary>
    public SqliteProductModificationRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public IEnumerable<ProductModification> GetAll()
    {
        var records = new List<ProductModification>();
        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Date, ProductId, ProductSku, ProductName, ActionType, QuantityDelta, PreviousStock, NewStock, PerformedBy, Notes, PerformedByGuid
            FROM ProductModifications
            ORDER BY Date DESC, Id DESC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            records.Add(MapRecord(reader));
        }

        return records;
    }

    /// <inheritdoc />
    public IEnumerable<ProductModification> GetByProductId(int productId)
    {
        var records = new List<ProductModification>();
        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Date, ProductId, ProductSku, ProductName, ActionType, QuantityDelta, PreviousStock, NewStock, PerformedBy, Notes, PerformedByGuid
            FROM ProductModifications
            WHERE ProductId = @ProductId
            ORDER BY Date DESC, Id DESC;
            """;
        command.Parameters.AddWithValue("@ProductId", productId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            records.Add(MapRecord(reader));
        }

        return records;
    }

    /// <inheritdoc />
    public void Add(ProductModification modification)
    {
        ArgumentNullException.ThrowIfNull(modification);

        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ProductModifications (Date, ProductId, ProductSku, ProductName, ActionType, QuantityDelta, PreviousStock, NewStock, PerformedBy, Notes, PerformedByGuid)
            VALUES (@Date, @ProductId, @ProductSku, @ProductName, @ActionType, @QuantityDelta, @PreviousStock, @NewStock, @PerformedBy, @Notes, @PerformedByGuid);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@Date", modification.Date.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ProductId", modification.ProductId);
        command.Parameters.AddWithValue("@ProductSku", modification.ProductSku);
        command.Parameters.AddWithValue("@ProductName", modification.ProductName);
        command.Parameters.AddWithValue("@ActionType", modification.ActionType);
        command.Parameters.AddWithValue("@QuantityDelta", modification.QuantityDelta);
        command.Parameters.AddWithValue("@PreviousStock", modification.PreviousStock);
        command.Parameters.AddWithValue("@NewStock", modification.NewStock);
        command.Parameters.AddWithValue("@PerformedBy", modification.PerformedBy);
        command.Parameters.AddWithValue("@Notes", modification.Notes);
        command.Parameters.AddWithValue("@PerformedByGuid", modification.PerformedByGuid.HasValue ? modification.PerformedByGuid.Value.ToString("D") : string.Empty);

        var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        modification.AssignId(newId);
    }

    private static ProductModification MapRecord(SqliteDataReader reader)
    {
        var id = reader.GetInt32(0);
        var date = DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var productId = reader.GetInt32(2);
        var sku = reader.GetString(3);
        var name = reader.GetString(4);
        var actionType = reader.GetString(5);
        var delta = reader.GetInt32(6);
        var prevStock = reader.GetInt32(7);
        var newStock = reader.GetInt32(8);
        var performedBy = reader.GetString(9);
        var notes = reader.GetString(10);
        var guidText = reader.GetString(11);
        Guid? performedByGuid = Guid.TryParse(guidText, out var parsed) ? parsed : null;

        var record = new ProductModification(
            productId,
            sku,
            name,
            actionType,
            delta,
            prevStock,
            newStock,
            performedBy,
            notes,
            date,
            performedByGuid);
        record.AssignId(id);
        return record;
    }
}
