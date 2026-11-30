using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Row representing a user in the management list, including their immutable audit GUID.
/// </summary>
public sealed record UserItem(
    int Id,
    string Username,
    string DisplayName,
    string RoleLabel,
    bool IsActive,
    bool IsCurrent,
    Guid UserGuid = default)
{
    /// <summary>Gets the canonical full GUID string used across sales, inventory, and external audits.</summary>
    public string FullGuidText => UserGuid == Guid.Empty ? string.Empty : UserGuid.ToString("D");

    /// <summary>Gets the compact 8-character uppercase GUID badge label.</summary>
    public string ShortGuid => UserGuid == Guid.Empty ? "-" : UserGuid.ToString("N")[..8].ToUpperInvariant();

    /// <summary>Gets the account status caption.</summary>
    public string StatusLabel => IsActive ? "Activo" : "Desactivado";

    /// <summary>Gets the caption of the activate/deactivate action.</summary>
    public string ToggleLabel => IsActive ? "Desactivar" : "Activar";

    /// <summary>Gets a value indicating whether row actions are allowed (the current user cannot be toggled).</summary>
    public bool CanToggle => !IsCurrent;
}

/// <summary>
/// ViewModel for administrator-only employee management: listing, creating employee accounts, enabling/disabling,
/// copying immutable employee GUIDs, and resetting passwords.
/// </summary>
public partial class UserManagementViewModel : ObservableObject
{
    private readonly IUserService _userService;
    private readonly IAuthService _authService;
    private readonly IDialogService? _dialogService;

    [ObservableProperty]
    private string _newUsername = string.Empty;

    [ObservableProperty]
    private string _newDisplayName = string.Empty;

    [ObservableProperty]
    private string _newPassword = string.Empty;

    [ObservableProperty]
    private string _resetPasswordText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    /// <summary>
    /// Gets the users displayed in the management list.
    /// </summary>
    public ObservableCollection<UserItem> Users { get; } = new();

    /// <summary>
    /// Gets the fixed role label assigned to new accounts created by the employer.
    /// </summary>
    public string AssignedRoleLabel => "Rol asignado: Empleado (GUID único · inventario compartido y auditoría propia)";

    /// <summary>
    /// Initializes a new instance of <see cref="UserManagementViewModel"/>.
    /// </summary>
    public UserManagementViewModel(
        IUserService userService,
        IAuthService authService,
        IDialogService? dialogService = null)
    {
        _userService = userService;
        _authService = authService;
        _dialogService = dialogService;
    }

    /// <summary>
    /// Reloads the user list; leaves it empty when the active session lacks administrator rights.
    /// </summary>
    public void LoadData()
    {
        Users.Clear();
        try
        {
            var currentId = _authService.CurrentUser?.Id;
            foreach (var user in _userService.GetUsers())
            {
                Users.Add(ToItem(user, currentId));
            }
        }
        catch (InvalidOperationException)
        {
            // No administrator session: nothing to show.
        }
    }

    /// <summary>
    /// Creates a new employee account from the form fields and refreshes the list.
    /// </summary>
    [RelayCommand]
    public void CreateUser()
    {
        Execute(() =>
        {
            _userService.CreateUser(NewUsername, NewDisplayName, NewPassword, UserRole.Seller);
            NewUsername = string.Empty;
            NewDisplayName = string.Empty;
            NewPassword = string.Empty;
            return "Empleado registrado correctamente.";
        });
    }

    /// <summary>
    /// Activates or deactivates the supplied employee account.
    /// </summary>
    [RelayCommand]
    public void ToggleActive(UserItem? item)
    {
        if (item is null)
            return;

        Execute(() =>
        {
            _userService.SetActive(item.Id, !item.IsActive);
            return item.IsActive ? "Cuenta de empleado desactivada." : "Cuenta de empleado activada.";
        });
    }

    /// <summary>
    /// Replaces the supplied user's password using <see cref="ResetPasswordText"/>.
    /// </summary>
    [RelayCommand]
    public void ResetPassword(UserItem? item)
    {
        if (item is null)
            return;

        Execute(() =>
        {
            _userService.ResetPassword(item.Id, ResetPasswordText);
            ResetPasswordText = string.Empty;
            return $"Contraseña de «{item.Username}» restablecida.";
        });
    }

    /// <summary>
    /// Copies the selected user's canonical GUID to the clipboard for external auditing or station tracking.
    /// </summary>
    [RelayCommand]
    public void CopyUserGuid(UserItem? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.FullGuidText))
            return;

        _dialogService?.CopyTextToClipboard(item.FullGuidText);
        IsErrorMessage = false;
        StatusMessage = $"GUID de «{item.DisplayName}» copiado ({item.ShortGuid}).";
    }

    private void Execute(Func<string> action)
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;

        try
        {
            var message = action();
            LoadData();
            StatusMessage = message;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            IsErrorMessage = true;
            StatusMessage = ex.Message;
        }
    }

    private static UserItem ToItem(User user, int? currentId) =>
        new(user.Id, user.Username, user.DisplayName, RolePermissions.GetLabel(user.Role), user.IsActive, user.Id == currentId, user.UserGuid);
}
