namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Abstraction for one-way password hashing and verification.
/// </summary>
public interface IPasswordHasher
{
    /// <summary>
    /// Produces a salted, self-describing hash of <paramref name="password"/>.
    /// </summary>
    string Hash(string password);

    /// <summary>
    /// Verifies <paramref name="password"/> against a hash produced by <see cref="Hash"/> in constant time.
    /// </summary>
    bool Verify(string password, string storedHash);
}
