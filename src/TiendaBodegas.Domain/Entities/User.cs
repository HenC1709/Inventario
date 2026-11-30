using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Represents a local application user with a hashed password and an assigned <see cref="UserRole"/>.
/// </summary>
public class User
{
    /// <summary>Gets the unique identifier assigned on persistence.</summary>
    public int Id { get; private set; }

    /// <summary>Gets the globally unique immutable identifier used across sales, inventory, and external audits.</summary>
    public Guid UserGuid { get; private set; } = Guid.NewGuid();

    /// <summary>Gets an 8-character uppercase code derived from <see cref="UserGuid"/> for compact UI and receipt labels.</summary>
    public string ShortGuid => UserGuid.ToString("N")[..8].ToUpperInvariant();

    /// <summary>Gets the unique login name (case-insensitive).</summary>
    public string Username { get; private set; } = string.Empty;

    /// <summary>Gets the human-readable name displayed in the UI.</summary>
    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Gets the salted PBKDF2 password hash; never the plain-text password.</summary>
    public string PasswordHash { get; private set; } = string.Empty;

    /// <summary>Gets the role granting section-level permissions.</summary>
    public UserRole Role { get; private set; } = UserRole.Seller;

    /// <summary>Gets a value indicating whether the user may sign in.</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>Gets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;

    /// <summary>
    /// Initializes a new user with normalized username, display name, and persistent GUID.
    /// </summary>
    public User(
        string username,
        string displayName,
        string passwordHash,
        UserRole role,
        bool isActive = true,
        DateTime? createdAtUtc = null,
        Guid? userGuid = null)
    {
        UserGuid = userGuid.HasValue && userGuid.Value != Guid.Empty ? userGuid.Value : Guid.NewGuid();
        Username = username.Trim();
        DisplayName = displayName.Trim();
        PasswordHash = passwordHash;
        Role = role;
        IsActive = isActive;
        CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow;
    }

    /// <summary>
    /// Assigns the persistence identifier once.
    /// </summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }

    /// <summary>
    /// Replaces the stored password hash.
    /// </summary>
    public void SetPasswordHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new ArgumentException("El hash de contraseña es obligatorio.", nameof(passwordHash));

        PasswordHash = passwordHash;
    }

    /// <summary>
    /// Enables or disables sign-in for this user.
    /// </summary>
    public void SetActive(bool isActive) => IsActive = isActive;
}
