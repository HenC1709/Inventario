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
    /// <summary>Shipments and dispatch rectification.</summary>
    Dispatches,
    /// <summary>Internal store credit ledger and customer installments.</summary>
    StoreCredits,
    /// <summary>Per-employee GUID audit workspace.</summary>
    Audit,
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
    /// Administrators access everything; sellers access Dashboard, Inventory, Sales, and Dispatches (pending creation).
    /// </summary>
    public static bool CanAccess(UserRole role, AccessArea area) => role switch
    {
        UserRole.Administrator => true,
        UserRole.Seller => area is AccessArea.Dashboard or AccessArea.Inventory or AccessArea.Sales or AccessArea.Dispatches or AccessArea.StoreCredits,
        _ => false
    };

    /// <summary>
    /// Returns whether <paramref name="role"/> may void or cancel an open internal store credit account.
    /// </summary>
    public static bool CanCancelStoreCredit(UserRole role) => role == UserRole.Administrator;

    /// <summary>
    /// Returns whether <paramref name="role"/> may approve, stop, dispatch, or register returns for shipments.
    /// </summary>
    public static bool CanApproveDispatches(UserRole role) => role == UserRole.Administrator;

    /// <summary>
    /// Returns whether <paramref name="role"/> may create, edit, or delete catalog products and suppliers.
    /// </summary>
    public static bool CanManageCatalog(UserRole role) => role == UserRole.Administrator;

    /// <summary>
    /// Returns whether <paramref name="role"/> may view activity across all employees and run per-employee audits.
    /// </summary>
    public static bool CanViewAllEmployeeActivity(UserRole role) => role == UserRole.Administrator;

    /// <summary>
    /// Returns whether <paramref name="role"/> may export and inspect separate employee audit trails.
    /// </summary>
    public static bool CanViewEmployeeAudits(UserRole role) => role == UserRole.Administrator;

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
