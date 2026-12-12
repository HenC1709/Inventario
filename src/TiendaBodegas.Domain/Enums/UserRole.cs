namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Role assigned to a system user, determining which application sections are accessible.
/// </summary>
public enum UserRole
{
    /// <summary>Full access including suppliers, reports, settings, and user management.</summary>
    Administrator = 0,

    /// <summary>Operational access to dashboard, inventory, and sales movements only.</summary>
    Seller = 1
}
