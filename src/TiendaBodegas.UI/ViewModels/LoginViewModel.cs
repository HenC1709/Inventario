using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel for the split-screen access window hosting first-run employer setup,
/// employee/employer sign-in, and temporary-code password recovery for the employer.
/// </summary>
public partial class LoginViewModel : ObservableObject
{
    private readonly IAuthService _authService;
    private readonly ISettingsService? _settingsService;
    private readonly IDialogService? _dialogService;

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
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(BadgeText))]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    [NotifyPropertyChangedFor(nameof(WelcomeTitle))]
    [NotifyPropertyChangedFor(nameof(WelcomeMessage))]
    private bool _isRecoveryMode;

    [ObservableProperty]
    private string _recoveryCode = string.Empty;

    [ObservableProperty]
    private string _recoveryNewPassword = string.Empty;

    [ObservableProperty]
    private string _recoveryConfirmPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecoveryFile))]
    private string _recoveryFilePath = string.Empty;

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
    /// Gets a value indicating whether the standard sign-in form is active.
    /// </summary>
    public bool IsLoginMode => !IsSetupMode && !IsRecoveryMode;

    /// <summary>
    /// Gets the window title bar caption.
    /// </summary>
    public string WindowTitle => IsSetupMode
        ? "StockFlow · Asistente de instalación"
        : IsRecoveryMode
            ? "StockFlow · Recuperación de acceso"
            : "StockFlow · Control de acceso";

    /// <summary>
    /// Gets the context pill badge shown at the top of the form.
    /// </summary>
    public string BadgeText => IsSetupMode
        ? "Instalación · Cuenta Titular del Empleador"
        : IsRecoveryMode
            ? "Seguridad · Recuperación del Empleador"
            : "Acceso · Empleador y Empleados";

    /// <summary>
    /// Gets the heading shown above the active form.
    /// </summary>
    public string Title => IsSetupMode
        ? "Configuración inicial"
        : IsRecoveryMode
            ? "Recuperar acceso del empleador"
            : "Iniciar sesión";

    /// <summary>
    /// Gets the explanatory subtitle shown below the heading.
    /// </summary>
    public string Subtitle => IsSetupMode
        ? "Registre la cuenta titular del empleador y defina la moneda principal de operación (podrá agregar empleados desde Ajustes)."
        : IsRecoveryMode
            ? "Genere un código temporal local (válido por 5 minutos) para restablecer la contraseña del empleador."
            : "Ingrese sus credenciales para acceder al entorno operativo de StockFlow.";

    /// <summary>
    /// Gets the executive greeting title displayed on the left branding card.
    /// </summary>
    public string WelcomeTitle => IsSetupMode
        ? "Inicialización del sistema"
        : IsRecoveryMode
            ? "Verificación de titularidad"
            : "Bienvenido a StockFlow";

    /// <summary>
    /// Gets the professional greeting copy displayed on the left branding card.
    /// </summary>
    public string WelcomeMessage => IsSetupMode
        ? "Configure la cuenta maestra del empleador y seleccione la moneda base del negocio para centralizar inventario, ventas y reportes desde el primer día."
        : IsRecoveryMode
            ? "Por seguridad, la recuperación emite un código local de un solo uso exclusivo para la cuenta titular del empleador."
            : "Acceda con las credenciales asignadas para gestionar inventario, registrar ventas y mantener la trazabilidad operativa en tiempo real.";

    /// <summary>
    /// Gets the primary MIT license copyright caption shown in the footer.
    /// </summary>
    public string CopyrightPrimaryText => "© 2026 StockFlow · Bajo Licencia MIT";

    /// <summary>
    /// Gets the secondary license detail caption shown in the footer.
    /// </summary>
    public string CopyrightSecondaryText => "Software de código abierto · Autorizado para uso comercial bajo términos MIT";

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
    /// Gets a value indicating whether a temporary recovery file has been written.
    /// </summary>
    public bool HasRecoveryFile => !string.IsNullOrWhiteSpace(RecoveryFilePath);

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
    /// Gets whether the password meets the minimum 6-character requirement.
    /// </summary>
    public bool HasMinPasswordLength => Password.Length >= 6;

    /// <summary>
    /// Gets the live character counter caption for the setup password field.
    /// </summary>
    public string PasswordLengthCaption => HasMinPasswordLength
        ? $"✓ {Password.Length} car."
        : $"{Password.Length}/6 mín.";

    /// <summary>
    /// Gets the accessible text description of the current setup password strength.
    /// </summary>
    public string PasswordStrengthLabel => PasswordStrengthScore switch
    {
        0 => "Mínimo 6 caracteres",
        1 => "Fortaleza: débil",
        2 => "Fortaleza: aceptable",
        3 => "Fortaleza: buena",
        _ => "Fortaleza: fuerte"
    };

    /// <summary>
    /// Gets the 0–4 password strength score used by the setup meter.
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
            if (HasMinPasswordLength && Regex.IsMatch(Password, @"\d"))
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
        IDialogService? dialogService = null)
    {
        _authService = authService;
        _settingsService = settingsService;
        _dialogService = dialogService;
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
            IsDarkTheme = ThemeService.ResolveIsDark(_settingsService.GetSettings().ThemeMode);
            _settingsService.SettingsChanged += s => IsDarkTheme = ThemeService.ResolveIsDark(s.ThemeMode);
        }
    }

    /// <summary>
    /// Toggles immediately between light and dark themes from the access window.
    /// </summary>
    [RelayCommand]
    public void ToggleTheme()
    {
        if (_settingsService != null)
        {
            var current = _settingsService.GetSettings();
            var nextMode = ThemeService.ResolveIsDark(current.ThemeMode) ? ThemeModes.Light : ThemeModes.Dark;
            _settingsService.UpdateSettings(current.BusinessName, current.CurrencyCode, current.DefaultLowStockThreshold, nextMode);
            return;
        }

        IsDarkTheme = !IsDarkTheme;
        if (System.Windows.Application.Current != null)
            ThemeService.ApplyPalette(System.Windows.Application.Current.Resources, IsDarkTheme);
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
                if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
                {
                    ErrorMessage = "Las contraseñas no coinciden.";
                    ValidationFailed?.Invoke();
                    return;
                }

                _authService.RegisterInitialAdministrator(Username, DisplayName, Password);
                _authService.SetRememberedUsername(Username.Trim());

                if (_settingsService != null)
                {
                    IsBusy = true;
                    var current = _settingsService.GetSettings();
                    await _settingsService.UpdateSettingsAsync(
                        current.BusinessName,
                        SelectedCurrencyCode,
                        current.DefaultLowStockThreshold,
                        current.ThemeMode);
                }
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
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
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
        }
    }

    /// <summary>
    /// Switches from sign-in to the employer temporary-code recovery view.
    /// </summary>
    [RelayCommand]
    public void OpenRecovery()
    {
        if (IsSetupMode)
            return;

        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        RecoveryCode = string.Empty;
        RecoveryNewPassword = string.Empty;
        RecoveryConfirmPassword = string.Empty;
        RecoveryFilePath = string.Empty;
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
    /// Generates a 5-minute temporary recovery code file for the employer administrator.
    /// </summary>
    [RelayCommand]
    public void GenerateRecoveryCode()
    {
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;

        try
        {
            RecoveryFilePath = _authService.RequestAdminRecoveryCode(Username);
            InfoMessage = "Código temporal generado (válido por 5 minutos). Ábralo en este equipo e ingréselo abajo.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = ex.Message;
            ValidationFailed?.Invoke();
        }
    }

    /// <summary>
    /// Opens the local recovery-code file in the OS viewer so the employer can inspect the code.
    /// </summary>
    [RelayCommand]
    public void OpenRecoveryFile()
    {
        if (HasRecoveryFile)
            _dialogService?.OpenLocalFile(RecoveryFilePath);
    }

    /// <summary>
    /// Verifies the temporary code and resets the employer's password.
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

            _authService.ResetAdminPasswordWithCode(Username, RecoveryCode, RecoveryNewPassword);
            RecoveryCode = string.Empty;
            RecoveryNewPassword = string.Empty;
            RecoveryConfirmPassword = string.Empty;
            RecoveryFilePath = string.Empty;
            IsRecoveryMode = false;
            InfoMessage = "Contraseña del empleador restablecida correctamente. Ya puede iniciar sesión.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = ex.Message;
            ValidationFailed?.Invoke();
        }
    }

    /// <summary>
    /// Cancels access and closes the application.
    /// </summary>
    [RelayCommand]
    public void Cancel() => RequestClose?.Invoke(false);
}
