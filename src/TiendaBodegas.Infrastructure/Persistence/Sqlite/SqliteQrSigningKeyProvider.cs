using System.Globalization;
using System.Security.Cryptography;
using TiendaBodegas.Application.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

/// <summary>
/// SQLite-backed <see cref="IQrSigningKeyProvider"/> that lazily generates and persists a 256-bit
/// cryptographically random HMAC-SHA256 signing key per store inside the <c>SecurityKeys</c> table.
/// </summary>
public sealed class SqliteQrSigningKeyProvider : IQrSigningKeyProvider
{
    /// <summary>Primary key identifying the QR HMAC-SHA256 secret inside <c>SecurityKeys</c>.</summary>
    public const string QrHmacKeyName = "QrHmacSha256";

    private const int KeyLengthBytes = 32;

    private readonly SqliteDataContext _context;
    private readonly object _sync = new();
    private byte[]? _cachedKey;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteQrSigningKeyProvider"/> and invalidates its cache on database restore.
    /// </summary>
    public SqliteQrSigningKeyProvider(SqliteDataContext context, IDatabaseBackupService? backupService = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        if (backupService != null)
            backupService.DatabaseRestored += InvalidateCache;
    }

    /// <inheritdoc />
    public byte[] GetQrHmacKey()
    {
        lock (_sync)
        {
            if (_cachedKey != null)
                return (byte[])_cachedKey.Clone();

            _cachedKey = LoadOrCreateKey();
            return (byte[])_cachedKey.Clone();
        }
    }

    /// <summary>
    /// Clears the in-memory cached key so the next call reloads it from the active SQLite database.
    /// </summary>
    public void InvalidateCache()
    {
        lock (_sync)
        {
            _cachedKey = null;
        }
    }

    private byte[] LoadOrCreateKey()
    {
        _context.InitializeSchema();

        using var connection = _context.CreateOpenConnection();
        var existingHex = ReadSecretHex(connection);
        if (!string.IsNullOrWhiteSpace(existingHex))
            return Convert.FromHexString(existingHex);

        var newKey = RandomNumberGenerator.GetBytes(KeyLengthBytes);
        var newHex = Convert.ToHexString(newKey);

        using (var insertCommand = connection.CreateCommand())
        {
            insertCommand.CommandText = """
                INSERT OR IGNORE INTO SecurityKeys (Name, SecretHex, CreatedAtUtc)
                VALUES (@Name, @SecretHex, @CreatedAtUtc);
                """;
            insertCommand.Parameters.AddWithValue("@Name", QrHmacKeyName);
            insertCommand.Parameters.AddWithValue("@SecretHex", newHex);
            insertCommand.Parameters.AddWithValue("@CreatedAtUtc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            insertCommand.ExecuteNonQuery();
        }

        // Re-read after INSERT OR IGNORE so concurrent initializations converge on the persisted key.
        var persistedHex = ReadSecretHex(connection);
        return string.IsNullOrWhiteSpace(persistedHex)
            ? newKey
            : Convert.FromHexString(persistedHex);
    }

    private static string? ReadSecretHex(Microsoft.Data.Sqlite.SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SecretHex
            FROM SecurityKeys
            WHERE Name = @Name;
            """;
        command.Parameters.AddWithValue("@Name", QrHmacKeyName);

        var value = command.ExecuteScalar() as string;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
