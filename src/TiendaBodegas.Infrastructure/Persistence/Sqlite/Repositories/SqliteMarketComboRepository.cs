using System.Globalization;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository for persisted market combo component recipes.
/// </summary>
public class SqliteMarketComboRepository : IMarketComboRepository
{
    private readonly SqliteDataContext _context;

    public SqliteMarketComboRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public IReadOnlyList<MarketComboComponent> GetByComboProductId(int comboProductId)
    {
        var items = new List<MarketComboComponent>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT Id, ComboProductId, ComponentProductId, QuantityPerCombo
            FROM MarketComboComponents
            WHERE ComboProductId = @ComboProductId
            ORDER BY Id ASC;
            """;
        command.Parameters.AddWithValue("@ComboProductId", comboProductId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var component = new MarketComboComponent(
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt32(3));
            component.AssignId(reader.GetInt32(0));
            items.Add(component);
        }

        return items;
    }

    /// <inheritdoc />
    public IReadOnlySet<int> GetAllComboProductIds()
    {
        var ids = new HashSet<int>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "SELECT DISTINCT ComboProductId FROM MarketComboComponents;";

        using var reader = command.ExecuteReader();
        while (reader.Read())
            ids.Add(reader.GetInt32(0));

        return ids;
    }

    /// <inheritdoc />
    public bool IsComboProduct(int productId)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "SELECT 1 FROM MarketComboComponents WHERE ComboProductId = @ProductId LIMIT 1;";
        command.Parameters.AddWithValue("@ProductId", productId);
        return command.ExecuteScalar() is not null;
    }

    /// <inheritdoc />
    public bool IsComponentOfAnyCombo(int productId)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "SELECT 1 FROM MarketComboComponents WHERE ComponentProductId = @ProductId LIMIT 1;";
        command.Parameters.AddWithValue("@ProductId", productId);
        return command.ExecuteScalar() is not null;
    }

    /// <inheritdoc />
    public void ReplaceComponents(int comboProductId, IEnumerable<MarketComboComponent> components)
    {
        ArgumentNullException.ThrowIfNull(components);

        var list = components.ToList();
        using var lease = _context.AcquireConnection();

        using (var deleteCommand = lease.CreateCommand())
        {
            deleteCommand.CommandText = "DELETE FROM MarketComboComponents WHERE ComboProductId = @ComboProductId;";
            deleteCommand.Parameters.AddWithValue("@ComboProductId", comboProductId);
            deleteCommand.ExecuteNonQuery();
        }

        foreach (var item in list)
        {
            using var insertCommand = lease.CreateCommand();
            insertCommand.CommandText = """
                INSERT INTO MarketComboComponents (ComboProductId, ComponentProductId, QuantityPerCombo)
                VALUES (@ComboProductId, @ComponentProductId, @QuantityPerCombo);
                SELECT last_insert_rowid();
                """;
            insertCommand.Parameters.AddWithValue("@ComboProductId", comboProductId);
            insertCommand.Parameters.AddWithValue("@ComponentProductId", item.ComponentProductId);
            insertCommand.Parameters.AddWithValue("@QuantityPerCombo", item.QuantityPerCombo);

            var newId = Convert.ToInt32(insertCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
            item.AssignId(newId);
        }
    }
}
