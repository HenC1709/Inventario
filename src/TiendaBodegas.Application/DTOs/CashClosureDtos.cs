using System.Globalization;
using System.Text.Json.Serialization;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Request parameters for computing a live, non-persisted cash closure preview for an employee shift.
/// </summary>
public sealed record CashClosurePreviewRequest(
    Guid? EmployeeGuid = null,
    DateTime? PeriodStart = null,
    DateTime? PeriodEnd = null,
    decimal OpeningFloat = 0m,
    decimal? CountedCash = null);

/// <summary>
/// Request payload for persisting a confirmed employee shift cash closure.
/// </summary>
public sealed record RegisterCashClosureRequest(
    Guid? EmployeeGuid,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    decimal OpeningFloat,
    decimal CountedCash,
    string Notes = "");

/// <summary>
/// Summary projection of either a live shift preview (<see cref="Id"/> = 0) or a persisted cash closure snapshot.
/// </summary>
public sealed record CashClosureSummaryDto(
    int Id,
    string FolioCode,
    Guid EmployeeGuid,
    string ShortEmployeeGuid,
    string EmployeeName,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    DateTime ClosedAt,
    string CurrencyCode,
    decimal OpeningFloat,
    decimal CashSalesAmount,
    decimal CashCreditPaymentsAmount,
    decimal CashRefundsAmount,
    decimal ExpectedCash,
    decimal CountedCash,
    decimal CashDifference,
    decimal TransferAmount,
    decimal CardAmount,
    decimal AddiAmount,
    decimal SistecreditoAmount,
    decimal StoreCreditSalesAmount,
    int SalesCount,
    int CreditPaymentsCount,
    string Notes,
    Guid? ClosedByGuid,
    string ClosedByName,
    int PendingDispatchesCount = 0)
{
    /// <summary>Gets whether this summary is an unsaved live preview.</summary>
    [JsonIgnore]
    public bool IsPreview => Id <= 0;

    /// <summary>Gets whether the employee still has pending-review dispatches excluded from this shift closure.</summary>
    [JsonIgnore]
    public bool HasPendingDispatches => PendingDispatchesCount > 0;

    /// <summary>Gets the net sum of non-cash digital payment methods.</summary>
    [JsonIgnore]
    public decimal TotalDigitalAmount => TransferAmount + CardAmount + AddiAmount + SistecreditoAmount;

    /// <summary>Gets total net collected across cash (excluding opening float) and digital payment methods.</summary>
    [JsonIgnore]
    public decimal TotalCollectedAmount => (CashSalesAmount + CashCreditPaymentsAmount - CashRefundsAmount) + TotalDigitalAmount;

    /// <summary>Gets whether the shift has any recorded sales or store credit payments.</summary>
    [JsonIgnore]
    public bool HasOperations => SalesCount > 0 || CreditPaymentsCount > 0;

    /// <summary>Gets the signed difference classification: 0 balanced, 1 surplus, -1 shortage.</summary>
    [JsonIgnore]
    public int DifferenceSign => CashDifference == 0m ? 0 : (CashDifference > 0m ? 1 : -1);

    /// <summary>Gets the Spanish status label for the cash count reconciliation.</summary>
    [JsonIgnore]
    public string DifferenceStatusLabel => DifferenceSign switch
    {
        > 0 => "Sobrante",
        < 0 => "Faltante",
        _ => "Cuadrado"
    };

    /// <summary>Gets the semantic tone token for UI badges (Balanced, Surplus, Shortage).</summary>
    [JsonIgnore]
    public string DifferenceTone => DifferenceSign switch
    {
        > 0 => "Surplus",
        < 0 => "Shortage",
        _ => "Balanced"
    };

    /// <summary>Gets the compact shift window range formatted in dd/MM/yyyy HH:mm.</summary>
    [JsonIgnore]
    public string PeriodRangeLabel => PeriodStart.Date == PeriodEnd.Date
        ? $"{PeriodStart.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} - {PeriodEnd.ToString("HH:mm", CultureInfo.InvariantCulture)}"
        : $"{PeriodStart.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)} - {PeriodEnd.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}";

    /// <summary>Gets the formatted closed-at timestamp.</summary>
    [JsonIgnore]
    public string ClosedAtLabel => ClosedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Gets the formatted expected physical cash in the snapshot's immutable currency.</summary>
    [JsonIgnore]
    public string ExpectedCashFormatted => CurrencyFormatter.Format(ExpectedCash, CurrencyCode);

    /// <summary>Gets the formatted counted physical cash in the snapshot's immutable currency.</summary>
    [JsonIgnore]
    public string CountedCashFormatted => CurrencyFormatter.Format(CountedCash, CurrencyCode);

    /// <summary>Gets the formatted signed cash difference in the snapshot's immutable currency.</summary>
    [JsonIgnore]
    public string CashDifferenceFormatted => CashDifference > 0m
        ? $"+{CurrencyFormatter.Format(CashDifference, CurrencyCode)}"
        : CurrencyFormatter.Format(CashDifference, CurrencyCode);

    /// <summary>Gets the formatted total digital collections in the snapshot's immutable currency.</summary>
    [JsonIgnore]
    public string TotalDigitalFormatted => CurrencyFormatter.Format(TotalDigitalAmount, CurrencyCode);

    /// <summary>Gets the formatted total net collections in the snapshot's immutable currency.</summary>
    [JsonIgnore]
    public string TotalCollectedFormatted => CurrencyFormatter.Format(TotalCollectedAmount, CurrencyCode);
}
