using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service handling first-run administrator setup, sign-in, sign-out, and the active session user.
/// </summary>
public interface IAuthService
{
    /// <summary>
    /// Raised whenever the signed-in user changes (sign-in or sign-out).
    /// </summary>
    event Action<User?>? CurrentUserChanged;

    /// <summary>
    /// Gets the currently signed-in user, or <c>null</c> when no session is active.
    /// </summary>
    User? CurrentUser { get; }

    /// <summary>
    /// Returns whether at least one user exists; when false the first-run setup must be shown.
    /// </summary>
    bool HasAnyUser();

    /// <summary>
    /// Creates the first administrator account and starts its session.
    /// </summary>
    User RegisterInitialAdministrator(string username, string displayName, string password);

    /// <summary>
    /// Validates credentials and starts a session; throws <see cref="InvalidOperationException"/> with a Spanish message on failure.
    /// </summary>
    User Login(string username, string password);

    /// <summary>
    /// Ends the current session.
    /// </summary>
    void Logout();

    /// <summary>
    /// Revalidates the active session against the current user store (for example, after restoring a database backup).
    /// Refreshes <see cref="CurrentUser"/> when still active, or signs out and returns <c>false</c> when missing or inactive.
    /// </summary>
    bool RevalidateCurrentSession() => CurrentUser != null;

    /// <summary>
    /// Returns the last remembered login username stored on this device, if any.
    /// </summary>
    string? GetRememberedUsername();

    /// <summary>
    /// Saves or clears the remembered login username on this device.
    /// </summary>
    void SetRememberedUsername(string? username);

    /// <summary>
    /// Returns and clears the one-time master recovery key generated during initial administrator setup.
    /// </summary>
    string? ConsumePendingRecoveryKey();

    /// <summary>
    /// Verifies the employer's master recovery key without enumerating accounts, replaces the password,
    /// rotates the recovery key, and returns the newly generated one-time recovery key.
    /// </summary>
    string ResetAdminPasswordWithRecoveryKey(string username, string recoveryKey, string newPassword);
}
