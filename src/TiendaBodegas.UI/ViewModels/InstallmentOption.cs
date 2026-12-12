using System.Collections.ObjectModel;
using System.Globalization;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>Dropdown item pairing a <see cref="CustomerDocumentType"/> with its compact code and tooltip label.</summary>
public sealed record CustomerDocumentTypeOption(CustomerDocumentType Type, string Code, string Description);

/// <summary>
/// Shared helper for structured Colombian identity document selectors (<c>CC</c> | <c>PPT</c>).
/// </summary>
public static class CustomerDocumentPickerHelper
{
    /// <summary>Creates the standard CC and PPT dropdown options.</summary>
    public static IReadOnlyList<CustomerDocumentTypeOption> CreateOptions() =>
    [
        new CustomerDocumentTypeOption(CustomerDocumentType.Cc, "CC", "Cédula de Ciudadanía (6 a 10 dígitos)"),
        new CustomerDocumentTypeOption(CustomerDocumentType.Ppt, "PPT", "Permiso por Protección Temporal (6 a 9 dígitos)")
    ];

    /// <summary>Returns the dynamic digit placeholder matching the chosen document type.</summary>
    public static string GetPlaceholder(CustomerDocumentType type) => type == CustomerDocumentType.Ppt
        ? "6 a 9 dígitos"
        : "6 a 10 dígitos";
}

/// <summary>Dropdown item pairing an <see cref="InstallmentFrequency"/> with its Spanish label.</summary>
public sealed record InstallmentFrequencyOption(InstallmentFrequency Frequency, string Label);

/// <summary>Dropdown item pairing a deferred installment count with its Spanish display label.</summary>
public sealed record InstallmentCountOption(int Count, string Label);

/// <summary>
/// Shared helper populating installment frequency/count dropdowns and building automatic schedule previews
/// across Cartera, POS sales, Dispatches, and quick barcode sales.
/// </summary>
public static class InstallmentPickerHelper
{
    /// <summary>Creates the standard list of Mensual (max 12) and Quincenal (max 24) options.</summary>
    public static IReadOnlyList<InstallmentFrequencyOption> CreateFrequencyOptions() =>
    [
        new InstallmentFrequencyOption(InstallmentFrequency.Monthly, InstallmentScheduleCatalog.GetDropdownLabel(InstallmentFrequency.Monthly)),
        new InstallmentFrequencyOption(InstallmentFrequency.Biweekly, InstallmentScheduleCatalog.GetDropdownLabel(InstallmentFrequency.Biweekly))
    ];

    /// <summary>
    /// Refills <paramref name="target"/> with 1..12 (Mensual) or 1..24 (Quincenal) options
    /// and returns a clamped valid count preserving the previous selection when possible.
    /// </summary>
    public static int RefreshCountOptions(
        ObservableCollection<InstallmentCountOption> target,
        InstallmentFrequency frequency,
        int currentCount)
    {
        var max = InstallmentScheduleCatalog.GetMaxInstallments(frequency);
        target.Clear();
        for (var i = 1; i <= max; i++)
        {
            target.Add(new InstallmentCountOption(i, InstallmentScheduleCatalog.FormatPlan(i, frequency)));
        }

        return Math.Clamp(currentCount, 1, max);
    }

    /// <summary>Builds a concise live schedule summary showing estimated per-installment amount and automatic due date.</summary>
    public static string BuildPreviewText(
        decimal principalAmount,
        int installmentCount,
        InstallmentFrequency frequency,
        string currencyCode)
    {
        var max = InstallmentScheduleCatalog.GetMaxInstallments(frequency);
        var safeCount = Math.Clamp(installmentCount, 1, max);
        var dueDate = InstallmentScheduleCatalog.CalculateDueDate(DateTime.Today, safeCount, frequency);
        var dueLabel = dueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var planLabel = InstallmentScheduleCatalog.FormatPlan(safeCount, frequency);

        if (principalAmount <= 0m)
            return $"{planLabel} · Vence el {dueLabel}";

        var decimals = string.Equals(currencyCode, "COP", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
        var installmentValue = Math.Round(principalAmount / safeCount, decimals, MidpointRounding.AwayFromZero);
        var formattedQuota = CurrencyFormatter.Format(installmentValue, currencyCode);
        return $"{planLabel} de aprox. {formattedQuota} · Vence el {dueLabel}";
    }
}
