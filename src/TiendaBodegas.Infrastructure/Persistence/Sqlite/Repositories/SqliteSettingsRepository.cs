using System.Globalization;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository implementation for singleton <see cref="AppSettings"/> preferences.
/// </summary>
public class SqliteSettingsRepository : ISettingsRepository
{
    private readonly SqliteDataContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteSettingsRepository"/>.
    /// </summary>
    public SqliteSettingsRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public AppSettings Get()
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT BusinessName, CurrencyCode, DefaultLowStockThreshold, ThemeMode,
                   ShippingBaseFee, ShippingRatePerKm, ShippingRatePerMinute,
                   EnabledPaymentMethods, AddiCommissionPercent, SistecreditoCommissionPercent, CreditFeeMode,
                   StoreCreditMonthlyFinancingRatePercent, StoreCreditMaxLegalAnnualRatePercent,
                   StoreCreditDelinquencyGraceDays, BusinessTimeZoneId
            FROM Settings
            WHERE Id = 1;
            """;

        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return new AppSettings();

        return new AppSettings(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetString(3),
            decimal.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
            decimal.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
            decimal.Parse(reader.GetString(6), CultureInfo.InvariantCulture),
            reader.GetString(7),
            decimal.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
            decimal.Parse(reader.GetString(9), CultureInfo.InvariantCulture),
            (CreditFeeMode)reader.GetInt32(10),
            reader.FieldCount > 11 && !reader.IsDBNull(11) ? decimal.Parse(reader.GetString(11), CultureInfo.InvariantCulture) : 0m,
            reader.FieldCount > 12 && !reader.IsDBNull(12) ? decimal.Parse(reader.GetString(12), CultureInfo.InvariantCulture) : AppSettings.DefaultMaxLegalAnnualRatePercent,
            reader.FieldCount > 13 && !reader.IsDBNull(13) ? reader.GetInt32(13) : 0,
            reader.FieldCount > 14 && !reader.IsDBNull(14) ? reader.GetString(14) : AppSettings.DefaultBusinessTimeZoneId);
    }

    /// <inheritdoc />
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO Settings (
                Id, BusinessName, CurrencyCode, DefaultLowStockThreshold, ThemeMode,
                ShippingBaseFee, ShippingRatePerKm, ShippingRatePerMinute,
                EnabledPaymentMethods, AddiCommissionPercent, SistecreditoCommissionPercent, CreditFeeMode,
                StoreCreditMonthlyFinancingRatePercent, StoreCreditMaxLegalAnnualRatePercent,
                StoreCreditDelinquencyGraceDays, BusinessTimeZoneId
            )
            VALUES (
                1, @BusinessName, @CurrencyCode, @DefaultLowStockThreshold, @ThemeMode,
                @ShippingBaseFee, @ShippingRatePerKm, @ShippingRatePerMinute,
                @EnabledPaymentMethods, @AddiCommissionPercent, @SistecreditoCommissionPercent, @CreditFeeMode,
                @StoreCreditMonthlyFinancingRatePercent, @StoreCreditMaxLegalAnnualRatePercent,
                @StoreCreditDelinquencyGraceDays, @BusinessTimeZoneId
            )
            ON CONFLICT(Id) DO UPDATE SET
                BusinessName = excluded.BusinessName,
                CurrencyCode = excluded.CurrencyCode,
                DefaultLowStockThreshold = excluded.DefaultLowStockThreshold,
                ThemeMode = excluded.ThemeMode,
                ShippingBaseFee = excluded.ShippingBaseFee,
                ShippingRatePerKm = excluded.ShippingRatePerKm,
                ShippingRatePerMinute = excluded.ShippingRatePerMinute,
                EnabledPaymentMethods = excluded.EnabledPaymentMethods,
                AddiCommissionPercent = excluded.AddiCommissionPercent,
                SistecreditoCommissionPercent = excluded.SistecreditoCommissionPercent,
                CreditFeeMode = excluded.CreditFeeMode,
                StoreCreditMonthlyFinancingRatePercent = excluded.StoreCreditMonthlyFinancingRatePercent,
                StoreCreditMaxLegalAnnualRatePercent = excluded.StoreCreditMaxLegalAnnualRatePercent,
                StoreCreditDelinquencyGraceDays = excluded.StoreCreditDelinquencyGraceDays,
                BusinessTimeZoneId = excluded.BusinessTimeZoneId;
            """;
        command.Parameters.AddWithValue("@BusinessName", settings.BusinessName);
        command.Parameters.AddWithValue("@CurrencyCode", settings.CurrencyCode);
        command.Parameters.AddWithValue("@DefaultLowStockThreshold", settings.DefaultLowStockThreshold);
        command.Parameters.AddWithValue("@ThemeMode", settings.ThemeMode);
        command.Parameters.AddWithValue("@ShippingBaseFee", settings.ShippingBaseFee.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ShippingRatePerKm", settings.ShippingRatePerKm.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ShippingRatePerMinute", settings.ShippingRatePerMinute.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@EnabledPaymentMethods", settings.EnabledPaymentMethods);
        command.Parameters.AddWithValue("@AddiCommissionPercent", settings.AddiCommissionPercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@SistecreditoCommissionPercent", settings.SistecreditoCommissionPercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CreditFeeMode", (int)settings.CreditFeeMode);
        command.Parameters.AddWithValue("@StoreCreditMonthlyFinancingRatePercent", settings.StoreCreditMonthlyFinancingRatePercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@StoreCreditMaxLegalAnnualRatePercent", settings.StoreCreditMaxLegalAnnualRatePercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@StoreCreditDelinquencyGraceDays", settings.StoreCreditDelinquencyGraceDays);
        command.Parameters.AddWithValue("@BusinessTimeZoneId", settings.BusinessTimeZoneId);
        command.ExecuteNonQuery();
    }
}

