using System.Data.Common;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Display option pairing an ISO currency code with its human-readable label.
/// </summary>
public sealed record CurrencyOption(string Code, string Label);

/// <summary>
/// Display option pairing a theme identifier with its Spanish label.
/// </summary>
public sealed record ThemeOption(string Code, string Label);

/// <summary>
/// Display option pairing a <see cref="CreditFeeMode"/> value with its Spanish label.
/// </summary>
public sealed record CreditFeeModeOption(CreditFeeMode Mode, string Label);

/// <summary>
/// ViewModel managing persisted application preferences with <see cref="System.ComponentModel.INotifyDataErrorInfo"/> validation
/// and daily exchange-rate currency conversion.
/// </summary>
public partial class SettingsViewModel : ValidatableViewModel, IDisposable
{
    private static readonly CultureInfo NumberCulture = CultureInfo.GetCultureInfo("en-US");

    private readonly ISettingsService _settingsService;
    private readonly IExchangeRateService? _exchangeRateService;
    private readonly IDatabaseBackupService? _backupService;
    private readonly IDialogService? _dialogService;
    private readonly IAppLogger? _logger;
    private readonly ICustomerCreditService? _customerCreditService;
    private readonly IAuthService? _authService;
    private bool _isLoading;
    private string _savedCurrencyCode = "USD";
    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _saveCts;
    private bool _disposed;

    [ObservableProperty]
    private string _businessName = string.Empty;

    [ObservableProperty]
    private string _selectedCurrencyCode = "USD";

    [ObservableProperty]
    private string _selectedThemeMode = "Light";

    [ObservableProperty]
    private string _lowStockThresholdText = "10";

    [ObservableProperty]
    private string _shippingBaseFeeText = "0";

    [ObservableProperty]
    private string _shippingRatePerKmText = "0";

    [ObservableProperty]
    private string _shippingRatePerMinuteText = "0";

    [ObservableProperty]
    private bool _enableCashPayment = true;

    [ObservableProperty]
    private bool _enableTransferPayment = true;

    [ObservableProperty]
    private bool _enableCardPayment = true;

    [ObservableProperty]
    private bool _enableAddiPayment = true;

    [ObservableProperty]
    private bool _enableSistecreditoPayment = true;

    [ObservableProperty]
    private bool _enableStoreCreditPayment = true;

    [ObservableProperty]
    private string _addiCommissionPercentText = "6";

    [ObservableProperty]
    private string _sistecreditoCommissionPercentText = "5";

    [ObservableProperty]
    private CreditFeeMode _selectedCreditFeeMode = CreditFeeMode.AddToCustomer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCreditFinancingSettings))]
    private bool _isOwner;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreditFinancingPreviewText))]
    [NotifyPropertyChangedFor(nameof(IsCreditRateAboveLegalCap))]
    private string _creditMonthlyRateText = "0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreditFinancingPreviewText))]
    [NotifyPropertyChangedFor(nameof(IsCreditRateAboveLegalCap))]
    private string _creditMaxLegalAnnualRateText = "29.27";

    [ObservableProperty]
    private string _creditDelinquencyGraceDaysText = "0";

    [ObservableProperty]
    private string _selectedBusinessTimeZoneId = AppSettings.DefaultBusinessTimeZoneId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCreditFinancingStatus))]
    private string _creditFinancingStatusMessage = string.Empty;

    [ObservableProperty]
    private bool _isCreditFinancingError;

    [ObservableProperty]
    private string _businessNameError = string.Empty;

    [ObservableProperty]
    private string _lowStockThresholdError = string.Empty;

    [ObservableProperty]
    private string _shippingRatesError = string.Empty;

    [ObservableProperty]
    private string _paymentSettingsError = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExchangeRatePreview))]
    private string _exchangeRatePreviewText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(CanUseBackupActions))]
    [NotifyPropertyChangedFor(nameof(SaveButtonText))]
    [NotifyCanExecuteChangedFor(nameof(SaveSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateBackupCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreBackupCommand))]
    private bool _isBusy;

    /// <summary>
    /// Gets the supported currency options available for selection.
    /// </summary>
    public IReadOnlyList<CurrencyOption> CurrencyOptions { get; } = new[]
    {
        new CurrencyOption("USD", "USD ($)"),
        new CurrencyOption("COP", "COP ($)"),
        new CurrencyOption("EUR", "EUR (€)")
    };

    /// <summary>
    /// Gets the selectable visual themes.
    /// </summary>
    public IReadOnlyList<ThemeOption> ThemeOptions { get; } = new[]
    {
        new ThemeOption("Light", "Claro"),
        new ThemeOption("Dark", "Oscuro"),
        new ThemeOption("System", "Seguir al sistema")
    };

    /// <summary>
    /// Gets selectable modes for applying Addi and Sistecrédito percentages.
    /// </summary>
    public IReadOnlyList<CreditFeeModeOption> CreditFeeModeOptions { get; } = new[]
    {
        new CreditFeeModeOption(CreditFeeMode.AddToCustomer, "Sumar al precio del cliente (recargo visible)"),
        new CreditFeeModeOption(CreditFeeMode.DeductFromStore, "Descontar a la tienda (comisión asumida)")
    };

    /// <summary>
    /// Gets common business time zones used to calculate next-business-day credit limit increases.
    /// </summary>
    public IReadOnlyList<string> BusinessTimeZoneOptions { get; } = new[]
    {
        "America/Bogota",
        "America/Mexico_City",
        "America/Lima",
        "America/Santiago",
        "America/Argentina/Buenos_Aires",
        "UTC"
    };

    /// <summary>Gets whether the owner-only store credit financing card should be displayed.</summary>
    public bool ShowCreditFinancingSettings => IsOwner && _customerCreditService != null;

    /// <summary>Gets whether a credit financing feedback banner is currently visible.</summary>
    public bool HasCreditFinancingStatus => !string.IsNullOrWhiteSpace(CreditFinancingStatusMessage);

    /// <summary>Gets whether the entered monthly financing rate currently exceeds the configured legal annual E.A. cap.</summary>
    public bool IsCreditRateAboveLegalCap
    {
        get
        {
            if (!TryParseInvariantDecimal(CreditMonthlyRateText, out var monthly)
                || !TryParseInvariantDecimal(CreditMaxLegalAnnualRateText, out var maxEa))
            {
                return false;
            }

            if (monthly < 0m || maxEa < 0m)
                return true;

            return CreditPricingCalculator.ComputeEquivalentAnnualRatePercent(monthly) > maxEa;
        }
    }

    /// <summary>Gets a live human-readable effective annual rate preview compared against the legal cap.</summary>
    public string CreditFinancingPreviewText
    {
        get
        {
            if (!TryParseInvariantDecimal(CreditMonthlyRateText, out var monthly) || monthly < 0m)
                return "Ingrese una tasa mensual numérica mayor o igual a 0%.";

            var ea = CreditPricingCalculator.ComputeEquivalentAnnualRatePercent(monthly);
            var maxEa = TryParseInvariantDecimal(CreditMaxLegalAnnualRateText, out var parsedCap) && parsedCap >= 0m
                ? parsedCap
                : AppSettings.DefaultMaxLegalAnnualRatePercent;

            return ea > maxEa
                ? $"Equivalente anual: {ea:0.##}% E.A. Excede el tope legal configurado ({maxEa:0.##}% E.A.)."
                : $"Equivalente anual: {ea:0.##}% E.A. dentro del tope legal ({maxEa:0.##}% E.A.). No afecta créditos históricos.";
        }
    }

    /// <summary>
    /// Gets the administrator-only user management ViewModel, or null when unavailable.
    /// </summary>
    public UserManagementViewModel? Users { get; }

    /// <summary>
    /// Gets a value indicating whether the user management card is available.
    /// </summary>
    public bool HasUserManagement => Users != null;

    /// <summary>
    /// Gets the page title displayed in the settings header.
    /// </summary>
    public string Title => "Ajustes";

    /// <summary>
    /// Gets the subtitle describing the settings section.
    /// </summary>
    public string Subtitle => "Configuración del negocio, pagos, respaldos y equipo";

    /// <summary>
    /// Gets a value indicating whether an exchange-rate preview notice is currently visible.
    /// </summary>
    public bool HasExchangeRatePreview => !string.IsNullOrWhiteSpace(ExchangeRatePreviewText);

    /// <summary>
    /// Gets a value indicating whether the form controls are interactive.
    /// </summary>
    public bool IsNotBusy => !IsBusy;

    /// <summary>
    /// Gets the primary save button caption reflecting busy state.
    /// </summary>
    public string SaveButtonText => IsBusy ? "Convirtiendo y guardando..." : "Guardar cambios";

    /// <summary>
    /// Gets the active per-user directory hosting the database, backups, and diagnostic logs.
    /// </summary>
    public string DataDirectoryPath => _backupService?.ActiveDataDirectory ?? string.Empty;

    /// <summary>
    /// Gets a value indicating whether database backup and restore operations are available.
    /// </summary>
    public bool HasBackupService => _backupService != null && _dialogService != null;

    /// <summary>
    /// Gets a value indicating whether database backup and restore buttons can currently be invoked.
    /// </summary>
    public bool CanUseBackupActions => HasBackupService && IsNotBusy;

    /// <summary>
    /// Gets the application version and persistence summary caption.
    /// </summary>
    public string AppVersionText => "StockFlow v1.1.0 · Almacenamiento local";

    /// <summary>
    /// Initializes a new instance of <see cref="SettingsViewModel"/> and loads current settings.
    /// </summary>
    public SettingsViewModel(
        ISettingsService settingsService,
        IExchangeRateService? exchangeRateService = null,
        IDatabaseBackupService? backupService = null,
        IDialogService? dialogService = null,
        IAppLogger? logger = null,
        UserManagementViewModel? userManagement = null,
        ICustomerCreditService? customerCreditService = null,
        IAuthService? authService = null)
    {
        Users = userManagement;
        _settingsService = settingsService;
        _exchangeRateService = exchangeRateService;
        _backupService = backupService;
        _dialogService = dialogService;
        _logger = logger;
        _customerCreditService = customerCreditService;
        _authService = authService;
        _settingsService.SettingsChanged += OnExternalSettingsChanged;
        if (_backupService != null)
            _backupService.DatabaseRestored += CancelPendingOperations;
        LoadData();
    }

    /// <summary>
    /// Cancels pending operations and clears session-scoped user credentials, lists, and status messages.
    /// </summary>
    public void ResetSessionState()
    {
        CancelPendingOperations();
        Users?.ResetSessionState();
        IsOwner = false;
        CreditFinancingStatusMessage = string.Empty;
        IsCreditFinancingError = false;
        StatusMessage = string.Empty;
        IsErrorMessage = false;
    }

    /// <summary>
    /// Cancels any in-flight exchange-rate preview or settings save operation (for example on restore or sign-out).
    /// </summary>
    public void CancelPendingOperations()
    {
        CancelPreviewRequest();
        CancelSaveRequest();
    }

    /// <summary>
    /// Releases pending cancellation tokens and detaches external event subscriptions on shutdown.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        CancelPendingOperations();
        _settingsService.SettingsChanged -= OnExternalSettingsChanged;
        if (_backupService != null)
            _backupService.DatabaseRestored -= CancelPendingOperations;
    }

    private void OnExternalSettingsChanged(AppSettings updated)
    {
        if (IsBusy)
            return;

        _isLoading = true;
        try
        {
            SelectedThemeMode = updated.ThemeMode;
        }
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>
    /// Reloads persisted settings into editable form fields and clears validation/status banners.
    /// </summary>
    public void LoadData()
    {
        CancelPreviewRequest();
        _isLoading = true;
        try
        {
            var settings = _settingsService.GetSettings();
            var normalizedCurrency = CurrencyOptions.Any(c => string.Equals(c.Code, settings.CurrencyCode, StringComparison.OrdinalIgnoreCase))
                ? settings.CurrencyCode.ToUpperInvariant()
                : string.Equals(settings.CurrencyCode, "MXN", StringComparison.OrdinalIgnoreCase)
                    ? "COP"
                    : "USD";

            _savedCurrencyCode = normalizedCurrency;
            BusinessName = settings.BusinessName;
            SelectedCurrencyCode = normalizedCurrency;
            LowStockThresholdText = settings.DefaultLowStockThreshold.ToString(CultureInfo.InvariantCulture);
            SelectedThemeMode = settings.ThemeMode;
            ShippingBaseFeeText = settings.ShippingBaseFee.ToString("0.##", CultureInfo.InvariantCulture);
            ShippingRatePerKmText = settings.ShippingRatePerKm.ToString("0.##", CultureInfo.InvariantCulture);
            ShippingRatePerMinuteText = settings.ShippingRatePerMinute.ToString("0.##", CultureInfo.InvariantCulture);
            EnableCashPayment = settings.IsPaymentMethodEnabled(PaymentMethodType.Cash);
            EnableTransferPayment = settings.IsPaymentMethodEnabled(PaymentMethodType.Transfer);
            EnableCardPayment = settings.IsPaymentMethodEnabled(PaymentMethodType.Card);
            EnableAddiPayment = settings.IsPaymentMethodEnabled(PaymentMethodType.Addi);
            EnableSistecreditoPayment = settings.IsPaymentMethodEnabled(PaymentMethodType.Sistecredito);
            EnableStoreCreditPayment = settings.IsPaymentMethodEnabled(PaymentMethodType.StoreCredit);
            AddiCommissionPercentText = settings.AddiCommissionPercent.ToString("0.##", CultureInfo.InvariantCulture);
            SistecreditoCommissionPercentText = settings.SistecreditoCommissionPercent.ToString("0.##", CultureInfo.InvariantCulture);
            SelectedCreditFeeMode = settings.CreditFeeMode;

            IsOwner = RolePermissions.IsOwnerAuthorized(_authService);
            CreditMonthlyRateText = settings.StoreCreditMonthlyFinancingRatePercent.ToString("0.##", CultureInfo.InvariantCulture);
            CreditMaxLegalAnnualRateText = settings.StoreCreditMaxLegalAnnualRatePercent.ToString("0.##", CultureInfo.InvariantCulture);
            CreditDelinquencyGraceDaysText = settings.StoreCreditDelinquencyGraceDays.ToString(CultureInfo.InvariantCulture);
            SelectedBusinessTimeZoneId = string.IsNullOrWhiteSpace(settings.BusinessTimeZoneId)
                ? AppSettings.DefaultBusinessTimeZoneId
                : settings.BusinessTimeZoneId;
            CreditFinancingStatusMessage = string.Empty;
            IsCreditFinancingError = false;

            BusinessNameError = string.Empty;
            SetPropertyError(nameof(BusinessName), null);
            LowStockThresholdError = string.Empty;
            SetPropertyError(nameof(LowStockThresholdText), null);
            ShippingRatesError = string.Empty;
            SetPropertyError(nameof(ShippingBaseFeeText), null);
            PaymentSettingsError = string.Empty;
            SetPropertyError(nameof(AddiCommissionPercentText), null);
            ExchangeRatePreviewText = string.Empty;
            ClearStatus();
            Users?.LoadData();
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnBusinessNameChanged(string value)
    {
        if (!_isLoading)
            ValidateBusinessName();
    }

    partial void OnLowStockThresholdTextChanged(string value)
    {
        if (!_isLoading)
            ValidateLowStockThreshold();
    }

    partial void OnSelectedCurrencyCodeChanged(string value)
    {
        if (_isLoading)
            return;

        if (string.IsNullOrWhiteSpace(value)
            || string.Equals(value, _savedCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            CancelPreviewRequest();
            ExchangeRatePreviewText = string.Empty;
            return;
        }

        _ = RefreshExchangeRatePreviewAsync(_savedCurrencyCode, value.Trim().ToUpperInvariant());
    }

    private bool CanSaveSettings() => !IsBusy;

    private bool CanRunBackupActions() => HasBackupService && !IsBusy;

    /// <summary>
    /// Owner-only: saves store credit financing rate, legal annual cap, delinquency grace days, and business time zone.
    /// </summary>
    [RelayCommand]
    public void SaveCreditFinancingSettings()
    {
        CreditFinancingStatusMessage = string.Empty;
        IsCreditFinancingError = false;

        if (_customerCreditService == null)
            return;

        if (!TryParseInvariantDecimal(CreditMonthlyRateText, out var monthlyRate) || monthlyRate < 0m)
        {
            IsCreditFinancingError = true;
            CreditFinancingStatusMessage = "Ingrese una tasa mensual numérica válida (mayor o igual a 0%).";
            return;
        }

        if (!TryParseInvariantDecimal(CreditMaxLegalAnnualRateText, out var maxLegalEa) || maxLegalEa < 0m)
        {
            IsCreditFinancingError = true;
            CreditFinancingStatusMessage = "Ingrese un tope legal anual E.A. numérico válido.";
            return;
        }

        if (!int.TryParse(CreditDelinquencyGraceDaysText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var graceDays) || graceDays < 0)
        {
            IsCreditFinancingError = true;
            CreditFinancingStatusMessage = "Los días de gracia por mora deben ser un número entero mayor o igual a cero.";
            return;
        }

        try
        {
            _customerCreditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(
                monthlyRate,
                maxLegalEa,
                graceDays,
                SelectedBusinessTimeZoneId));

            var ea = CreditPricingCalculator.ComputeEquivalentAnnualRatePercent(monthlyRate);
            IsCreditFinancingError = false;
            CreditFinancingStatusMessage = $"Configuración guardada: {monthlyRate:0.##}% mensual ({ea:0.##}% E.A.). Solo aplicará a nuevas ventas a crédito.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            IsCreditFinancingError = true;
            CreditFinancingStatusMessage = ex.Message;
        }
    }

    private static bool TryParseInvariantDecimal(string? raw, out decimal value)
    {
        var normalized = (raw ?? string.Empty).Trim().Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.Number, NumberCulture, out value);
    }

    /// <summary>
    /// Validates and persists all modified preferences into local SQLite storage,
    /// converting catalog prices at the daily exchange rate whenever the currency changed.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveSettings))]
    public async Task SaveSettingsAsync()
    {
        if (IsBusy)
            return;

        ClearStatus();
        ValidateBusinessName();
        ValidateLowStockThreshold();
        ValidateShippingRates();
        ValidatePaymentSettings();

        if (HasErrors
            || !TryParseNonNegativeInt(LowStockThresholdText, out var threshold)
            || !TryParseNonNegativeDecimal(ShippingBaseFeeText, out var baseFee)
            || !TryParseNonNegativeDecimal(ShippingRatePerKmText, out var perKm)
            || !TryParseNonNegativeDecimal(ShippingRatePerMinuteText, out var perMin)
            || !TryParseCommissionPercent(AddiCommissionPercentText, out var addiCommission)
            || !TryParseCommissionPercent(SistecreditoCommissionPercentText, out var sistecreditoCommission))
        {
            return;
        }

        var enabledMethodsCsv = BuildEnabledPaymentMethodsCsv();
        var targetCurrency = (SelectedCurrencyCode ?? string.Empty).Trim().ToUpperInvariant();
        var currencyChanged = !string.Equals(targetCurrency, _savedCurrencyCode, StringComparison.OrdinalIgnoreCase);

        CancelPreviewRequest();
        CancelSaveRequest();
        var saveCts = new CancellationTokenSource();
        _saveCts = saveCts;
        IsBusy = true;
        try
        {
            var allowFallbackRate = false;
            if (currencyChanged && _exchangeRateService != null)
            {
                var previewQuote = await _exchangeRateService.GetExchangeRateAsync(
                    _savedCurrencyCode,
                    targetCurrency,
                    saveCts.Token);

                if (saveCts.IsCancellationRequested)
                    return;

                if (previewQuote.IsFallback)
                {
                    var confirmed = _dialogService?.Confirm(
                        $"No hay conexión para obtener la tasa oficial del día ({previewQuote.FromCurrency} a {previewQuote.ToCurrency}).\n\nSe usará la tasa de referencia local: 1 {previewQuote.FromCurrency} = {FormatRate(previewQuote.Rate)} {previewQuote.ToCurrency}.\n\n¿Desea convertir los precios del catálogo con esta tasa de referencia?",
                        "Confirmar tasa de referencia sin conexión") ?? false;

                    if (!confirmed)
                    {
                        SetErrorStatus("Cambio de moneda cancelado. No se aplicó la tasa de referencia sin conexión.");
                        return;
                    }

                    allowFallbackRate = true;
                }
            }

            var result = await _settingsService.UpdateSettingsAsync(
                BusinessName,
                targetCurrency,
                threshold,
                SelectedThemeMode,
                cancellationToken: saveCts.Token,
                shippingBaseFee: baseFee,
                shippingRatePerKm: perKm,
                shippingRatePerMinute: perMin,
                enabledPaymentMethods: enabledMethodsCsv,
                addiCommissionPercent: addiCommission,
                sistecreditoCommissionPercent: sistecreditoCommission,
                creditFeeMode: SelectedCreditFeeMode,
                allowFallbackRate: allowFallbackRate);

            if (saveCts.IsCancellationRequested)
                return;

            _savedCurrencyCode = result.Settings.CurrencyCode;
            _isLoading = true;
            try
            {
                SelectedThemeMode = result.Settings.ThemeMode;
            }
            finally
            {
                _isLoading = false;
            }

            ShippingBaseFeeText = result.Settings.ShippingBaseFee.ToString("0.##", CultureInfo.InvariantCulture);
            ShippingRatePerKmText = result.Settings.ShippingRatePerKm.ToString("0.##", CultureInfo.InvariantCulture);
            ShippingRatePerMinuteText = result.Settings.ShippingRatePerMinute.ToString("0.##", CultureInfo.InvariantCulture);
            ExchangeRatePreviewText = string.Empty;

            if (result.CurrencyConverted && result.AppliedQuote != null)
            {
                var quote = result.AppliedQuote;
                var rateText = FormatRate(quote.Rate);
                var countText = result.ConvertedProductsCount == 1
                    ? "1 producto"
                    : $"{result.ConvertedProductsCount} productos";

                var message = quote.IsFallback
                    ? $"Ajustes guardados. Sin conexión: se actualizaron {countText} de {quote.FromCurrency} a {quote.ToCurrency} con tasa de referencia (1 {quote.FromCurrency} = {rateText} {quote.ToCurrency})."
                    : $"Ajustes guardados. Se actualizaron {countText} de {quote.FromCurrency} a {quote.ToCurrency} con tasa del día (1 {quote.FromCurrency} = {rateText} {quote.ToCurrency}).";

                SetSuccessStatus(message);
            }
            else
            {
                SetSuccessStatus("Ajustes guardados correctamente.");
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by database restore or session sign-out.
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException or IOException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex is OverflowException
                ? "La tasa de cambio excede el rango seguro y se canceló la conversión para proteger los precios."
                : ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_saveCts, saveCts))
            {
                _saveCts = null;
                IsBusy = false;
            }

            saveCts.Dispose();
        }
    }

    /// <summary>
    /// Resets the Addi and Sistecrédito percentage inputs to current Colombia market reference values (6% / 5%).
    /// </summary>
    [RelayCommand]
    public void RestoreDefaultCreditRates()
    {
        AddiCommissionPercentText = PaymentMethodCatalog.DefaultAddiCommissionPercent.ToString("0.##", CultureInfo.InvariantCulture);
        SistecreditoCommissionPercentText = PaymentMethodCatalog.DefaultSistecreditoCommissionPercent.ToString("0.##", CultureInfo.InvariantCulture);
        ValidatePaymentSettings();
    }

    /// <summary>
    /// Prompts for a destination file and writes a verified SQLite backup copy.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRunBackupActions))]
    public void CreateBackup()
    {
        if (IsBusy)
            return;

        ClearStatus();
        if (_backupService == null || _dialogService == null)
        {
            SetErrorStatus("El servicio de copias de seguridad no está disponible.");
            return;
        }

        var destinationPath = _dialogService.ShowSaveFileDialog(
            $"StockFlow_Respaldo_{DateTime.Now:yyyyMMdd_HHmm}.db",
            "Base de datos SQLite (*.db)|*.db");

        if (string.IsNullOrWhiteSpace(destinationPath))
            return;

        try
        {
            _backupService.CreateBackup(destinationPath);
            SetSuccessStatus("Copia de seguridad creada correctamente.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
        {
            _logger?.Error("Error al crear copia de seguridad desde Ajustes.", ex);
            SetErrorStatus($"No se pudo crear la copia de seguridad: {ex.Message}");
        }
    }

    /// <summary>
    /// Prompts for a SQLite backup file, requests confirmation, and restores it after creating a pre-restore safety copy.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRunBackupActions))]
    public void RestoreBackup()
    {
        if (IsBusy)
            return;

        ClearStatus();
        if (_backupService == null || _dialogService == null)
        {
            SetErrorStatus("El servicio de copias de seguridad no está disponible.");
            return;
        }

        var sourcePath = _dialogService.ShowOpenFileDialog("Base de datos SQLite (*.db;*.sqlite)|*.db;*.sqlite");
        if (string.IsNullOrWhiteSpace(sourcePath))
            return;

        if (!_dialogService.Confirm(
            "Se reemplazarán los datos actuales por los de la copia seleccionada. Se guardará automáticamente un respaldo previo antes de restaurar.",
            "¿Restaurar copia de seguridad?"))
        {
            return;
        }

        CancelPreviewRequest();
        try
        {
            _backupService.RestoreBackup(sourcePath);
            LoadData();
            SetSuccessStatus("Copia de seguridad restaurada correctamente.");
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
        {
            _logger?.Error("Error al restaurar copia de seguridad desde Ajustes.", ex);
            SetErrorStatus($"No se pudo restaurar la copia de seguridad: {ex.Message}");
        }
    }

    private async Task RefreshExchangeRatePreviewAsync(string fromCurrency, string toCurrency)
    {
        CancelPreviewRequest();

        if (_exchangeRateService == null)
        {
            ExchangeRatePreviewText = $"Al guardar se cambiará la moneda de {fromCurrency} a {toCurrency}.";
            return;
        }

        var cts = new CancellationTokenSource();
        _previewCts = cts;
        ExchangeRatePreviewText = $"Consultando tasa de cambio del día ({fromCurrency} → {toCurrency})...";

        try
        {
            var quote = await _exchangeRateService.GetExchangeRateAsync(fromCurrency, toCurrency, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            var rateText = FormatRate(quote.Rate);
            ExchangeRatePreviewText = quote.IsFallback
                ? $"Sin conexión — tasa de referencia: 1 {quote.FromCurrency} = {rateText} {quote.ToCurrency}. Al guardar se convertirán los precios del inventario."
                : $"Tasa del día ({quote.RateDate:dd/MM/yyyy}): 1 {quote.FromCurrency} = {rateText} {quote.ToCurrency}. Al guardar se convertirán los precios del inventario.";
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer currency selection or save action.
        }
        catch (Exception)
        {
            if (!cts.IsCancellationRequested)
            {
                ExchangeRatePreviewText = $"Al guardar se consultará la tasa del día para convertir precios de {fromCurrency} a {toCurrency}.";
            }
        }
    }

    private void CancelPreviewRequest()
    {
        if (_previewCts == null)
            return;

        _previewCts.Cancel();
        _previewCts.Dispose();
        _previewCts = null;
    }

    private void CancelSaveRequest()
    {
        var cts = _saveCts;
        if (cts == null)
            return;

        _saveCts = null;
        IsBusy = false;
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed in SaveSettingsAsync finally.
        }
    }

    private static string FormatRate(decimal rate)
    {
        return rate >= 1m
            ? rate.ToString("#,##0.00", NumberCulture)
            : rate.ToString("0.######", NumberCulture);
    }

    private void ValidateBusinessName()
    {
        var error = string.IsNullOrWhiteSpace(BusinessName)
            ? "El nombre del negocio o almacén es obligatorio."
            : string.Empty;

        BusinessNameError = error;
        SetPropertyError(nameof(BusinessName), error);
    }

    private void ValidateLowStockThreshold()
    {
        var error = TryParseNonNegativeInt(LowStockThresholdText, out _)
            ? string.Empty
            : "Ingrese un umbral entero mayor o igual a 0.";

        LowStockThresholdError = error;
        SetPropertyError(nameof(LowStockThresholdText), error);
    }

    private void ValidateShippingRates()
    {
        var valid = TryParseNonNegativeDecimal(ShippingBaseFeeText, out _)
            && TryParseNonNegativeDecimal(ShippingRatePerKmText, out _)
            && TryParseNonNegativeDecimal(ShippingRatePerMinuteText, out _);

        var error = valid ? string.Empty : "Las tarifas de envío (base, km y minuto) deben ser valores numéricos mayores o iguales a 0.";
        ShippingRatesError = error;
        SetPropertyError(nameof(ShippingBaseFeeText), error);
    }

    private void ValidatePaymentSettings()
    {
        string error;
        if (string.IsNullOrWhiteSpace(BuildEnabledPaymentMethodsCsv()))
        {
            error = "Debe mantener al menos un medio de pago habilitado.";
        }
        else if (!TryParseCommissionPercent(AddiCommissionPercentText, out _)
            || !TryParseCommissionPercent(SistecreditoCommissionPercentText, out _))
        {
            error = "Las comisiones de Addi y Sistecrédito deben ser porcentajes válidos entre 0 y 100.";
        }
        else
        {
            error = string.Empty;
        }

        PaymentSettingsError = error;
        SetPropertyError(nameof(AddiCommissionPercentText), error);
    }

    private string BuildEnabledPaymentMethodsCsv()
    {
        var selected = new List<PaymentMethodType>();
        if (EnableCashPayment) selected.Add(PaymentMethodType.Cash);
        if (EnableTransferPayment) selected.Add(PaymentMethodType.Transfer);
        if (EnableCardPayment) selected.Add(PaymentMethodType.Card);
        if (EnableAddiPayment) selected.Add(PaymentMethodType.Addi);
        if (EnableSistecreditoPayment) selected.Add(PaymentMethodType.Sistecredito);
        if (EnableStoreCreditPayment) selected.Add(PaymentMethodType.StoreCredit);
        return PaymentMethodCatalog.SerializeEnabledMethods(selected);
    }

    private static bool TryParseCommissionPercent(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var normalized = text.Trim().Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
            && value >= 0m
            && value <= 100m;
    }

    private static bool TryParseNonNegativeDecimal(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        return MonetaryInputParser.TryParseNonNegative(text, null, out value);
    }

    private static bool TryParseNonNegativeInt(string? text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value >= 0;
    }

    private void ClearStatus()
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;
    }

    private void SetSuccessStatus(string message)
    {
        IsErrorMessage = false;
        StatusMessage = message;
    }

    private void SetErrorStatus(string message)
    {
        IsErrorMessage = true;
        StatusMessage = message;
    }
}
