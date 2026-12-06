namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Supported installment cadences for internal store credit accounts.
/// </summary>
public enum InstallmentFrequency
{
    /// <summary>Monthly installments (1 to 12).</summary>
    Monthly = 0,

    /// <summary>Biweekly installments every 15 days (1 to 24).</summary>
    Biweekly = 1
}

/// <summary>
/// Domain rules and formatting helpers for store credit deferred installment plans.
/// </summary>
public static class InstallmentScheduleCatalog
{
    /// <summary>Maximum allowed number of monthly installments.</summary>
    public const int MaxMonthlyInstallments = 12;

    /// <summary>Maximum allowed number of biweekly installments.</summary>
    public const int MaxBiweeklyInstallments = 24;

    /// <summary>Returns the maximum allowed installment count for the given frequency.</summary>
    public static int GetMaxInstallments(InstallmentFrequency frequency) => frequency switch
    {
        InstallmentFrequency.Monthly => MaxMonthlyInstallments,
        InstallmentFrequency.Biweekly => MaxBiweeklyInstallments,
        _ => throw new ArgumentOutOfRangeException(nameof(frequency), "La frecuencia de cuotas debe ser Mensual o Quincenal.")
    };

    /// <summary>Returns the concise Spanish cadence label.</summary>
    public static string GetLabel(InstallmentFrequency frequency) => frequency switch
    {
        InstallmentFrequency.Monthly => "Mensual",
        InstallmentFrequency.Biweekly => "Quincenal",
        _ => "Mensual"
    };

    /// <summary>Returns the Spanish dropdown option label including the installment cap.</summary>
    public static string GetDropdownLabel(InstallmentFrequency frequency) => frequency switch
    {
        InstallmentFrequency.Monthly => "Mensual (máx. 12)",
        InstallmentFrequency.Biweekly => "Quincenal (máx. 24)",
        _ => "Mensual (máx. 12)"
    };

    /// <summary>Validates that frequency and installment count stay within allowed limits.</summary>
    public static void Validate(int installmentCount, InstallmentFrequency frequency)
    {
        if (!Enum.IsDefined(frequency))
            throw new ArgumentOutOfRangeException(nameof(frequency), "La frecuencia de cuotas debe ser Mensual o Quincenal.");

        var max = GetMaxInstallments(frequency);
        if (installmentCount < 1 || installmentCount > max)
        {
            var message = frequency == InstallmentFrequency.Biweekly
                ? $"Las cuotas quincenales deben estar entre 1 y {MaxBiweeklyInstallments}."
                : $"Las cuotas mensuales deben estar entre 1 y {MaxMonthlyInstallments}.";
            throw new ArgumentOutOfRangeException(nameof(installmentCount), message);
        }
    }

    /// <summary>Calculates the automatic due date based on the credit opening date and installment schedule.</summary>
    public static DateTime CalculateDueDate(DateTime createdAt, int installmentCount, InstallmentFrequency frequency)
    {
        Validate(installmentCount, frequency);

        return frequency == InstallmentFrequency.Biweekly
            ? createdAt.Date.AddDays(installmentCount * 15)
            : createdAt.Date.AddMonths(installmentCount);
    }

    /// <summary>Formats a human-readable Spanish plan summary such as <c>6 cuotas mensuales</c>.</summary>
    public static string FormatPlan(int installmentCount, InstallmentFrequency frequency)
    {
        var safeCount = Math.Max(1, installmentCount);
        return frequency == InstallmentFrequency.Biweekly
            ? (safeCount == 1 ? "1 cuota quincenal" : $"{safeCount} cuotas quincenales")
            : (safeCount == 1 ? "1 cuota mensual" : $"{safeCount} cuotas mensuales");
    }
}
