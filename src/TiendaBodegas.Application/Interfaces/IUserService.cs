using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service for administrator-only user management.
/// </summary>
public interface IUserService
{
    /// <summary>
    /// Lists all users ordered by username.
    /// </summary>
    IReadOnlyList<User> GetUsers();

    /// <summary>
    /// Creates a new user after validating username uniqueness and password strength.
    /// </summary>
    User CreateUser(string username, string displayName, string password, UserRole role = UserRole.Seller);

    /// <summary>
    /// Activates or deactivates a user, preventing self-deactivation and removal of the last active administrator.
    /// </summary>
    void SetActive(int userId, bool isActive);

    /// <summary>
    /// Replaces a user's password after validating strength.
    /// </summary>
    void ResetPassword(int userId, string newPassword);

    /// <summary>
    /// Returns whether the employer administrator currently has a master recovery key configured.
    /// </summary>
    bool HasAdminRecoveryKey();

    /// <summary>
    /// Generates and persists a fresh high-entropy master recovery key for the authenticated administrator,
    /// invalidating any prior key, and returns the plain-text key once.
    /// </summary>
    string RotateAdminRecoveryKey();
}
