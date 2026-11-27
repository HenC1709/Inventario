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
    /// Returns the last remembered login username stored on this device, if any.
    /// </summary>
    string? GetRememberedUsername();

    /// <summary>
    /// Saves or clears the remembered login username on this device.
    /// </summary>
    void SetRememberedUsername(string? username);

    /// <summary>
    /// Generates a 6-digit temporary recovery code (valid for 5 minutes) for the sole employer administrator,
    /// writes it to <c>recovery-code.txt</c> in the local data directory, and returns the file path.
    /// </summary>
    string RequestAdminRecoveryCode(string username);

    /// <summary>
    /// Verifies the temporary recovery code for the employer administrator and replaces their password.
    /// </summary>
    void ResetAdminPasswordWithCode(string username, string recoveryCode, string newPassword);
}
