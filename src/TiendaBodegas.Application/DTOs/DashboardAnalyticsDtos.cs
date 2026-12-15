using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Net sales total for a single daily or weekly bucket in the dashboard trend chart.
/// </summary>
public sealed record DashboardSalesBucketDto(
    DateTime PeriodStart,
    DateTime PeriodEnd,
    string Label,
    string RangeLabel,
    decimal NetSalesAmount,
    int SalesCount,
    int UnitsSold);

/// <summary>
/// Share of net sales collected through a specific payment method within the selected period.
/// </summary>
public sealed record DashboardPaymentMixItemDto(
    PaymentMethodType PaymentMethod,
    string Label,
    decimal NetAmount,
    int SalesCount,
    double SharePercentage);

/// <summary>
/// Ranked product revenue summary within the selected dashboard period.
/// </summary>
public sealed record DashboardTopProductDto(
    int ProductId,
    string ProductSku,
    string ProductName,
    int UnitsSold,
    decimal NetSalesAmount,
    double ShareOfTopPercentage);

/// <summary>
/// Aggregated dashboard sales analytics for a rolling day window, scoped to the active user's role.
/// </summary>
public sealed record DashboardAnalyticsDto(
    int WindowDays,
    DateTime WindowStart,
    DateTime WindowEnd,
    bool IsWeeklyGrouped,
    string CurrencyCode,
    bool IsScopedToCurrentEmployee,
    string ScopeLabel,
    decimal TotalNetSales,
    int TotalSalesCount,
    int TotalUnitsSold,
    decimal AverageTicket,
    decimal PreviousPeriodNetSales,
    decimal? PeriodChangePercent,
    IReadOnlyList<DashboardSalesBucketDto> SalesTrend,
    IReadOnlyList<DashboardPaymentMixItemDto> PaymentMix,
    IReadOnlyList<DashboardTopProductDto> TopProducts);
