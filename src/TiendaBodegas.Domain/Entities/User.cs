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

    /// <summary>Gets whether this account is the exclusive business owner authorized to govern credit lines and financing rates.</summary>
    public bool IsOwner { get; private set; }

    /// <summary>Gets a value indicating whether the user may sign in.</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>Gets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;

    /// <summary>Gets the salted PBKDF2 hash of the administrator master recovery key, or <c>null</c> when not configured.</summary>
    public string? RecoveryKeyHash { get; private set; }

    /// <summary>Gets a value indicating whether a master recovery key is configured for this account.</summary>
    public bool HasRecoveryKey => !string.IsNullOrWhiteSpace(RecoveryKeyHash);

    /// <summary>Gets the count of consecutive failed recovery attempts persisted across restarts.</summary>
    public int RecoveryFailedAttempts { get; private set; }

    /// <summary>Gets the UTC timestamp until which recovery attempts are locked, if any.</summary>
    public DateTime? RecoveryLockedUntilUtc { get; private set; }

    /// <summary>Gets the count of consecutive failed login attempts persisted across restarts.</summary>
    public int FailedLoginAttempts { get; private set; }

    /// <summary>Gets the UTC timestamp until which sign-in attempts are locked, if any.</summary>
    public DateTime? LoginLockedUntilUtc { get; private set; }

    /// <summary>
    /// Initializes a new user with normalized username, display name, persistent GUID, and optional lockout state.
    /// </summary>
    public User(
        string username,
        string displayName,
        string passwordHash,
        UserRole role,
        bool isActive = true,
        DateTime? createdAtUtc = null,
        Guid? userGuid = null,
        string? recoveryKeyHash = null,
        int recoveryFailedAttempts = 0,
        DateTime? recoveryLockedUntilUtc = null,
        int failedLoginAttempts = 0,
        DateTime? loginLockedUntilUtc = null,
        bool isOwner = false)
    {
        UserGuid = userGuid.HasValue && userGuid.Value != Guid.Empty ? userGuid.Value : Guid.NewGuid();
        Username = username.Trim();
        DisplayName = displayName.Trim();
        PasswordHash = passwordHash;
        Role = role;
        IsOwner = isOwner;
        IsActive = isActive;
        CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow;
        RecoveryKeyHash = string.IsNullOrWhiteSpace(recoveryKeyHash) ? null : recoveryKeyHash;
        RecoveryFailedAttempts = Math.Max(0, recoveryFailedAttempts);
        RecoveryLockedUntilUtc = recoveryLockedUntilUtc;
        FailedLoginAttempts = Math.Max(0, failedLoginAttempts);
        LoginLockedUntilUtc = loginLockedUntilUtc;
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
    /// Replaces the stored master recovery key hash and clears any prior recovery lockout state.
    /// </summary>
    public void SetRecoveryKeyHash(string recoveryKeyHash)
    {
        if (string.IsNullOrWhiteSpace(recoveryKeyHash))
            throw new ArgumentException("El hash de la clave maestra es obligatorio.", nameof(recoveryKeyHash));

        RecoveryKeyHash = recoveryKeyHash;
        ResetRecoveryLockout();
    }

    /// <summary>
    /// Returns whether recovery attempts are locked at <paramref name="utcNow"/>.
    /// </summary>
    public bool IsRecoveryLocked(DateTime utcNow) =>
        RecoveryLockedUntilUtc.HasValue && RecoveryLockedUntilUtc.Value > utcNow;

    /// <summary>
    /// Increments failed recovery attempts and applies a temporary lockout once <paramref name="maxAttempts"/> is reached.
    /// </summary>
    public void RecordRecoveryFailure(DateTime utcNow, int maxAttempts, TimeSpan lockoutDuration)
    {
        if (maxAttempts <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        if (RecoveryLockedUntilUtc.HasValue && RecoveryLockedUntilUtc.Value <= utcNow)
        {
            RecoveryLockedUntilUtc = null;
            RecoveryFailedAttempts = 0;
        }

        RecoveryFailedAttempts++;
        if (RecoveryFailedAttempts >= maxAttempts)
        {
            RecoveryFailedAttempts = 0;
            RecoveryLockedUntilUtc = utcNow.Add(lockoutDuration);
        }
    }

    /// <summary>
    /// Clears persisted recovery failure counters and lockout expiration.
    /// </summary>
    public void ResetRecoveryLockout()
    {
        RecoveryFailedAttempts = 0;
        RecoveryLockedUntilUtc = null;
    }

    /// <summary>
    /// Returns whether sign-in attempts are locked at <paramref name="utcNow"/>.
    /// </summary>
    public bool IsLoginLocked(DateTime utcNow) =>
        LoginLockedUntilUtc.HasValue && LoginLockedUntilUtc.Value > utcNow;

    /// <summary>
    /// Increments failed sign-in attempts and applies a temporary lockout once <paramref name="maxAttempts"/> is reached.
    /// </summary>
    public void RecordLoginFailure(DateTime utcNow, int maxAttempts, TimeSpan lockoutDuration)
    {
        if (maxAttempts <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        if (LoginLockedUntilUtc.HasValue && LoginLockedUntilUtc.Value <= utcNow)
        {
            LoginLockedUntilUtc = null;
            FailedLoginAttempts = 0;
        }

        FailedLoginAttempts++;
        if (FailedLoginAttempts >= maxAttempts)
        {
            FailedLoginAttempts = 0;
            LoginLockedUntilUtc = utcNow.Add(lockoutDuration);
        }
    }

    /// <summary>
    /// Clears persisted sign-in failure counters and lockout expiration.
    /// </summary>
    public void ResetLoginLockout()
    {
        FailedLoginAttempts = 0;
        LoginLockedUntilUtc = null;
    }

    /// <summary>
    /// Enables or disables sign-in for this user.
    /// </summary>
    public void SetActive(bool isActive) => IsActive = isActive;
}
