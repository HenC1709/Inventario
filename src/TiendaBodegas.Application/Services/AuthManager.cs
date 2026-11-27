using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Authentication and user-management service enforcing credential rules, single-employer role checks,
/// local recovery codes, and session state.
/// </summary>
public sealed partial class AuthManager : IAuthService, IUserService
{
    private const int MinPasswordLength = 6;
    private const int MaxRecoveryAttempts = 5;
    private static readonly TimeSpan RecoveryCodeLifetime = TimeSpan.FromMinutes(5);
    private const string InvalidCredentialsMessage = "Usuario o contraseña incorrectos.";

    private readonly IUserRepository _users;
    private readonly IPasswordHasher _hasher;
    private readonly string _dataDirectory;
    private readonly Func<DateTime> _utcNow;

    private string? _recoveryCodeHash;
    private DateTime _recoveryExpiresAtUtc;
    private int _recoveryAttempts;

    /// <inheritdoc />
    public event Action<User?>? CurrentUserChanged;

    /// <inheritdoc />
    public User? CurrentUser { get; private set; }

    /// <summary>
    /// Initializes the service with its repository, password hasher, local data directory, and optional clock.
    /// </summary>
    public AuthManager(
        IUserRepository users,
        IPasswordHasher hasher,
        string? dataDirectory = null,
        Func<DateTime>? utcNow = null)
    {
        _users = users;
        _hasher = hasher;
        _dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? Path.Combine(Path.GetTempPath(), "StockFlow")
            : dataDirectory;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <inheritdoc />
    public bool HasAnyUser() => _users.GetAll().Any();

    /// <inheritdoc />
    public User RegisterInitialAdministrator(string username, string displayName, string password)
    {
        if (HasAnyUser())
            throw new InvalidOperationException("Ya existe una cuenta registrada. Inicie sesión para continuar.");

        var user = BuildUser(username, displayName, password, UserRole.Administrator);
        _users.Add(user);
        SetCurrent(user);
        return user;
    }

    /// <inheritdoc />
    public User Login(string username, string password)
    {
        var user = string.IsNullOrWhiteSpace(username) ? null : _users.GetByUsername(username.Trim());

        // Always verify against a hash to keep timing similar for unknown users.
        var hash = user?.PasswordHash ?? _hasher.Hash("dummy-password");
        var valid = _hasher.Verify(password ?? string.Empty, hash);

        if (user is null || !valid)
            throw new InvalidOperationException(InvalidCredentialsMessage);

        if (!user.IsActive)
            throw new InvalidOperationException("La cuenta está desactivada. Contacte a un administrador.");

        SetCurrent(user);
        return user;
    }

    /// <inheritdoc />
    public void Logout() => SetCurrent(null);

    /// <inheritdoc />
    public string? GetRememberedUsername()
    {
        var path = GetRememberedUserPath();
        if (!File.Exists(path))
            return null;

        var content = File.ReadAllText(path, Encoding.UTF8).Trim();
        return string.IsNullOrWhiteSpace(content) ? null : content;
    }

    /// <inheritdoc />
    public void SetRememberedUsername(string? username)
    {
        var path = GetRememberedUserPath();
        if (string.IsNullOrWhiteSpace(username))
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }

        Directory.CreateDirectory(_dataDirectory);
        File.WriteAllText(path, username.Trim(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <inheritdoc />
    public string RequestAdminRecoveryCode(string username)
    {
        var admin = FindSoleAdministrator();
        ValidateAdminRecoveryTarget(admin, username);

        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString(CultureInfo.InvariantCulture);
        _recoveryCodeHash = _hasher.Hash(code);
        _recoveryExpiresAtUtc = _utcNow().Add(RecoveryCodeLifetime);
        _recoveryAttempts = 0;

        Directory.CreateDirectory(_dataDirectory);
        var path = GetRecoveryCodePath();
        var expiresLocal = _recoveryExpiresAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        var content = $"""
            StockFlow — Código Temporal de Recuperación
            ===========================================
            Usuario empleador : {admin.Username}
            Código temporal   : {code}
            Válido hasta      : {expiresLocal} (5 minutos)

            Ingrese este código en la ventana de recuperación de StockFlow.
            Este archivo se eliminará automáticamente al completar el restablecimiento.
            """;

        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <inheritdoc />
    public void ResetAdminPasswordWithCode(string username, string recoveryCode, string newPassword)
    {
        var admin = FindSoleAdministrator();
        ValidateAdminRecoveryTarget(admin, username);

        if (string.IsNullOrWhiteSpace(_recoveryCodeHash) || _utcNow() > _recoveryExpiresAtUtc)
        {
            ClearRecoveryState();
            throw new InvalidOperationException("El código temporal ha expirado o no fue generado. Solicite uno nuevo.");
        }

        _recoveryAttempts++;
        if (_recoveryAttempts > MaxRecoveryAttempts)
        {
            ClearRecoveryState();
            throw new InvalidOperationException("Se superó el número máximo de intentos. Genere un nuevo código temporal.");
        }

        if (string.IsNullOrWhiteSpace(recoveryCode) || !_hasher.Verify(recoveryCode.Trim(), _recoveryCodeHash))
            throw new InvalidOperationException("El código temporal ingresado es incorrecto.");

        ValidatePassword(newPassword);

        admin.SetPasswordHash(_hasher.Hash(newPassword));
        admin.SetActive(true);
        _users.Update(admin);
        ClearRecoveryState();
    }

    /// <inheritdoc />
    public IReadOnlyList<User> GetUsers()
    {
        RequireAdministrator();
        return _users.GetAll().OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <inheritdoc />
    public User CreateUser(string username, string displayName, string password, UserRole role = UserRole.Seller)
    {
        RequireAdministrator();

        if (role == UserRole.Administrator)
            throw new InvalidOperationException("El rol de administrador es exclusivo del empleador titular creado en la configuración inicial.");

        var user = BuildUser(username, displayName, password, role);
        _users.Add(user);
        return user;
    }

    /// <inheritdoc />
    public void SetActive(int userId, bool isActive)
    {
        RequireAdministrator();
        var user = _users.GetById(userId) ?? throw new InvalidOperationException("El usuario no existe.");

        if (!isActive)
        {
            if (CurrentUser?.Id == user.Id)
                throw new InvalidOperationException("No puede desactivar su propia cuenta.");

            if (user.Role == UserRole.Administrator
                && user.IsActive
                && _users.GetAll().Count(u => u.Role == UserRole.Administrator && u.IsActive) <= 1)
            {
                throw new InvalidOperationException("Debe existir al menos un administrador activo.");
            }
        }

        user.SetActive(isActive);
        _users.Update(user);
    }

    /// <inheritdoc />
    public void ResetPassword(int userId, string newPassword)
    {
        RequireAdministrator();
        ValidatePassword(newPassword);
        var user = _users.GetById(userId) ?? throw new InvalidOperationException("El usuario no existe.");
        user.SetPasswordHash(_hasher.Hash(newPassword));
        _users.Update(user);
    }

    private User FindSoleAdministrator()
    {
        return _users.GetAll().FirstOrDefault(u => u.Role == UserRole.Administrator)
            ?? throw new InvalidOperationException("No existe una cuenta de empleador (administrador) registrada.");
    }

    private void ValidateAdminRecoveryTarget(User admin, string username)
    {
        if (string.IsNullOrWhiteSpace(username))
            throw new InvalidOperationException("Ingrese el nombre de usuario del empleador (administrador) para generar el código temporal.");

        var trimmed = username.Trim();
        var existing = _users.GetByUsername(trimmed);
        if (existing != null && existing.Role != UserRole.Administrator)
            throw new InvalidOperationException("La recuperación por código local es exclusiva del empleador (administrador). Solicite el restablecimiento de su clave al administrador.");

        if (!string.Equals(trimmed, admin.Username, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Ingrese el nombre de usuario del empleador (administrador) para generar el código temporal.");
    }

    private void ClearRecoveryState()
    {
        _recoveryCodeHash = null;
        _recoveryExpiresAtUtc = default;
        _recoveryAttempts = 0;

        var path = GetRecoveryCodePath();
        if (File.Exists(path))
            File.Delete(path);
    }

    private string GetRememberedUserPath() => Path.Combine(_dataDirectory, "last-user.txt");

    private string GetRecoveryCodePath() => Path.Combine(_dataDirectory, "recovery-code.txt");

    private User BuildUser(string username, string displayName, string password, UserRole role)
    {
        if (string.IsNullOrWhiteSpace(username) || !UsernamePattern().IsMatch(username.Trim()))
            throw new InvalidOperationException("El usuario debe tener entre 3 y 30 caracteres (letras, números, punto, guion o guion bajo).");

        if (string.IsNullOrWhiteSpace(displayName))
            throw new InvalidOperationException("El nombre a mostrar es obligatorio.");

        ValidatePassword(password);

        if (_users.GetByUsername(username.Trim()) != null)
            throw new InvalidOperationException("Ya existe un usuario con ese nombre.");

        return new User(username, displayName, _hasher.Hash(password), role);
    }

    private static void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            throw new InvalidOperationException($"La contraseña debe tener al menos {MinPasswordLength} caracteres.");
    }

    private void RequireAdministrator()
    {
        if (CurrentUser is not { Role: UserRole.Administrator })
            throw new InvalidOperationException("Solo un administrador puede gestionar usuarios.");
    }

    private void SetCurrent(User? user)
    {
        CurrentUser = user;
        CurrentUserChanged?.Invoke(user);
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{3,30}$")]
    private static partial Regex UsernamePattern();
}
