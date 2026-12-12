using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel for the split-screen access window hosting first-run employer setup,
/// employee/employer sign-in, and master-recovery-key password reset for the employer.
/// </summary>
public partial class LoginViewModel : ObservableObject, IDisposable
{
    private readonly IAuthService _authService;
    private readonly ISettingsService? _settingsService;
    private readonly IDialogService? _dialogService;
    private readonly IThemeService? _themeService;
    private bool _disposed;
    private bool _initialAdminRegisteredInSession;

    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    private string _displayName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordLengthCaption))]
    [NotifyPropertyChangedFor(nameof(HasMinPasswordLength))]
    [NotifyPropertyChangedFor(nameof(PasswordStrengthScore))]
    [NotifyPropertyChangedFor(nameof(PasswordStrengthLabel))]
    [NotifyPropertyChangedFor(nameof(PasswordsMatch))]
    [NotifyPropertyChangedFor(nameof(PasswordsMismatch))]
    private string _password = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordsMatch))]
    [NotifyPropertyChangedFor(nameof(PasswordsMismatch))]
    private string _confirmPassword = string.Empty;

    [ObservableProperty]
    private string _selectedCurrencyCode = "COP";

    [ObservableProperty]
    private bool _rememberUsername = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordVisibilityTooltip))]
    private bool _isPasswordVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmPasswordVisibilityTooltip))]
    private bool _isConfirmPasswordVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoginMode))]
    [NotifyPropertyChangedFor(nameof(ShowSetupForm))]
    [NotifyPropertyChangedFor(nameof(ShowRecoveryForm))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(BadgeText))]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    [NotifyPropertyChangedFor(nameof(WelcomeTitle))]
    [NotifyPropertyChangedFor(nameof(WelcomeMessage))]
    private bool _isRecoveryMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoginMode))]
    [NotifyPropertyChangedFor(nameof(ShowSetupForm))]
    [NotifyPropertyChangedFor(nameof(ShowRecoveryForm))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(BadgeText))]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    [NotifyPropertyChangedFor(nameof(WelcomeTitle))]
    [NotifyPropertyChangedFor(nameof(WelcomeMessage))]
    [NotifyPropertyChangedFor(nameof(RecoveryKeyContinueText))]
    private bool _isRecoveryKeyRevealMode;

    private bool _isRecoveryKeyFromReset;

    [ObservableProperty]
    private string _recoveryCode = string.Empty;

    [ObservableProperty]
    private string _recoveryNewPassword = string.Empty;

    [ObservableProperty]
    private string _recoveryConfirmPassword = string.Empty;

    [ObservableProperty]
    private string _generatedRecoveryKey = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCompleteRecoveryKeyReveal))]
    private bool _recoveryKeyAcknowledged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInfo))]
    private string _infoMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(SubmitText))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeToggleTooltip))]
    private bool _isDarkTheme;

    /// <summary>
    /// Raised with <c>true</c> after a successful session start or <c>false</c> when cancelled.
    /// </summary>
    public event Action<bool>? RequestClose;

    /// <summary>
    /// Raised whenever a validation or authentication error occurs so the view can animate feedback.
    /// </summary>
    public event Action? ValidationFailed;

    /// <summary>
    /// Gets a value indicating whether the first-run employer setup form is active.
    /// </summary>
    public bool IsSetupMode { get; }

    /// <summary>
    /// Gets a value indicating whether the first-run setup inputs are currently displayed.
    /// </summary>
    public bool ShowSetupForm => IsSetupMode && !IsRecoveryKeyRevealMode;

    /// <summary>
    /// Gets a value indicating whether the standard sign-in form is active.
    /// </summary>
    public bool IsLoginMode => !IsSetupMode && !IsRecoveryMode && !IsRecoveryKeyRevealMode;

    /// <summary>
    /// Gets a value indicating whether the employer recovery form is currently displayed.
    /// </summary>
    public bool ShowRecoveryForm => IsRecoveryMode && !IsRecoveryKeyRevealMode;

    /// <summary>
    /// Gets the window title bar caption.
    /// </summary>
    public string WindowTitle => IsRecoveryKeyRevealMode
        ? "StockFlow · Clave maestra de recuperación"
        : IsSetupMode
            ? "StockFlow · Asistente de instalación"
            : IsRecoveryMode
                ? "StockFlow · Recuperación de acceso"
                : "StockFlow · Control de acceso";

    /// <summary>
    /// Gets the context pill badge shown at the top of the form.
    /// </summary>
    public string BadgeText => IsRecoveryKeyRevealMode
        ? "Respaldo único · Custodia del Empleador"
        : IsSetupMode
            ? "Instalación · Cuenta Titular del Empleador"
            : IsRecoveryMode
                ? "Seguridad · Recuperación del Empleador"
                : "Acceso · Empleador y Empleados";

    /// <summary>
    /// Gets the heading shown above the active form.
    /// </summary>
    public string Title => IsRecoveryKeyRevealMode
        ? "Guarda tu clave maestra"
        : IsSetupMode
            ? "Configuración inicial"
            : IsRecoveryMode
                ? "Recuperar acceso del empleador"
                : "Iniciar sesión";

    /// <summary>
    /// Gets the explanatory subtitle shown below the heading.
    /// </summary>
    public string Subtitle => IsRecoveryKeyRevealMode
        ? "Esta clave se muestra una sola vez y no se guarda en texto plano en este equipo. Copiala o guardala en un medio externo seguro."
        : IsSetupMode
            ? "Registre la cuenta titular del empleador y defina la moneda principal de operación (podrá agregar empleados desde Ajustes)."
            : IsRecoveryMode
                ? "Ingrese el usuario del empleador y la clave maestra de recuperación que guardó fuera de este equipo."
                : "Ingrese sus credenciales para acceder al entorno operativo de StockFlow.";

    /// <summary>
    /// Gets the executive greeting title displayed on the left branding card.
    /// </summary>
    public string WelcomeTitle => IsRecoveryKeyRevealMode
        ? "Clave maestra de custodia"
        : IsSetupMode
            ? "Inicialización del sistema"
            : IsRecoveryMode
                ? "Verificación de titularidad"
                : "Bienvenido a StockFlow";

    /// <summary>
    /// Gets the professional greeting copy displayed on the left branding card.
    /// </summary>
    public string WelcomeMessage => IsRecoveryKeyRevealMode
        ? "StockFlow guarda únicamente el hash criptográfico de esta clave. Solo quien la conserve podrá restablecer el acceso del empleador."
        : IsSetupMode
            ? "Configure la cuenta maestra del empleador y seleccione la moneda base del negocio para centralizar inventario, ventas y reportes desde el primer día."
            : IsRecoveryMode
                ? "La recuperación requiere la clave maestra del empleador. Por seguridad, tras cada restablecimiento se genera una nueva clave de un solo uso."
                : "Acceda con las credenciales asignadas para gestionar inventario, registrar ventas y mantener la trazabilidad operativa en tiempo real.";

    /// <summary>
    /// Gets the caption for the button that finishes the one-time recovery key reveal step.
    /// </summary>
    public string RecoveryKeyContinueText => _isRecoveryKeyFromReset
        ? "Volver a Iniciar sesión"
        : "Continuar a StockFlow";

    /// <summary>
    /// Gets whether the employer has confirmed saving the master recovery key.
    /// </summary>
    public bool CanCompleteRecoveryKeyReveal => RecoveryKeyAcknowledged && IsNotBusy;

    /// <summary>
    /// Gets the primary proprietary copyright caption.
    /// </summary>
    public string CopyrightPrimaryText => "© 2026 StockFlow · Todos los derechos reservados";

    /// <summary>
    /// Gets the secondary license detail caption referencing LICENSE.txt.
    /// </summary>
    public string CopyrightSecondaryText => "Software propietario · Prohibida su libre distribución (ver LICENSE.txt)";

    /// <summary>
    /// Gets the caption of the primary submit button.
    /// </summary>
    public string SubmitText => IsBusy
        ? (IsSetupMode ? "Configurando entorno..." : "Verificando acceso...")
        : IsSetupMode
            ? "Finalizar configuración y crear Empleador"
            : "Iniciar sesión";

    /// <summary>
    /// Gets a value indicating whether an error banner is visible.
    /// </summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>
    /// Gets a value indicating whether an informational/success banner is visible.
    /// </summary>
    public bool HasInfo => !string.IsNullOrWhiteSpace(InfoMessage);

    /// <summary>
    /// Gets a value indicating whether form controls are interactive.
    /// </summary>
    public bool IsNotBusy => !IsBusy;

    /// <summary>
    /// Gets the tooltip for the quick theme toggle button in the access window.
    /// </summary>
    public string ThemeToggleTooltip => IsDarkTheme ? "Cambiar a modo claro" : "Cambiar a modo oscuro";

    /// <summary>
    /// Gets the accessible label and tooltip for the primary password visibility toggle.
    /// </summary>
    public string PasswordVisibilityTooltip => IsPasswordVisible ? "Ocultar contraseña" : "Mostrar contraseña";

    /// <summary>
    /// Gets the accessible label and tooltip for the confirm password visibility toggle.
    /// </summary>
    public string ConfirmPasswordVisibilityTooltip => IsConfirmPasswordVisible ? "Ocultar confirmación" : "Mostrar confirmación";

    /// <summary>
    /// Gets whether the password meets the minimum 8-character requirement.
    /// </summary>
    public bool HasMinPasswordLength => Password.Trim().Length >= AuthManager.MinPasswordLength;

    /// <summary>
    /// Gets the live character counter caption for the setup password field.
    /// </summary>
    public string PasswordLengthCaption => HasMinPasswordLength
        ? $"✓ {Password.Length} car."
        : $"{Password.Length}/{AuthManager.MinPasswordLength} mín.";

    /// <summary>
    /// Gets the accessible text description of the current setup password strength.
    /// </summary>
    public string PasswordStrengthLabel => PasswordStrengthScore switch
    {
        0 => "Mínimo 8 caracteres (letras y números)",
        1 => "Fortaleza: débil",
        2 => "Fortaleza: aceptable",
        3 => "Fortaleza: buena",
        _ => "Fortaleza: fuerte"
    };

    /// <summary>
    /// Gets the 0-4 password strength score used by the setup meter.
    /// </summary>
    public int PasswordStrengthScore
    {
        get
        {
            if (Password.Length == 0)
                return 0;

            var score = 1;
            if (HasMinPasswordLength)
                score++;
            if (HasMinPasswordLength && Regex.IsMatch(Password, @"[A-Za-z]") && Regex.IsMatch(Password, @"\d"))
                score++;
            if (HasMinPasswordLength && Regex.IsMatch(Password, @"\d") && Regex.IsMatch(Password, @"[A-Z!@#$%^&*._\-]"))
                score++;

            return score;
        }
    }

    /// <summary>
    /// Gets whether the confirmation password matches the primary password while non-empty.
    /// </summary>
    public bool PasswordsMatch => ConfirmPassword.Length > 0 && string.Equals(Password, ConfirmPassword, StringComparison.Ordinal);

    /// <summary>
    /// Gets whether the confirmation password differs from the primary password while non-empty.
    /// </summary>
    public bool PasswordsMismatch => ConfirmPassword.Length > 0 && !string.Equals(Password, ConfirmPassword, StringComparison.Ordinal);

    /// <summary>
    /// Initializes the ViewModel, detects first-run setup mode, and restores the remembered username on login.
    /// </summary>
    public LoginViewModel(
        IAuthService authService,
        ISettingsService? settingsService = null,
        IDialogService? dialogService = null,
        IThemeService? themeService = null)
    {
        _authService = authService;
        _settingsService = settingsService;
        _dialogService = dialogService;
        _themeService = themeService;
        IsSetupMode = !_authService.HasAnyUser();

        if (!IsSetupMode)
        {
            var remembered = _authService.GetRememberedUsername();
            if (!string.IsNullOrWhiteSpace(remembered))
            {
                Username = remembered;
                RememberUsername = true;
            }
        }

        if (_settingsService != null)
        {
            var mode = _settingsService.GetSettings().ThemeMode;
            IsDarkTheme = _themeService?.ResolveIsDark(mode) ?? ThemeService.ResolveIsDark(mode);
            _settingsService.SettingsChanged += OnSettingsChanged;
        }
    }

    /// <summary>
    /// Detaches from singleton settings notifications so closed login windows can be garbage collected.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_settingsService != null)
            _settingsService.SettingsChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged(AppSettings settings) =>
        IsDarkTheme = _themeService?.ResolveIsDark(settings.ThemeMode) ?? ThemeService.ResolveIsDark(settings.ThemeMode);

    /// <summary>
    /// Toggles immediately between light and dark themes from the access window.
    /// </summary>
    [RelayCommand]
    public void ToggleTheme()
    {
        if (_settingsService != null)
        {
            var current = _settingsService.GetSettings();
            var isCurrentlyDark = _themeService?.ResolveIsDark(current.ThemeMode) ?? ThemeService.ResolveIsDark(current.ThemeMode);
            var nextMode = isCurrentlyDark ? ThemeModes.Light : ThemeModes.Dark;
            _settingsService.UpdateThemeMode(nextMode);
            return;
        }

        IsDarkTheme = !IsDarkTheme;
        _themeService?.ApplyTheme(IsDarkTheme);
    }

    /// <summary>
    /// Selects the primary operating currency during first-run setup.
    /// </summary>
    [RelayCommand]
    public void SelectCurrency(string? currencyCode)
    {
        if (string.IsNullOrWhiteSpace(currencyCode))
            return;

        var normalized = currencyCode.Trim().ToUpperInvariant();
        if (normalized is "COP" or "USD" or "EUR")
            SelectedCurrencyCode = normalized;
    }

    /// <summary>Toggles visibility of the primary password field.</summary>
    [RelayCommand]
    public void TogglePasswordVisibility() => IsPasswordVisible = !IsPasswordVisible;

    /// <summary>Toggles visibility of the confirm password field.</summary>
    [RelayCommand]
    public void ToggleConfirmPasswordVisibility() => IsConfirmPasswordVisible = !IsConfirmPasswordVisible;

    /// <summary>
    /// Validates and executes either first-run employer registration (including currency setup) or standard sign-in.
    /// </summary>
    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (IsBusy)
            return;

        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;

        try
        {
            if (IsSetupMode)
            {
                if (!_initialAdminRegisteredInSession)
                {
                    if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
                    {
                        ErrorMessage = "Las contraseñas no coinciden.";
                        ValidationFailed?.Invoke();
                        return;
                    }

                    _authService.RegisterInitialAdministrator(Username, DisplayName, Password);
                    _authService.SetRememberedUsername(Username.Trim());
                    _initialAdminRegisteredInSession = true;
                }

                if (_settingsService != null)
                {
                    IsBusy = true;
                    var current = _settingsService.GetSettings();
                    await _settingsService.UpdateSettingsAsync(
                        current.BusinessName,
                        SelectedCurrencyCode,
                        current.DefaultLowStockThreshold,
                        current.ThemeMode,
                        allowFallbackRate: true);
                }

                Password = string.Empty;
                ConfirmPassword = string.Empty;

                var initialRecoveryKey = _authService.ConsumePendingRecoveryKey();
                if (!string.IsNullOrWhiteSpace(initialRecoveryKey))
                {
                    ShowGeneratedRecoveryKey(initialRecoveryKey, fromReset: false);
                    return;
                }

                RequestClose?.Invoke(true);
                return;
            }
            else
            {
                _authService.Login(Username, Password);
                _authService.SetRememberedUsername(RememberUsername ? Username.Trim() : null);
            }

            Password = string.Empty;
            ConfirmPassword = string.Empty;
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or HttpRequestException)
        {
            if (!IsSetupMode)
            {
                Password = string.Empty;
                ConfirmPassword = string.Empty;
            }

            ErrorMessage = ex.Message;
            ValidationFailed?.Invoke();
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanCompleteRecoveryKeyReveal));
        }
    }

    /// <summary>
    /// Switches from sign-in to the employer master-recovery-key view.
    /// </summary>
    [RelayCommand]
    public void OpenRecovery()
    {
        if (IsSetupMode || IsRecoveryKeyRevealMode)
            return;

        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        RecoveryCode = string.Empty;
        RecoveryNewPassword = string.Empty;
        RecoveryConfirmPassword = string.Empty;
        IsRecoveryMode = true;
    }

    /// <summary>
    /// Returns from the recovery view back to sign-in.
    /// </summary>
    [RelayCommand]
    public void CloseRecovery()
    {
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        RecoveryCode = string.Empty;
        RecoveryNewPassword = string.Empty;
        RecoveryConfirmPassword = string.Empty;
        IsRecoveryMode = false;
    }

    /// <summary>
    /// Verifies the employer's master recovery key, replaces the password, and displays the newly rotated key once.
    /// </summary>
    [RelayCommand]
    public void ConfirmRecovery()
    {
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;

        try
        {
            if (!string.Equals(RecoveryNewPassword, RecoveryConfirmPassword, StringComparison.Ordinal))
            {
                ErrorMessage = "Las contraseñas no coinciden.";
                ValidationFailed?.Invoke();
                return;
            }

            var rotatedKey = _authService.ResetAdminPasswordWithRecoveryKey(
                Username,
                RecoveryCode,
                RecoveryNewPassword);

            RecoveryCode = string.Empty;
            RecoveryNewPassword = string.Empty;
            RecoveryConfirmPassword = string.Empty;
            IsRecoveryMode = false;

            ShowGeneratedRecoveryKey(rotatedKey, fromReset: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = ex.Message;
            ValidationFailed?.Invoke();
        }
    }

    /// <summary>
    /// Copies the one-time master recovery key to the system clipboard.
    /// </summary>
    [RelayCommand]
    public void CopyRecoveryKey()
    {
        if (string.IsNullOrWhiteSpace(GeneratedRecoveryKey))
            return;

        ErrorMessage = string.Empty;
        try
        {
            _dialogService?.CopyTextToClipboard(GeneratedRecoveryKey);
            InfoMessage = "Clave maestra copiada al portapapeles. Guárdala fuera de este equipo.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            ErrorMessage = ex.Message;
        }
    }

    /// <summary>
    /// Exports the one-time master recovery key to an external file explicitly chosen by the employer.
    /// </summary>
    [RelayCommand]
    public void SaveRecoveryKeyToFile()
    {
        if (string.IsNullOrWhiteSpace(GeneratedRecoveryKey))
            return;

        ErrorMessage = string.Empty;
        var destination = _dialogService?.ShowSaveFileDialog(
            "StockFlow-ClaveMaestra.txt",
            "Archivo de texto (*.txt)|*.txt");
        if (string.IsNullOrWhiteSpace(destination))
            return;

        try
        {
            var content = BuildRecoveryKeyExportContent(Username.Trim(), GeneratedRecoveryKey);
            File.WriteAllText(destination, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            InfoMessage = "Copia de la clave maestra guardada en la ubicación seleccionada.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"No se pudo guardar el archivo: {ex.Message}";
            ValidationFailed?.Invoke();
        }
    }

    /// <summary>
    /// Clears the one-time master recovery key from memory after the employer confirms custody and continues.
    /// </summary>
    [RelayCommand]
    public void CompleteRecoveryKeyReveal()
    {
        if (!RecoveryKeyAcknowledged)
        {
            ErrorMessage = "Confirme que guardó su clave maestra antes de continuar.";
            ValidationFailed?.Invoke();
            return;
        }

        var fromReset = _isRecoveryKeyFromReset;
        GeneratedRecoveryKey = string.Empty;
        RecoveryKeyAcknowledged = false;
        IsRecoveryKeyRevealMode = false;
        ErrorMessage = string.Empty;

        if (fromReset)
        {
            InfoMessage = "Contraseña restablecida y nueva clave maestra activa. Ya puede iniciar sesión.";
            return;
        }

        RequestClose?.Invoke(true);
    }

    /// <summary>
    /// Cancels access, clears sensitive fields from memory, and closes the application.
    /// </summary>
    [RelayCommand]
    public void Cancel()
    {
        Password = string.Empty;
        ConfirmPassword = string.Empty;
        RecoveryCode = string.Empty;
        RecoveryNewPassword = string.Empty;
        RecoveryConfirmPassword = string.Empty;
        GeneratedRecoveryKey = string.Empty;
        RecoveryKeyAcknowledged = false;
        RequestClose?.Invoke(false);
    }

    private void ShowGeneratedRecoveryKey(string recoveryKey, bool fromReset)
    {
        _isRecoveryKeyFromReset = fromReset;
        GeneratedRecoveryKey = recoveryKey;
        RecoveryKeyAcknowledged = false;
        ErrorMessage = string.Empty;
        InfoMessage = fromReset
            ? "Contraseña restablecida. La clave anterior fue invalidada; guarde esta nueva clave maestra."
            : "Cuenta titular creada. Guarde esta clave maestra antes de entrar a StockFlow.";
        IsRecoveryKeyRevealMode = true;
        OnPropertyChanged(nameof(RecoveryKeyContinueText));
        OnPropertyChanged(nameof(CanCompleteRecoveryKeyReveal));
    }

    internal static string BuildRecoveryKeyExportContent(string username, string recoveryKey) =>
        $"""
        StockFlow: Clave Maestra de Recuperación
        ========================================
        Usuario titular : {username}
        Clave maestra   : {recoveryKey}

        Guarde este archivo en un medio externo o lugar seguro fuera de este equipo compartido.
        Esta clave permite restablecer la contraseña del empleador y se rota automáticamente tras cada uso.
        """;
}
