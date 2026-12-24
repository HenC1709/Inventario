using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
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
    /// Returns whether <paramref name="role"/> may confirm effective monetary collection for a dispatch.
    /// </summary>
    public static bool CanCollectDispatchPayment(UserRole role) => CanAccess(role, AccessArea.Dispatches);

    /// <summary>
    /// Returns whether <paramref name="role"/> may authorize and register an effective monetary refund for a stopped or returned dispatch.
    /// </summary>
    public static bool CanRefundDispatchPayment(UserRole role) => CanApproveDispatches(role);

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
    /// Returns whether <paramref name="role"/> may modify store business settings, currency, shipping rates, or POS payment settings.
    /// </summary>
    public static bool CanManageSettings(UserRole role) => role == UserRole.Administrator;

    /// <summary>
    /// Returns whether <paramref name="role"/> may create or restore SQLite database backups.
    /// </summary>
    public static bool CanManageBackups(UserRole role) => role == UserRole.Administrator;

    /// <summary>
    /// Returns whether <paramref name="role"/> may generate valuation and low-rotation management reports.
    /// </summary>
    public static bool CanViewReports(UserRole role) => role == UserRole.Administrator;

    /// <summary>
    /// Returns whether <paramref name="role"/> may view and manage the supplier directory.
    /// </summary>
    public static bool CanAccessSuppliers(UserRole role) => role == UserRole.Administrator;

    /// <summary>
    /// Evaluates a role permission check fail-closed whenever <paramref name="authService"/> is configured
    /// with at least one persisted user account (blocking unauthenticated pre-login or post-logout access).
    /// </summary>
    public static bool IsAuthorized(IAuthService? authService, Func<UserRole, bool> permissionCheck)
    {
        if (authService == null)
            return true;

        if (authService.CurrentUser is { } user)
            return permissionCheck(user.Role);

        return !authService.HasAnyUser();
    }

    /// <summary>
    /// Returns whether an authenticated session is active, or authentication has not yet been initialized with any users.
    /// </summary>
    public static bool IsAuthenticatedOrUnconfigured(IAuthService? authService)
    {
        if (authService == null)
            return true;

        return authService.CurrentUser != null || !authService.HasAnyUser();
    }

    /// <summary>
    /// Enforces a fail-closed role permission check, throwing <see cref="InvalidOperationException"/>
    /// when unauthorized or when no session is active on an initialized store.
    /// </summary>
    public static void EnsureAuthorized(
        IAuthService? authService,
        Func<UserRole, bool> permissionCheck,
        string actionDescription)
    {
        if (authService == null)
            return;

        if (authService.CurrentUser is { } user)
        {
            if (!permissionCheck(user.Role))
                throw new InvalidOperationException($"Solo el empleador (administrador) tiene permiso para {actionDescription}.");
            return;
        }

        if (authService.HasAnyUser())
            throw new InvalidOperationException($"Debe iniciar sesión como empleador (administrador) para {actionDescription}.");
    }

    /// <summary>
    /// Enforces that a user is signed in whenever the store has configured user accounts.
    /// </summary>
    public static void EnsureAuthenticated(IAuthService? authService, string actionDescription)
    {
        if (authService != null && authService.CurrentUser == null && authService.HasAnyUser())
            throw new InvalidOperationException($"Debe iniciar sesión para {actionDescription}.");
    }

    /// <summary>
    /// Returns whether <paramref name="user"/> is the active business owner with exclusive credit governance authority.
    /// Does not grant owner privileges merely for holding <see cref="UserRole.Administrator"/>.
    /// </summary>
    public static bool IsOwner(User? user) => user is { IsOwner: true, IsActive: true };

    /// <summary>Returns whether <paramref name="user"/> may approve, reject, suspend, reactivate, or change customer credit limits.</summary>
    public static bool CanAuthorizeCreditLines(User? user) => IsOwner(user);

    /// <summary>Returns whether <paramref name="user"/> may modify store credit financing percentages and legal rate caps.</summary>
    public static bool CanConfigureCreditFinancing(User? user) => IsOwner(user);

    /// <summary>Returns whether <paramref name="user"/> may view global store-wide credit portfolio financial totals.</summary>
    public static bool CanViewGlobalCreditFinancials(User? user) => IsOwner(user);

    /// <summary>Returns whether the active session may view global store-wide credit portfolio financial totals, fail-closed.</summary>
    public static bool CanViewGlobalCreditFinancials(IAuthService? authService) => IsOwnerAuthorized(authService);

    /// <summary>Returns whether the active session holds exclusive owner permissions, fail-closed once users exist.</summary>
    public static bool IsOwnerAuthorized(IAuthService? authService)
    {
        if (authService == null)
            return true;

        if (authService.CurrentUser is { } user)
            return IsOwner(user);

        return !authService.HasAnyUser();
    }

    /// <summary>
    /// Enforces exclusive business-owner authorization fail-closed.
    /// Rejects sellers, non-owner administrators, inactive accounts, and unauthenticated callers.
    /// </summary>
    public static void EnsureOwner(IAuthService? authService, string actionDescription)
    {
        if (authService == null)
            return;

        if (authService.CurrentUser is { } user)
        {
            if (!IsOwner(user))
                throw new InvalidOperationException($"Solo el propietario titular del negocio tiene permiso para {actionDescription}.");
            return;
        }

        if (authService.HasAnyUser())
            throw new InvalidOperationException($"Debe iniciar sesión como propietario titular del negocio para {actionDescription}.");
    }

    /// <summary>
    /// Returns the Spanish display label for a role.
    /// </summary>
    public static string GetLabel(UserRole role) => role switch
    {
        UserRole.Administrator => "Administrador",
        UserRole.Seller => "Empleado",
        _ => role.ToString()
    };

    /// <summary>
    /// Returns the Spanish display label for a specific user, distinguishing the active business owner
    /// (<c>Propietario titular</c>) from a delegated non-owner administrator (<c>Administrador</c>) and employees.
    /// </summary>
    public static string GetDisplayLabel(User? user)
    {
        if (user == null)
            return string.Empty;

        if (IsOwner(user))
            return "Propietario titular";

        return GetLabel(user.Role);
    }
}
