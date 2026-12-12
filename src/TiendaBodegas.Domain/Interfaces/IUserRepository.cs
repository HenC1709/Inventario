using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for managing <see cref="User"/> persistence and lookups.
/// </summary>
public interface IUserRepository : IRepository<User>
{
    /// <summary>
    /// Finds a user by login name (case-insensitive).
    /// </summary>
    User? GetByUsername(string username);

    /// <summary>
    /// Finds a user by immutable global GUID.
    /// </summary>
    User? GetByGuid(Guid userGuid);

    /// <summary>
    /// Persists changes to display data, password hash, and active state.
    /// </summary>
    void Update(User user);
}
