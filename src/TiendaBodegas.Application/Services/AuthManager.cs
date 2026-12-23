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
/// high-entropy master recovery keys, and session state.
/// </summary>
public sealed partial class AuthManager : IAuthService, IUserService
{
    /// <summary>Minimum required password length for local user accounts.</summary>
    public const int MinPasswordLength = 8;

    private const int MaxLoginAttempts = 5;
    private const int MaxRecoveryAttempts = 5;
    private const int RecoveryKeyGroupCount = 7;
    private const int RecoveryKeyGroupLength = 4;
    private const string RecoveryKeyAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private static readonly TimeSpan LoginLockoutDuration = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RecoveryLockoutDuration = TimeSpan.FromMinutes(15);
    private const string InvalidCredentialsMessage = "Usuario o contraseña incorrectos.";
    private const string InvalidRecoveryMessage =
        "No fue posible verificar los datos de recuperación. Verifique el usuario titular y la clave maestra.";

    private readonly IUserRepository _users;
    private readonly IPasswordHasher _hasher;
    private readonly IUnitOfWork? _unitOfWork;
    private readonly string _dataDirectory;
    private readonly Func<DateTime> _utcNow;
    private readonly string _dummyHash;

    private string? _pendingInitialRecoveryKey;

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
        Func<DateTime>? utcNow = null,
        IUnitOfWork? unitOfWork = null)
    {
        _users = users;
        _hasher = hasher;
        _unitOfWork = unitOfWork;
        _dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? Path.Combine(Path.GetTempPath(), "StockFlow")
            : dataDirectory;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _dummyHash = _hasher is Pbkdf2PasswordHasher pbkdf2
            ? pbkdf2.CreateConstantWorkDummyHash()
            : _hasher.Hash("stockflow-constant-work-sentinel");

        CleanupLegacyRecoveryFile();
    }

    /// <inheritdoc />
    public bool HasAnyUser() => _users.GetAll().Any();

    /// <inheritdoc />
    public User RegisterInitialAdministrator(string username, string displayName, string password)
    {
        var user = BuildUser(username, displayName, password, UserRole.Administrator, isOwner: true);
        var recoveryKey = GenerateMasterRecoveryKey();
        user.SetRecoveryKeyHash(_hasher.Hash(NormalizeRecoveryKey(recoveryKey)));

        void PersistInitialAdmin()
        {
            if (HasAnyUser())
                throw new InvalidOperationException("Ya existe una cuenta registrada. Inicie sesión para continuar.");

            _users.Add(user);
        }

        if (_unitOfWork != null)
            _unitOfWork.ExecuteInTransaction(PersistInitialAdmin);
        else
            PersistInitialAdmin();

        _pendingInitialRecoveryKey = recoveryKey;
        SetCurrent(user);
        return user;
    }

    /// <inheritdoc />
    public string? ConsumePendingRecoveryKey()
    {
        var key = _pendingInitialRecoveryKey;
        _pendingInitialRecoveryKey = null;
        return key;
    }

    /// <inheritdoc />
    public User Login(string username, string password)
    {
        var now = _utcNow();
        var user = string.IsNullOrWhiteSpace(username) ? null : _users.GetByUsername(username.Trim());

        if (user != null && user.IsLoginLocked(now))
        {
            _ = _hasher.Verify(password ?? string.Empty, _dummyHash);
            var remainingMinutes = Math.Max(1, (int)Math.Ceiling((user.LoginLockedUntilUtc!.Value - now).TotalMinutes));
            throw new InvalidOperationException(
                $"Demasiados intentos fallidos. Esta cuenta está bloqueada temporalmente; intente nuevamente en {remainingMinutes} minuto(s).");
        }

        var hash = user?.PasswordHash ?? _dummyHash;
        var valid = _hasher.Verify(password ?? string.Empty, hash);

        if (user is null || !valid)
        {
            if (user != null)
            {
                user.RecordLoginFailure(now, MaxLoginAttempts, LoginLockoutDuration);
                _users.Update(user);

                if (user.IsLoginLocked(now))
                {
                    throw new InvalidOperationException(
                        $"Demasiados intentos fallidos. Esta cuenta quedó bloqueada temporalmente durante {(int)LoginLockoutDuration.TotalMinutes} minutos.");
                }
            }

            throw new InvalidOperationException(InvalidCredentialsMessage);
        }

        if (!user.IsActive)
            throw new InvalidOperationException("La cuenta está desactivada. Contacte a un administrador.");

        if (user.FailedLoginAttempts > 0 || user.LoginLockedUntilUtc.HasValue)
        {
            user.ResetLoginLockout();
            _users.Update(user);
        }

        SetCurrent(user);
        return user;
    }

    /// <inheritdoc />
    public void Logout()
    {
        _pendingInitialRecoveryKey = null;
        SetCurrent(null);
    }

    /// <inheritdoc />
    public bool RevalidateCurrentSession()
    {
        var current = CurrentUser;
        if (current == null)
            return true;

        var reloaded = _users.GetAll().FirstOrDefault(u => u.UserGuid == current.UserGuid);
        if (reloaded == null || !reloaded.IsActive)
        {
            Logout();
            return false;
        }

        SetCurrent(reloaded);
        return true;
    }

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
    public string ResetAdminPasswordWithRecoveryKey(string username, string recoveryKey, string newPassword)
    {
        CleanupLegacyRecoveryFile();

        var now = _utcNow();
        var soleAdmin = _users.GetAll().FirstOrDefault(u => u.Role == UserRole.Administrator);

        // Enforce lockout before checking username to avoid leaking whether a given username is the employer.
        if (soleAdmin != null && soleAdmin.IsRecoveryLocked(now))
            throw new InvalidOperationException("Demasiados intentos de recuperación fallidos. Espere 15 minutos antes de intentar de nuevo.");

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(recoveryKey))
            throw new InvalidOperationException("Ingrese el usuario del empleador y la clave maestra de recuperación.");

        ValidatePassword(newPassword);

        var trimmedUsername = username.Trim();
        var normalizedKey = NormalizeRecoveryKey(recoveryKey);
        var isEligibleAdmin = soleAdmin != null
            && soleAdmin.IsActive
            && soleAdmin.HasRecoveryKey
            && string.Equals(trimmedUsername, soleAdmin.Username, StringComparison.OrdinalIgnoreCase);

        var candidateHash = isEligibleAdmin ? soleAdmin!.RecoveryKeyHash! : _dummyHash;
        var verified = _hasher.Verify(normalizedKey, candidateHash);

        if (!isEligibleAdmin || !verified)
        {
            if (soleAdmin != null)
            {
                soleAdmin.RecordRecoveryFailure(now, MaxRecoveryAttempts, RecoveryLockoutDuration);
                _users.Update(soleAdmin);
            }

            throw new InvalidOperationException(InvalidRecoveryMessage);
        }

        // Rotate the key on use so a previously viewed or entered recovery key cannot be replayed.
        var rotatedKey = GenerateMasterRecoveryKey();
        soleAdmin!.SetPasswordHash(_hasher.Hash(newPassword));
        soleAdmin.SetRecoveryKeyHash(_hasher.Hash(NormalizeRecoveryKey(rotatedKey)));
        soleAdmin.ResetLoginLockout();
        _users.Update(soleAdmin);

        return rotatedKey;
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
        user.ResetLoginLockout();
        _users.Update(user);
    }

    /// <inheritdoc />
    public bool HasAdminRecoveryKey()
    {
        RequireAdministrator();
        var admin = _users.GetById(CurrentUser!.Id) ?? CurrentUser;
        return admin.HasRecoveryKey;
    }

    /// <inheritdoc />
    public string RotateAdminRecoveryKey()
    {
        RequireAdministrator();
        var admin = _users.GetById(CurrentUser!.Id)
            ?? throw new InvalidOperationException("No se encontró la cuenta del administrador.");

        var recoveryKey = GenerateMasterRecoveryKey();
        admin.SetRecoveryKeyHash(_hasher.Hash(NormalizeRecoveryKey(recoveryKey)));
        _users.Update(admin);
        CurrentUser = admin;
        return recoveryKey;
    }

    /// <summary>
    /// Formats a 140-bit master recovery key into 7 groups of 4 unambiguous Base32 characters.
    /// </summary>
    private static string GenerateMasterRecoveryKey()
    {
        var totalLength = RecoveryKeyGroupCount * RecoveryKeyGroupLength;
        var builder = new StringBuilder(totalLength + RecoveryKeyGroupCount - 1);

        for (var i = 0; i < totalLength; i++)
        {
            if (i > 0 && i % RecoveryKeyGroupLength == 0)
                builder.Append('-');

            builder.Append(RecoveryKeyAlphabet[RandomNumberGenerator.GetInt32(RecoveryKeyAlphabet.Length)]);
        }

        return builder.ToString();
    }

    private static string NormalizeRecoveryKey(string recoveryKey)
    {
        var builder = new StringBuilder(recoveryKey.Length);
        foreach (var ch in recoveryKey)
        {
            if (char.IsWhiteSpace(ch) || ch == '-')
                continue;

            builder.Append(char.ToUpperInvariant(ch));
        }

        return builder.ToString();
    }

    private void CleanupLegacyRecoveryFile()
    {
        var legacyPath = Path.Combine(_dataDirectory, "recovery-code.txt");
        if (!File.Exists(legacyPath))
            return;

        try
        {
            File.Delete(legacyPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of legacy plaintext recovery files.
        }
    }

    private string GetRememberedUserPath() => Path.Combine(_dataDirectory, "last-user.txt");

    private User BuildUser(string username, string displayName, string password, UserRole role, bool isOwner = false)
    {
        if (string.IsNullOrWhiteSpace(username) || !UsernamePattern().IsMatch(username.Trim()))
            throw new InvalidOperationException("El usuario debe tener entre 3 y 30 caracteres (letras, números, punto, guion o guion bajo).");

        if (string.IsNullOrWhiteSpace(displayName))
            throw new InvalidOperationException("El nombre a mostrar es obligatorio.");

        ValidatePassword(password);

        if (_users.GetByUsername(username.Trim()) != null)
            throw new InvalidOperationException("Ya existe un usuario con ese nombre.");

        return new User(username, displayName, _hasher.Hash(password), role, isOwner: isOwner);
    }

    private static void ValidatePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Trim().Length < MinPasswordLength)
            throw new InvalidOperationException($"La contraseña debe tener al menos {MinPasswordLength} caracteres.");

        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            throw new InvalidOperationException("La contraseña debe incluir al menos una letra y un número.");

        if (password.Trim().Distinct().Count() < 4)
            throw new InvalidOperationException("La contraseña es demasiado simple. Use una combinación más variada de caracteres.");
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
