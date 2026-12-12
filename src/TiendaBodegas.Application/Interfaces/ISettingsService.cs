using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for reading, validating, and updating persisted system preferences.
/// </summary>
public interface ISettingsService
{
    /// <summary>
    /// Raised whenever application preferences are updated and saved.
    /// </summary>
    event Action<AppSettings>? SettingsChanged;

    /// <summary>
    /// Retrieves the current persisted application settings.
    /// </summary>
    AppSettings GetSettings();

    /// <summary>
    /// Persists only the visual theme preference (Light, Dark, or System) without altering business settings.
    /// Allowed pre-login and for any signed-in user role.
    /// </summary>
    AppSettings UpdateThemeMode(string themeMode);

    /// <summary>
    /// Validates, persists, and broadcasts updated application preferences synchronously without currency conversion.
    /// </summary>
    AppSettings UpdateSettings(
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
        CreditFeeMode? creditFeeMode = null);

    /// <summary>
    /// Validates and persists preferences, converting catalog prices at the daily exchange rate
    /// whenever <paramref name="currencyCode"/> differs from the previously persisted currency.
    /// Rejects offline fallback rates unless <paramref name="allowFallbackRate"/> is explicitly confirmed.
    /// </summary>
    Task<SettingsUpdateResult> UpdateSettingsAsync(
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
        CreditFeeMode? creditFeeMode = null,
        bool allowFallbackRate = false);
}

