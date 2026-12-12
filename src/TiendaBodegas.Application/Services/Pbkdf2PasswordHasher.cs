using System.Security.Cryptography;
using TiendaBodegas.Application.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// PBKDF2-HMAC-SHA256 password hasher using a random 16-byte salt per password.
/// Stored format: <c>PBKDF2$iterations$saltBase64$hashBase64</c>.
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const string Prefix = "PBKDF2";
    private const int SaltSize = 16;
    private const int HashSize = 32;

    /// <summary>OWASP recommended minimum PBKDF2-HMAC-SHA256 iteration count.</summary>
    public const int DefaultIterations = 600_000;

    private static readonly string ConstantWorkSaltBase64 = Convert.ToBase64String(new byte[SaltSize]
    {
        0x53, 0x74, 0x6F, 0x63, 0x6B, 0x46, 0x6C, 0x6F,
        0x77, 0x44, 0x75, 0x6D, 0x6D, 0x79, 0x53, 0x31
    });

    private static readonly string ConstantWorkHashBase64 = Convert.ToBase64String(new byte[HashSize]
    {
        0xA1, 0xB2, 0xC3, 0xD4, 0xE5, 0xF6, 0x07, 0x18,
        0x29, 0x3A, 0x4B, 0x5C, 0x6D, 0x7E, 0x8F, 0x90,
        0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88,
        0x99, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0x01
    });

    private readonly int _iterations;

    /// <summary>
    /// Initializes the hasher with a configurable iteration count (defaults to OWASP 600,000).
    /// </summary>
    public Pbkdf2PasswordHasher(int iterations = DefaultIterations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        _iterations = iterations;
    }

    /// <summary>
    /// Returns a syntactically valid PBKDF2 hash string matching this hasher's iteration count
    /// so nonexistent-user checks execute identical verification work without hashing a dummy secret at runtime.
    /// </summary>
    public string CreateConstantWorkDummyHash() =>
        $"{Prefix}${_iterations}${ConstantWorkSaltBase64}${ConstantWorkHashBase64}";

    /// <inheritdoc />
    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, _iterations, HashAlgorithmName.SHA256, HashSize);
        return $"{Prefix}${_iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <inheritdoc />
    public bool Verify(string password, string storedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(storedHash))
            return false;

        var parts = storedHash.Split('$');
        if (parts.Length != 4 || parts[0] != Prefix || !int.TryParse(parts[1], out var iterations) || iterations < 1)
            return false;

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
