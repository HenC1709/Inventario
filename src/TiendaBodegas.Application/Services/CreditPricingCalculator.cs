using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Calculated financial breakdown for an authorized store credit sale.
/// Credit line consumption always equals <see cref="TotalFinanced"/> (subtotal plus financing amount).
/// </summary>
public readonly record struct CreditFinancingCalculation(
    decimal Subtotal,
    decimal MonthlyRatePercent,
    decimal AppliedFinancingPercent,
    decimal FinancingAmount,
    decimal TotalFinanced,
    decimal EstimatedInstallmentAmount,
    decimal EquivalentAnnualRatePercent);

/// <summary>
/// Pure financial calculation, legal-cap validation, and business-timezone helper for authorized store credit lines.
/// </summary>
public static class CreditPricingCalculator
{
    private const decimal LegalCapTolerancePercent = 0.01m;

    /// <summary>
    /// Converts a monthly rate percentage (e.g. 2.0%) into its equivalent effective annual rate percentage (E.A.).
    /// </summary>
    public static decimal ComputeEquivalentAnnualRatePercent(decimal monthlyRatePercent)
    {
        if (monthlyRatePercent <= 0m)
            return 0m;

        var monthlyFraction = (double)(monthlyRatePercent / 100m);
        var ea = (Math.Pow(1.0 + monthlyFraction, 12.0) - 1.0) * 100.0;
        return Math.Round((decimal)ea, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Computes the maximum monthly rate percentage whose equivalent E.A. does not exceed <paramref name="maxAnnualRatePercent"/>.
    /// </summary>
    public static decimal ComputeMaxMonthlyRatePercent(decimal maxAnnualRatePercent)
    {
        if (maxAnnualRatePercent <= 0m)
            return 0m;

        var annualFraction = (double)(maxAnnualRatePercent / 100m);
        var monthly = (Math.Pow(1.0 + annualFraction, 1.0 / 12.0) - 1.0) * 100.0;
        return Math.Floor((decimal)monthly * 100m) / 100m;
    }

    /// <summary>
    /// Validates that <paramref name="monthlyRatePercent"/> is non-negative and within <paramref name="maxLegalAnnualRatePercent"/>.
    /// </summary>
    public static void ValidateMonthlyRateAgainstLegalCap(decimal monthlyRatePercent, decimal maxLegalAnnualRatePercent)
    {
        if (monthlyRatePercent < 0m)
            throw new ArgumentOutOfRangeException(nameof(monthlyRatePercent), "La tasa mensual de financiación no puede ser negativa.");

        if (maxLegalAnnualRatePercent < 0m || maxLegalAnnualRatePercent > 200m)
            throw new ArgumentOutOfRangeException(nameof(maxLegalAnnualRatePercent), "El tope legal anual E.A. debe estar entre 0% y 200%.");

        var ea = ComputeEquivalentAnnualRatePercent(monthlyRatePercent);
        if (ea > maxLegalAnnualRatePercent + LegalCapTolerancePercent)
        {
            var maxMonthly = ComputeMaxMonthlyRatePercent(maxLegalAnnualRatePercent);
            throw new ArgumentOutOfRangeException(
                nameof(monthlyRatePercent),
                $"La tasa mensual de {monthlyRatePercent:0.##}% equivale a {ea:0.##}% E.A. y supera el tope legal configurado ({maxLegalAnnualRatePercent:0.##}% E.A., máximo mensual {maxMonthly:0.##}%).");
        }
    }

    /// <summary>
    /// Calculates subtotal, financing amount, total financed (credit consumption), and estimated installment
    /// using the owner-configured monthly financing rate proportionally to the selected installment term.
    /// </summary>
    public static CreditFinancingCalculation Calculate(
        decimal subtotal,
        decimal monthlyRatePercent,
        int installmentCount,
        InstallmentFrequency frequency,
        string currencyCode)
    {
        if (subtotal < 0m)
            throw new ArgumentOutOfRangeException(nameof(subtotal), "El subtotal no puede ser negativo.");

        if (monthlyRatePercent < 0m)
            throw new ArgumentOutOfRangeException(nameof(monthlyRatePercent), "La tasa de financiación no puede ser negativa.");

        InstallmentScheduleCatalog.Validate(installmentCount, frequency);

        var normalizedCurrency = CurrencyFormatter.NormalizeCurrencyCode(currencyCode);
        var normalizedSubtotal = PaymentMethodCatalog.NormalizeMonetaryAmount(subtotal, normalizedCurrency);
        var monthsEquivalent = frequency == InstallmentFrequency.Biweekly
            ? installmentCount / 2m
            : installmentCount;

        var appliedPercent = Math.Round(monthlyRatePercent * monthsEquivalent, 4, MidpointRounding.AwayFromZero);
        var rawFinancing = normalizedSubtotal * (appliedPercent / 100m);
        var financingAmount = PaymentMethodCatalog.NormalizeMonetaryAmount(rawFinancing, normalizedCurrency);
        var totalFinanced = normalizedSubtotal + financingAmount;
        var installment = installmentCount > 0
            ? PaymentMethodCatalog.NormalizeMonetaryAmount(totalFinanced / installmentCount, normalizedCurrency)
            : totalFinanced;

        return new CreditFinancingCalculation(
            Subtotal: normalizedSubtotal,
            MonthlyRatePercent: monthlyRatePercent,
            AppliedFinancingPercent: appliedPercent,
            FinancingAmount: financingAmount,
            TotalFinanced: totalFinanced,
            EstimatedInstallmentAmount: installment,
            EquivalentAnnualRatePercent: ComputeEquivalentAnnualRatePercent(monthlyRatePercent));
    }

    /// <summary>
    /// Builds the installment payment schedule dates and per-installment amounts from <paramref name="businessStartDate"/>
    /// using <see cref="InstallmentScheduleCatalog.CalculateDueDate"/> so the UI never duplicates financial math.
    /// </summary>
    public static IReadOnlyList<DTOs.CreditSaleInstallmentDto> BuildInstallmentSchedule(
        DateTime businessStartDate,
        decimal totalFinanced,
        int installmentCount,
        InstallmentFrequency frequency,
        string currencyCode)
    {
        InstallmentScheduleCatalog.Validate(installmentCount, frequency);

        var normalizedCurrency = CurrencyFormatter.NormalizeCurrencyCode(currencyCode);
        var normalizedTotal = PaymentMethodCatalog.NormalizeMonetaryAmount(Math.Max(0m, totalFinanced), normalizedCurrency);
        var baseInstallment = installmentCount > 0
            ? PaymentMethodCatalog.NormalizeMonetaryAmount(normalizedTotal / installmentCount, normalizedCurrency)
            : normalizedTotal;

        var schedule = new List<DTOs.CreditSaleInstallmentDto>(installmentCount);
        var accumulated = 0m;

        for (var i = 1; i <= installmentCount; i++)
        {
            var dueDate = InstallmentScheduleCatalog.CalculateDueDate(businessStartDate, i, frequency);
            decimal amount;
            if (normalizedTotal <= 0m)
            {
                amount = 0m;
            }
            else if (i == installmentCount)
            {
                amount = Math.Max(0m, normalizedTotal - accumulated);
            }
            else
            {
                amount = baseInstallment;
                accumulated += amount;
            }

            schedule.Add(new DTOs.CreditSaleInstallmentDto(i, dueDate, amount, normalizedCurrency));
        }

        return schedule;
    }

    /// <summary>
    /// Resolves the current calendar date in the business's configured time zone (with Windows/IANA fallback).
    /// </summary>
    public static DateTime ResolveBusinessDate(string? businessTimeZoneId, DateTime utcNow)
    {
        var utc = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        var tz = ResolveTimeZone(businessTimeZoneId);
        return TimeZoneInfo.ConvertTimeFromUtc(utc, tz).Date;
    }

    /// <summary>
    /// Resolves a <see cref="TimeZoneInfo"/> from an IANA or Windows time zone ID, falling back to Colombia or local time.
    /// </summary>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        var candidate = string.IsNullOrWhiteSpace(timeZoneId)
            ? AppSettings.DefaultBusinessTimeZoneId
            : timeZoneId.Trim();

        if (TryFindTimeZone(candidate, out var resolved))
            return resolved;

        if (string.Equals(candidate, "America/Bogota", StringComparison.OrdinalIgnoreCase)
            && TryFindTimeZone("SA Pacific Standard Time", out var bogotaWindows))
        {
            return bogotaWindows;
        }

        if (TryFindTimeZone("SA Pacific Standard Time", out var defaultBogota))
            return defaultBogota;

        return TimeZoneInfo.Local;
    }

    private static bool TryFindTimeZone(string id, out TimeZoneInfo tz)
    {
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            tz = TimeZoneInfo.Local;
            return false;
        }
    }
}
