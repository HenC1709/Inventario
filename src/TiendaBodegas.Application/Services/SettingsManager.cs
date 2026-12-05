using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Application service enforcing validation rules, currency price conversion, and persistence for <see cref="AppSettings"/>.
/// </summary>
public class SettingsManager : ISettingsService
{
    private static readonly HashSet<string> SupportedCurrencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "USD",
        "COP",
        "EUR"
    };

    private readonly ISettingsRepository _settingsRepository;
    private readonly IProductRepository? _productRepository;
    private readonly IExchangeRateService? _exchangeRateService;
    private readonly IUnitOfWork? _unitOfWork;

    /// <summary>
    /// Raised whenever settings are persisted successfully.
    /// </summary>
    public event Action<AppSettings>? SettingsChanged;

    /// <summary>
    /// Initializes a new instance of <see cref="SettingsManager"/>.
    /// </summary>
    public SettingsManager(
        ISettingsRepository settingsRepository,
        IProductRepository? productRepository = null,
        IExchangeRateService? exchangeRateService = null,
        IUnitOfWork? unitOfWork = null)
    {
        _settingsRepository = settingsRepository;
        _productRepository = productRepository;
        _exchangeRateService = exchangeRateService;
        _unitOfWork = unitOfWork;
    }

    /// <summary>
    /// Retrieves the current application settings.
    /// </summary>
    public AppSettings GetSettings() => _settingsRepository.Get();

    /// <summary>
    /// Validates preference inputs, persists them via <see cref="ISettingsRepository"/>, and notifies listeners.
    /// </summary>
    public AppSettings UpdateSettings(
        string businessName,
        string currencyCode,
        int defaultLowStockThreshold,
        string? themeMode = null,
        decimal? shippingBaseFee = null,
        decimal? shippingRatePerKm = null,
        decimal? shippingRatePerMinute = null,
        string? enabledPaymentMethods = null,
        decimal? addiCommissionPercent = null,
        decimal? sistecreditoCommissionPercent = null,
        CreditFeeMode? creditFeeMode = null)
    {
        ValidateInputs(
            businessName,
            currencyCode,
            defaultLowStockThreshold,
            themeMode,
            shippingBaseFee,
            shippingRatePerKm,
            shippingRatePerMinute,
            enabledPaymentMethods,
            addiCommissionPercent,
            sistecreditoCommissionPercent);

        var settings = _settingsRepository.Get();
        settings.Update(
            businessName,
            currencyCode,
            defaultLowStockThreshold,
            themeMode,
            shippingBaseFee,
            shippingRatePerKm,
            shippingRatePerMinute,
            enabledPaymentMethods,
            addiCommissionPercent,
            sistecreditoCommissionPercent,
            creditFeeMode);
        _settingsRepository.Save(settings);

        SettingsChanged?.Invoke(settings);
        return settings;
    }

    /// <summary>
    /// Validates preference inputs, converts all catalog product prices at the daily exchange rate when the currency changes,
    /// persists updates atomically, and notifies subscribed components.
    /// </summary>
    public async Task<SettingsUpdateResult> UpdateSettingsAsync(
        string businessName,
        string currencyCode,
        int defaultLowStockThreshold,
        string? themeMode = null,
        CancellationToken cancellationToken = default,
        decimal? shippingBaseFee = null,
        decimal? shippingRatePerKm = null,
        decimal? shippingRatePerMinute = null,
        string? enabledPaymentMethods = null,
        decimal? addiCommissionPercent = null,
        decimal? sistecreditoCommissionPercent = null,
        CreditFeeMode? creditFeeMode = null)
    {
        ValidateInputs(
            businessName,
            currencyCode,
            defaultLowStockThreshold,
            themeMode,
            shippingBaseFee,
            shippingRatePerKm,
            shippingRatePerMinute,
            enabledPaymentMethods,
            addiCommissionPercent,
            sistecreditoCommissionPercent);

        var initialSettings = _settingsRepository.Get();
        var previousCurrency = initialSettings.CurrencyCode.Trim().ToUpperInvariant();
        var targetCurrency = currencyCode.Trim().ToUpperInvariant();
        var currencyChanged = !string.Equals(previousCurrency, targetCurrency, StringComparison.OrdinalIgnoreCase);

        ExchangeRateQuote? appliedQuote = null;
        if (currencyChanged && _exchangeRateService != null)
        {
            appliedQuote = await _exchangeRateService.GetExchangeRateAsync(
                previousCurrency,
                targetCurrency,
                cancellationToken);
        }

        // Persist catalog price conversions and settings together inside a single transaction after network I/O finishes.
        var result = ExecuteInTransaction(() =>
        {
            var settings = _settingsRepository.Get();
            var currentCurrency = settings.CurrencyCode.Trim().ToUpperInvariant();
            if (currencyChanged && !string.Equals(currentCurrency, previousCurrency, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "La moneda base cambió mientras se consultaba la tasa de cambio. Intente guardar nuevamente.");
            }

            var convertedProductsCount = 0;
            if (currencyChanged && appliedQuote != null && _productRepository != null)
            {
                var decimalPlaces = string.Equals(targetCurrency, "COP", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
                var products = _productRepository.GetAll().ToList();
                foreach (var product in products)
                {
                    product.ConvertPrices(appliedQuote.Rate, decimalPlaces);
                }

                _productRepository.UpdateRange(products);
                convertedProductsCount = products.Count;
            }

            settings.Update(
                businessName,
                targetCurrency,
                defaultLowStockThreshold,
                themeMode,
                shippingBaseFee,
                shippingRatePerKm,
                shippingRatePerMinute,
                enabledPaymentMethods,
                addiCommissionPercent,
                sistecreditoCommissionPercent,
                creditFeeMode);
            _settingsRepository.Save(settings);

            return new SettingsUpdateResult(
                settings,
                CurrencyConverted: currencyChanged && appliedQuote != null,
                AppliedQuote: appliedQuote,
                ConvertedProductsCount: convertedProductsCount);
        });

        SettingsChanged?.Invoke(result.Settings);
        return result;
    }

    private T ExecuteInTransaction<T>(Func<T> work) =>
        _unitOfWork != null ? _unitOfWork.ExecuteInTransaction(work) : work();

    private static void ValidateInputs(
        string businessName,
        string currencyCode,
        int defaultLowStockThreshold,
        string? themeMode = null,
        decimal? shippingBaseFee = null,
        decimal? shippingRatePerKm = null,
        decimal? shippingRatePerMinute = null,
        string? enabledPaymentMethods = null,
        decimal? addiCommissionPercent = null,
        decimal? sistecreditoCommissionPercent = null)
    {
        if (themeMode != null && !ThemeModes.IsValid(themeMode.Trim()))
            throw new ArgumentException("El tema seleccionado no es válido.", nameof(themeMode));

        if (string.IsNullOrWhiteSpace(businessName))
            throw new ArgumentException("El nombre del negocio o almacén es obligatorio.", nameof(businessName));

        if (string.IsNullOrWhiteSpace(currencyCode) || !SupportedCurrencies.Contains(currencyCode.Trim()))
            throw new ArgumentException("La moneda seleccionada no es válida.", nameof(currencyCode));

        if (defaultLowStockThreshold < 0)
            throw new ArgumentOutOfRangeException(nameof(defaultLowStockThreshold), "El umbral de bajo stock no puede ser negativo.");

        if (shippingBaseFee is < 0m || shippingRatePerKm is < 0m || shippingRatePerMinute is < 0m)
            throw new ArgumentOutOfRangeException(nameof(shippingBaseFee), "Las tarifas de envío no pueden ser negativas.");

        if (enabledPaymentMethods != null)
        {
            var validTokens = enabledPaymentMethods
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(t => Enum.TryParse<PaymentMethodType>(t, ignoreCase: true, out _));

            if (!validTokens)
                throw new ArgumentException("Debe mantener al menos un medio de pago habilitado.", nameof(enabledPaymentMethods));
        }

        if (addiCommissionPercent is < 0m or > 100m)
            throw new ArgumentOutOfRangeException(nameof(addiCommissionPercent), "La comisión de Addi debe estar entre 0% y 100%.");

        if (sistecreditoCommissionPercent is < 0m or > 100m)
            throw new ArgumentOutOfRangeException(nameof(sistecreditoCommissionPercent), "La comisión de Sistecrédito debe estar entre 0% y 100%.");
    }
}

