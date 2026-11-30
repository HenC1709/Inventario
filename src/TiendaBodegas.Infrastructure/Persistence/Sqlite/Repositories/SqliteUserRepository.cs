using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository implementation for <see cref="User"/> entities.
/// </summary>
public class SqliteUserRepository : IUserRepository
{
    private const string SelectColumns = "Id, UserGuid, Username, DisplayName, PasswordHash, Role, IsActive, CreatedAtUtc";

    private readonly SqliteDataContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteUserRepository"/>.
    /// </summary>
    public SqliteUserRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public IEnumerable<User> GetAll()
    {
        var users = new List<User>();
        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Users ORDER BY Id;";

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            users.Add(MapUser(reader));
        }

        return users;
    }

    /// <inheritdoc />
    public User? GetById(int id)
    {
        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Users WHERE Id = @Id;";
        command.Parameters.AddWithValue("@Id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapUser(reader) : null;
    }

    /// <inheritdoc />
    public User? GetByUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return null;

        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Users WHERE Username = @Username COLLATE NOCASE;";
        command.Parameters.AddWithValue("@Username", username.Trim());

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapUser(reader) : null;
    }

    /// <inheritdoc />
    public User? GetByGuid(Guid userGuid)
    {
        if (userGuid == Guid.Empty)
            return null;

        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Users WHERE UserGuid = @UserGuid COLLATE NOCASE;";
        command.Parameters.AddWithValue("@UserGuid", userGuid.ToString("D"));

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapUser(reader) : null;
    }

    /// <inheritdoc />
    public void Add(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (UserGuid, Username, DisplayName, PasswordHash, Role, IsActive, CreatedAtUtc)
            VALUES (@UserGuid, @Username, @DisplayName, @PasswordHash, @Role, @IsActive, @CreatedAtUtc);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@UserGuid", user.UserGuid.ToString("D"));
        command.Parameters.AddWithValue("@Username", user.Username);
        command.Parameters.AddWithValue("@DisplayName", user.DisplayName);
        command.Parameters.AddWithValue("@PasswordHash", user.PasswordHash);
        command.Parameters.AddWithValue("@Role", (int)user.Role);
        command.Parameters.AddWithValue("@IsActive", user.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("@CreatedAtUtc", user.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));

        user.AssignId(Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    public void Update(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        using var connection = _context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Users
            SET DisplayName = @DisplayName,
                PasswordHash = @PasswordHash,
                Role = @Role,
                IsActive = @IsActive
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", user.Id);
        command.Parameters.AddWithValue("@DisplayName", user.DisplayName);
        command.Parameters.AddWithValue("@PasswordHash", user.PasswordHash);
        command.Parameters.AddWithValue("@Role", (int)user.Role);
        command.Parameters.AddWithValue("@IsActive", user.IsActive ? 1 : 0);
        command.ExecuteNonQuery();
    }

    private static User MapUser(SqliteDataReader reader)
    {
        var guidText = reader.GetString(1);
        var parsedGuid = Guid.TryParse(guidText, out var userGuid) ? userGuid : Guid.NewGuid();
        var user = new User(
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            (UserRole)reader.GetInt32(5),
            reader.GetInt32(6) == 1,
            DateTime.Parse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            parsedGuid);
        user.AssignId(reader.GetInt32(0));
        return user;
    }
}
