using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Functional areas of the application that can be restricted by role.
/// </summary>
public enum AccessArea
{
    /// <summary>Dashboard widgets.</summary>
    Dashboard,
    /// <summary>Inventory catalog.</summary>
    Inventory,
    /// <summary>Suppliers directory.</summary>
    Suppliers,
    /// <summary>Sales and stock movements.</summary>
    Sales,
    /// <summary>Reports and exports.</summary>
    Reports,
    /// <summary>System settings, backups, and user management.</summary>
    Settings
}

/// <summary>
/// Central role-to-area permission matrix.
/// </summary>
public static class RolePermissions
{
    /// <summary>
    /// Returns whether <paramref name="role"/> may open <paramref name="area"/>.
    /// Administrators access everything; sellers only Dashboard, Inventory, and Sales.
    /// </summary>
    public static bool CanAccess(UserRole role, AccessArea area) => role switch
    {
        UserRole.Administrator => true,
        UserRole.Seller => area is AccessArea.Dashboard or AccessArea.Inventory or AccessArea.Sales,
        _ => false
    };

    /// <summary>
    /// Returns the Spanish display label for a role.
    /// </summary>
    public static string GetLabel(UserRole role) => role switch
    {
        UserRole.Administrator => "Administrador",
        UserRole.Seller => "Empleado",
        _ => role.ToString()
    };
}
