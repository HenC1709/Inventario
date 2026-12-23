using System.Collections.ObjectModel;
using System.IO;
using System.Text;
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecoveryKeyStatusLabel))]
    [NotifyPropertyChangedFor(nameof(RotateRecoveryKeyButtonText))]
    private bool _hasAdminRecoveryKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGeneratedRecoveryKey))]
    private string _generatedRecoveryKey = string.Empty;

    /// <summary>
    /// Gets the users displayed in the management list.
    /// </summary>
    public ObservableCollection<UserItem> Users { get; } = new();

    /// <summary>
    /// Gets the fixed role label assigned to new accounts created by the employer.
    /// </summary>
    public string AssignedRoleLabel => "Rol asignado: Empleado (GUID único · inventario compartido y auditoría propia)";

    /// <summary>
    /// Gets whether a freshly rotated master recovery key is visible for one-time custody.
    /// </summary>
    public bool HasGeneratedRecoveryKey => !string.IsNullOrWhiteSpace(GeneratedRecoveryKey);

    /// <summary>
    /// Gets the readable status badge text for the employer master recovery key.
    /// </summary>
    public string RecoveryKeyStatusLabel => HasAdminRecoveryKey ? "Configurada" : "Pendiente de generar";

    /// <summary>
    /// Gets the specific CTA text for generating or rotating the employer master recovery key.
    /// </summary>
    public string RotateRecoveryKeyButtonText => HasAdminRecoveryKey
        ? "Rotar clave maestra"
        : "Generar clave maestra";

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
    /// Clears passwords, recovery keys, user lists, and status messages when a session ends or switches user.
    /// </summary>
    public void ResetSessionState()
    {
        NewUsername = string.Empty;
        NewDisplayName = string.Empty;
        NewPassword = string.Empty;
        ResetPasswordText = string.Empty;
        GeneratedRecoveryKey = string.Empty;
        HasAdminRecoveryKey = false;
        Users.Clear();
        StatusMessage = string.Empty;
        IsErrorMessage = false;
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

            HasAdminRecoveryKey = _userService.HasAdminRecoveryKey();
        }
        catch (InvalidOperationException)
        {
            HasAdminRecoveryKey = false;
            GeneratedRecoveryKey = string.Empty;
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

        try
        {
            _dialogService?.CopyTextToClipboard(item.FullGuidText);
            IsErrorMessage = false;
            StatusMessage = $"GUID de «{item.DisplayName}» copiado ({item.ShortGuid}).";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            IsErrorMessage = true;
            StatusMessage = ex.Message;
        }
    }

    /// <summary>
    /// Generates or rotates the administrator's master recovery key after explicit confirmation when one already exists.
    /// </summary>
    [RelayCommand]
    public void RotateRecoveryKey()
    {
        if (HasAdminRecoveryKey
            && _dialogService != null
            && !_dialogService.Confirm(
                "Al generar una nueva clave maestra, la clave anterior dejará de funcionar de inmediato. ¿Desea continuar?",
                "Rotar clave maestra de recuperación"))
        {
            return;
        }

        Execute(() =>
        {
            GeneratedRecoveryKey = _userService.RotateAdminRecoveryKey();
            return "Nueva clave maestra generada. Cópiela o guárdela fuera de este equipo; solo se muestra una vez.";
        });
    }

    /// <summary>
    /// Copies the freshly generated master recovery key to the clipboard.
    /// </summary>
    [RelayCommand]
    public void CopyGeneratedRecoveryKey()
    {
        if (string.IsNullOrWhiteSpace(GeneratedRecoveryKey))
            return;

        try
        {
            _dialogService?.CopyTextToClipboard(GeneratedRecoveryKey);
            IsErrorMessage = false;
            StatusMessage = "Clave maestra copiada al portapapeles.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            IsErrorMessage = true;
            StatusMessage = ex.Message;
        }
    }

    /// <summary>
    /// Exports the freshly generated master recovery key to a file explicitly selected by the administrator.
    /// </summary>
    [RelayCommand]
    public void SaveGeneratedRecoveryKey()
    {
        if (string.IsNullOrWhiteSpace(GeneratedRecoveryKey))
            return;

        var destination = _dialogService?.ShowSaveFileDialog(
            "StockFlow-ClaveMaestra.txt",
            "Archivo de texto (*.txt)|*.txt");
        if (string.IsNullOrWhiteSpace(destination))
            return;

        try
        {
            var username = _authService.CurrentUser?.Username ?? "administrador";
            var content = LoginViewModel.BuildRecoveryKeyExportContent(username, GeneratedRecoveryKey);
            File.WriteAllText(destination, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            IsErrorMessage = false;
            StatusMessage = "Copia de la clave maestra guardada en la ubicación seleccionada.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            IsErrorMessage = true;
            StatusMessage = $"No se pudo guardar el archivo: {ex.Message}";
        }
    }

    /// <summary>
    /// Hides and clears the freshly generated master recovery key from memory.
    /// </summary>
    [RelayCommand]
    public void DismissGeneratedRecoveryKey()
    {
        GeneratedRecoveryKey = string.Empty;
        IsErrorMessage = false;
        StatusMessage = "Clave maestra ocultada de la pantalla.";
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
        new(user.Id, user.Username, user.DisplayName, RolePermissions.GetDisplayLabel(user), user.IsActive, user.Id == currentId, user.UserGuid);
}
