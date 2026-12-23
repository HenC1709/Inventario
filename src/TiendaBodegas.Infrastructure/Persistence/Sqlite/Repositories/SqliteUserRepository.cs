using System.Globalization;
using System.IO;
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
    private const string SelectColumns =
        "Id, UserGuid, Username, DisplayName, PasswordHash, Role, IsActive, CreatedAtUtc, "
        + "RecoveryKeyHash, RecoveryFailedAttempts, RecoveryLockedUntilUtc, FailedLoginAttempts, LoginLockedUntilUtc, IsOwner";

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
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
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
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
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

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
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

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Users WHERE UserGuid = @UserGuid COLLATE NOCASE;";
        command.Parameters.AddWithValue("@UserGuid", userGuid.ToString("D"));

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapUser(reader) : null;
    }

    /// <inheritdoc />
    public void Add(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (
                UserGuid, Username, DisplayName, PasswordHash, Role, IsActive, CreatedAtUtc,
                RecoveryKeyHash, RecoveryFailedAttempts, RecoveryLockedUntilUtc, FailedLoginAttempts, LoginLockedUntilUtc, IsOwner
            )
            VALUES (
                @UserGuid, @Username, @DisplayName, @PasswordHash, @Role, @IsActive, @CreatedAtUtc,
                @RecoveryKeyHash, @RecoveryFailedAttempts, @RecoveryLockedUntilUtc, @FailedLoginAttempts, @LoginLockedUntilUtc, @IsOwner
            );
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@UserGuid", user.UserGuid.ToString("D"));
        command.Parameters.AddWithValue("@Username", user.Username);
        command.Parameters.AddWithValue("@DisplayName", user.DisplayName);
        command.Parameters.AddWithValue("@PasswordHash", user.PasswordHash);
        command.Parameters.AddWithValue("@Role", (int)user.Role);
        command.Parameters.AddWithValue("@IsActive", user.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("@CreatedAtUtc", user.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@RecoveryKeyHash", (object?)user.RecoveryKeyHash ?? DBNull.Value);
        command.Parameters.AddWithValue("@RecoveryFailedAttempts", user.RecoveryFailedAttempts);
        command.Parameters.AddWithValue(
            "@RecoveryLockedUntilUtc",
            user.RecoveryLockedUntilUtc.HasValue
                ? user.RecoveryLockedUntilUtc.Value.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        command.Parameters.AddWithValue("@FailedLoginAttempts", user.FailedLoginAttempts);
        command.Parameters.AddWithValue(
            "@LoginLockedUntilUtc",
            user.LoginLockedUntilUtc.HasValue
                ? user.LoginLockedUntilUtc.Value.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        command.Parameters.AddWithValue("@IsOwner", user.IsOwner ? 1 : 0);

        try
        {
            user.AssignId(Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19
            && ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase))
        {
            if (ex.Message.Contains("Users.Role", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("UX_Users_SingleAdmin", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("UX_Users_SingleOwner", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Ya existe una cuenta de administrador/propietario registrada.", ex);
            }

            throw new InvalidOperationException("Ya existe una cuenta con el mismo nombre de usuario.", ex);
        }
    }

    /// <inheritdoc />
    public void Update(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            UPDATE Users
            SET DisplayName = @DisplayName,
                PasswordHash = @PasswordHash,
                Role = @Role,
                IsActive = @IsActive,
                RecoveryKeyHash = @RecoveryKeyHash,
                RecoveryFailedAttempts = @RecoveryFailedAttempts,
                RecoveryLockedUntilUtc = @RecoveryLockedUntilUtc,
                FailedLoginAttempts = @FailedLoginAttempts,
                LoginLockedUntilUtc = @LoginLockedUntilUtc
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", user.Id);
        command.Parameters.AddWithValue("@DisplayName", user.DisplayName);
        command.Parameters.AddWithValue("@PasswordHash", user.PasswordHash);
        command.Parameters.AddWithValue("@Role", (int)user.Role);
        command.Parameters.AddWithValue("@IsActive", user.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("@RecoveryKeyHash", (object?)user.RecoveryKeyHash ?? DBNull.Value);
        command.Parameters.AddWithValue("@RecoveryFailedAttempts", user.RecoveryFailedAttempts);
        command.Parameters.AddWithValue(
            "@RecoveryLockedUntilUtc",
            user.RecoveryLockedUntilUtc.HasValue
                ? user.RecoveryLockedUntilUtc.Value.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        command.Parameters.AddWithValue("@FailedLoginAttempts", user.FailedLoginAttempts);
        command.Parameters.AddWithValue(
            "@LoginLockedUntilUtc",
            user.LoginLockedUntilUtc.HasValue
                ? user.LoginLockedUntilUtc.Value.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        var rowsAffected = command.ExecuteNonQuery();
        if (rowsAffected == 0)
            throw new InvalidOperationException($"No se encontró el usuario Id={user.Id} para actualizar.");
    }

    private static User MapUser(SqliteDataReader reader)
    {
        var userId = reader.GetInt32(0);
        var guidText = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
        if (!Guid.TryParse(guidText, out var parsedGuid) || parsedGuid == Guid.Empty)
        {
            throw new InvalidDataException(
                $"El registro de usuario Id={userId} contiene un UserGuid inválido ('{guidText}').");
        }
        var recoveryKeyHash = reader.IsDBNull(8) ? null : reader.GetString(8);
        var recoveryFailedAttempts = reader.IsDBNull(9) ? 0 : reader.GetInt32(9);
        DateTime? recoveryLockedUntilUtc = reader.IsDBNull(10)
            ? null
            : DateTime.Parse(reader.GetString(10), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var failedLoginAttempts = reader.IsDBNull(11) ? 0 : reader.GetInt32(11);
        DateTime? loginLockedUntilUtc = reader.IsDBNull(12)
            ? null
            : DateTime.Parse(reader.GetString(12), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var isOwner = reader.FieldCount > 13 && !reader.IsDBNull(13) && reader.GetInt32(13) == 1;
        var user = new User(
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            (UserRole)reader.GetInt32(5),
            reader.GetInt32(6) == 1,
            DateTime.Parse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            parsedGuid,
            recoveryKeyHash,
            recoveryFailedAttempts,
            recoveryLockedUntilUtc,
            failedLoginAttempts,
            loginLockedUntilUtc,
            isOwner);
        user.AssignId(reader.GetInt32(0));
        return user;
    }
}
