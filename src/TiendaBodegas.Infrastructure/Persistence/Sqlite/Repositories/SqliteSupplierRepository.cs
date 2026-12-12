using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository implementation for <see cref="Supplier"/> entities.
/// </summary>
public class SqliteSupplierRepository : ISupplierRepository
{
    private const int SqliteConstraintErrorCode = 19;
    private const int SqliteConstraintUniqueExtendedErrorCode = 2067;

    private readonly SqliteDataContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteSupplierRepository"/>.
    /// </summary>
    public SqliteSupplierRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public IEnumerable<Supplier> GetAll()
    {
        var suppliers = new List<Supplier>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT Id, Code, Name, Contact, MainCategory, Status
            FROM Suppliers
            ORDER BY Id;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            suppliers.Add(MapSupplier(reader));
        }

        return suppliers;
    }

    /// <inheritdoc />
    public Supplier? GetById(int id)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT Id, Code, Name, Contact, MainCategory, Status
            FROM Suppliers
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapSupplier(reader) : null;
    }

    /// <inheritdoc />
    public Supplier? GetByCode(string code)
    {
        if (string.IsNullOrEmpty(code))
            return null;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT Id, Code, Name, Contact, MainCategory, Status
            FROM Suppliers
            WHERE Code = @Code COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("@Code", code);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapSupplier(reader) : null;
    }

    /// <inheritdoc />
    public Supplier? GetByName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return null;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT Id, Code, Name, Contact, MainCategory, Status
            FROM Suppliers
            WHERE Name = @Name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("@Name", name);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapSupplier(reader) : null;
    }

    /// <inheritdoc />
    public void Add(Supplier supplier)
    {
        ArgumentNullException.ThrowIfNull(supplier);

        var (newId, persistedCode) = _context.ExecuteInTransaction(() =>
        {
            using var lease = _context.AcquireConnection();

            var resolvedCode = string.IsNullOrWhiteSpace(supplier.Code)
                ? ResolveNextAvailableCode(lease)
                : supplier.Code.Trim();

            try
            {
                using var insertCommand = lease.CreateCommand();
                insertCommand.CommandText = """
                    INSERT INTO Suppliers (Code, Name, Contact, MainCategory, Status)
                    VALUES (@Code, @Name, @Contact, @MainCategory, @Status);
                    SELECT last_insert_rowid();
                    """;
                insertCommand.Parameters.AddWithValue("@Code", resolvedCode);
                insertCommand.Parameters.AddWithValue("@Name", supplier.Name);
                insertCommand.Parameters.AddWithValue("@Contact", supplier.Contact);
                insertCommand.Parameters.AddWithValue("@MainCategory", supplier.MainCategory);
                insertCommand.Parameters.AddWithValue("@Status", (int)supplier.Status);

                var insertedId = Convert.ToInt32(insertCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
                return (insertedId, resolvedCode);
            }
            catch (SqliteException ex) when (IsUniqueConstraintViolation(ex))
            {
                throw new InvalidOperationException("Ya existe un proveedor con el mismo código.", ex);
            }
        });

        // Mutate the in-memory entity only after the transaction has succeeded.
        supplier.AssignId(newId, persistedCode);
    }

    /// <inheritdoc />
    public void Update(Supplier supplier)
    {
        ArgumentNullException.ThrowIfNull(supplier);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            UPDATE Suppliers
            SET Code = @Code,
                Name = @Name,
                Contact = @Contact,
                MainCategory = @MainCategory,
                Status = @Status
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", supplier.Id);
        command.Parameters.AddWithValue("@Code", supplier.Code.Trim());
        command.Parameters.AddWithValue("@Name", supplier.Name);
        command.Parameters.AddWithValue("@Contact", supplier.Contact);
        command.Parameters.AddWithValue("@MainCategory", supplier.MainCategory);
        command.Parameters.AddWithValue("@Status", (int)supplier.Status);

        try
        {
            var rowsAffected = command.ExecuteNonQuery();
            if (rowsAffected == 0)
                throw new InvalidOperationException($"No se encontró el proveedor Id={supplier.Id} para actualizar.");
        }
        catch (SqliteException ex) when (IsUniqueConstraintViolation(ex))
        {
            throw new InvalidOperationException("Ya existe un proveedor con el mismo código.", ex);
        }
    }

    /// <inheritdoc />
    public void Delete(int id)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "DELETE FROM Suppliers WHERE Id = @Id;";
        command.Parameters.AddWithValue("@Id", id);
        try
        {
            command.ExecuteNonQuery();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteConstraintErrorCode)
        {
            throw new InvalidOperationException(
                "No se puede eliminar un proveedor que tiene productos asociados.",
                ex);
        }
    }

    private static string ResolveNextAvailableCode(SqliteConnectionLease lease)
    {
        int startSequence;
        using (var seqCommand = lease.CreateCommand())
        {
            seqCommand.CommandText = """
                SELECT MAX(
                    COALESCE((SELECT MAX(Id) FROM Suppliers), 0),
                    COALESCE((SELECT seq FROM sqlite_sequence WHERE name = 'Suppliers'), 0)
                ) + 1;
                """;
            startSequence = Convert.ToInt32(seqCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        var existingCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var codesCommand = lease.CreateCommand())
        {
            codesCommand.CommandText = "SELECT Code FROM Suppliers WHERE Code LIKE 'PRV-%';";
            using var reader = codesCommand.ExecuteReader();
            while (reader.Read())
            {
                existingCodes.Add(reader.GetString(0));
            }
        }

        var candidate = Math.Max(1, startSequence);
        while (true)
        {
            var candidateCode = Supplier.FormatDefaultCode(candidate);
            if (!existingCodes.Contains(candidateCode))
                return candidateCode;

            candidate = checked(candidate + 1);
        }
    }

    private static bool IsUniqueConstraintViolation(SqliteException ex) =>
        ex.SqliteExtendedErrorCode == SqliteConstraintUniqueExtendedErrorCode
        || (ex.SqliteErrorCode == SqliteConstraintErrorCode
            && ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase));

    private static Supplier MapSupplier(SqliteDataReader reader)
    {
        var id = reader.GetInt32(0);
        var code = reader.GetString(1);
        var name = reader.GetString(2);
        var contact = reader.GetString(3);
        var mainCategory = reader.GetString(4);
        var status = (SupplierStatus)reader.GetInt32(5);

        var supplier = new Supplier(name, contact, mainCategory, status, code);
        supplier.AssignId(id);
        return supplier;
    }
}
