using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Display item representing a category's share of total inventory units for dashboard progress bars.
/// </summary>
public sealed record CategoryStockBarItem(string Category, int TotalUnits, double Percentage, string UnitsLabel);

/// <summary>
/// Display item representing a critical low-stock or out-of-stock product alert on the dashboard.
/// </summary>
public sealed record StockAlertItem(int ProductId, string ProductName, int TotalStock, string UnitsLabel);

/// <summary>
/// Display bar representing net sales for a single day or week in the dashboard trend chart.
/// </summary>
public sealed record DashboardSalesBarItem(
    string AxisLabel,
    bool ShowAxisLabel,
    string RangeLabel,
    decimal NetSalesAmount,
    int SalesCount,
    int UnitsSold,
    double BarHeight,
    bool HasSales,
    string AmountFormatted,
    string TooltipText);

/// <summary>
/// Display item representing one payment method's share of net sales for the selected period.
/// </summary>
public sealed record DashboardPaymentMixRowItem(
    PaymentMethodType PaymentMethod,
    string Label,
    decimal NetAmount,
    int SalesCount,
    double SharePercentage,
    string AmountFormatted,
    string ShareLabel,
    string SalesCountLabel);

/// <summary>
/// Display item representing a ranked best-selling product in the selected dashboard period.
/// </summary>
public sealed record DashboardTopProductRowItem(
    int Rank,
    int ProductId,
    string ProductSku,
    string ProductName,
    int UnitsSold,
    decimal NetSalesAmount,
    double ShareOfTopPercentage,
    string AmountFormatted,
    string UnitsLabel);

/// <summary>
/// ViewModel powering the executive dashboard with rolling sales analytics, category stock distribution bars,
/// replenishment alerts, and live active store credit summary.
/// </summary>
public partial class DashboardViewModel : ObservableObject
{
    private const int MaxCriticalAlertsDisplayed = 5;
    private const int DefaultPeriodDays = 30;
    private const double MaxTrendBarHeight = 140.0;
    private const double MinNonZeroBarHeight = 6.0;

    private readonly IInventoryService _inventoryService;
    private readonly IStoreCreditService? _storeCreditService;
    private readonly ISettingsService? _settingsService;
    private readonly IAuthService? _authService;

    [ObservableProperty]
    private int _totalAlertsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveCredits))]
    [NotifyPropertyChangedFor(nameof(CreditsStatusCaption))]
    private int _openCreditsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverdueCredits))]
    [NotifyPropertyChangedFor(nameof(OverdueCreditsBadgeText))]
    private int _overdueCreditsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreditsStatusCaption))]
    private int _paidCreditsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalReceivableFormatted))]
    private decimal _totalReceivableBalance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalReceivableFormatted))]
    [NotifyPropertyChangedFor(nameof(PeriodNetSalesFormatted))]
    [NotifyPropertyChangedFor(nameof(PeriodAverageTicketFormatted))]
    [NotifyPropertyChangedFor(nameof(TrendPeakLabel))]
    private string _currencyCode = "USD";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Is7DaysSelected))]
    [NotifyPropertyChangedFor(nameof(Is30DaysSelected))]
    [NotifyPropertyChangedFor(nameof(Is90DaysSelected))]
    [NotifyPropertyChangedFor(nameof(SelectedPeriodLabel))]
    [NotifyPropertyChangedFor(nameof(SalesTrendHeading))]
    [NotifyPropertyChangedFor(nameof(EmptySalesMessage))]
    private int _selectedPeriodDays = DefaultPeriodDays;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoSalesData))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(HasNoSalesData))]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SalesTrendHeading))]
    private bool _isScopedToCurrentEmployee;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SalesTrendHeading))]
    private string _salesScopeLabel = "Ventas de la tienda";

    [ObservableProperty]
    private bool _isWeeklyTrend;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodNetSalesFormatted))]
    private decimal _periodNetSales;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSalesData))]
    [NotifyPropertyChangedFor(nameof(HasNoSalesData))]
    [NotifyPropertyChangedFor(nameof(PeriodSalesCountLabel))]
    private int _periodSalesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodUnitsSoldLabel))]
    private int _periodUnitsSold;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodAverageTicketFormatted))]
    private decimal _periodAverageTicket;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPeriodBaseline))]
    [NotifyPropertyChangedFor(nameof(IsPeriodChangePositive))]
    [NotifyPropertyChangedFor(nameof(IsPeriodChangeNegative))]
    [NotifyPropertyChangedFor(nameof(PeriodChangeLabel))]
    private decimal? _periodChangePercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrendPeakLabel))]
    private decimal _trendPeakAmount;

    /// <summary>
    /// Gets the stock distribution rows per category ordered from highest to lowest total units.
    /// </summary>
    public ObservableCollection<CategoryStockBarItem> CategoryDistributions { get; } = new();

    /// <summary>
    /// Gets the top critical products requiring replenishment.
    /// </summary>
    public ObservableCollection<StockAlertItem> CriticalAlerts { get; } = new();

    /// <summary>
    /// Gets the chronological bars for the net sales trend chart.
    /// </summary>
    public ObservableCollection<DashboardSalesBarItem> SalesTrendBars { get; } = new();

    /// <summary>
    /// Gets the ranked payment method breakdown for the active period.
    /// </summary>
    public ObservableCollection<DashboardPaymentMixRowItem> PaymentMixItems { get; } = new();

    /// <summary>
    /// Gets the top 5 products ranked by net sales within the active period.
    /// </summary>
    public ObservableCollection<DashboardTopProductRowItem> TopSellingProducts { get; } = new();

    /// <summary>Gets whether the 7-day rolling window is selected.</summary>
    public bool Is7DaysSelected => SelectedPeriodDays == 7;

    /// <summary>Gets whether the 30-day rolling window is selected.</summary>
    public bool Is30DaysSelected => SelectedPeriodDays == 30;

    /// <summary>Gets whether the 90-day rolling window is selected.</summary>
    public bool Is90DaysSelected => SelectedPeriodDays == 90;

    /// <summary>Gets the Spanish label describing the active rolling period.</summary>
    public string SelectedPeriodLabel => SelectedPeriodDays switch
    {
        7 => "últimos 7 días",
        90 => "últimos 90 días",
        _ => "últimos 30 días"
    };

    /// <summary>Gets the question-driven heading for the sales trend panel reflecting the active role scope.</summary>
    public string SalesTrendHeading => IsScopedToCurrentEmployee
        ? $"Tus ventas netas ({SelectedPeriodLabel})"
        : $"Ventas netas de la tienda ({SelectedPeriodLabel})";

    /// <summary>Gets the grouping caption under the sales trend heading.</summary>
    public string SalesTrendSubtitle => IsWeeklyTrend
        ? "Agrupado por semana · solo ventas efectivas"
        : "Agrupado por día · solo ventas efectivas";

    /// <summary>Gets whether an error occurred while loading dashboard analytics.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>Gets whether at least one valid sale exists in the selected period.</summary>
    public bool HasSalesData => PeriodSalesCount > 0;

    /// <summary>Gets whether the sales analytics empty state should be displayed.</summary>
    public bool HasNoSalesData => !IsLoading && !HasError && PeriodSalesCount == 0;

    /// <summary>Gets the actionable empty-state message for the sales analytics section.</summary>
    public string EmptySalesMessage =>
        $"Sin ventas registradas en los {SelectedPeriodLabel}. Registra una venta para ver la tendencia y el desglose.";

    /// <summary>Gets the formatted net sales total for the selected period.</summary>
    public string PeriodNetSalesFormatted => CurrencyFormatter.Format(PeriodNetSales, CurrencyCode);

    /// <summary>Gets the formatted average ticket for the selected period.</summary>
    public string PeriodAverageTicketFormatted => CurrencyFormatter.Format(PeriodAverageTicket, CurrencyCode);

    /// <summary>Gets the singular/plural sales count label for the active period.</summary>
    public string PeriodSalesCountLabel => PeriodSalesCount == 1 ? "1 venta" : $"{PeriodSalesCount} ventas";

    /// <summary>Gets the total units sold label for the active period.</summary>
    public string PeriodUnitsSoldLabel => $"{PeriodUnitsSold} uds.";

    /// <summary>Gets whether the previous period had non-zero sales to compute a real percentage comparison.</summary>
    public bool HasPeriodBaseline => PeriodChangePercent.HasValue;

    /// <summary>Gets whether net sales held steady or grew compared to the prior window.</summary>
    public bool IsPeriodChangePositive => PeriodChangePercent is >= 0m;

    /// <summary>Gets whether net sales decreased compared to the prior window.</summary>
    public bool IsPeriodChangeNegative => PeriodChangePercent is < 0m;

    /// <summary>Gets the formatted comparison against the prior window, or an honest no-baseline notice.</summary>
    public string PeriodChangeLabel => PeriodChangePercent is { } delta
        ? $"{(delta >= 0m ? "+" : string.Empty)}{delta.ToString("0.#", CultureInfo.InvariantCulture)}% vs periodo previo"
        : "Sin base en periodo previo";

    /// <summary>Gets the formatted upper reference bound for the trend chart bars.</summary>
    public string TrendPeakLabel => TrendPeakAmount > 0m
        ? $"Máximo: {CurrencyFormatter.Format(TrendPeakAmount, CurrencyCode)}"
        : string.Empty;

    /// <summary>
    /// Gets a value indicating whether there are no categories to display.
    /// </summary>
    public bool HasNoCategories => CategoryDistributions.Count == 0;

    /// <summary>
    /// Gets a value indicating whether all inventory items are above minimum stock.
    /// </summary>
    public bool HasNoAlerts => CriticalAlerts.Count == 0;

    /// <summary>Gets whether the store credit service is available to show the cartera panel.</summary>
    public bool HasCreditService => _storeCreditService != null;

    /// <summary>Gets whether there are active open store credit accounts with pending balances.</summary>
    public bool HasActiveCredits => OpenCreditsCount > 0;

    /// <summary>Gets whether any active store credit account is overdue.</summary>
    public bool HasOverdueCredits => OverdueCreditsCount > 0;

    /// <summary>Gets the formatted pending receivable balance across active credits only.</summary>
    public string TotalReceivableFormatted => CurrencyFormatter.Format(TotalReceivableBalance, CurrencyCode);

    /// <summary>Gets the overdue badge text for the dashboard credits panel.</summary>
    public string OverdueCreditsBadgeText => OverdueCreditsCount == 1
        ? "1 vencido"
        : $"{OverdueCreditsCount} vencidos";

    /// <summary>Gets a concise status caption distinguishing active accounts from settled history.</summary>
    public string CreditsStatusCaption => OpenCreditsCount == 0
        ? (PaidCreditsCount > 0
            ? $"Sin deuda activa · {PaidCreditsCount} liquidado(s) en historial"
            : "Sin créditos activos registrados")
        : $"{OpenCreditsCount} activo(s) · {PaidCreditsCount} liquidado(s) en historial";

    /// <summary>
    /// Raised when the user requests navigating to the full inventory view.
    /// </summary>
    public event Action? NavigateToInventoryRequested;

    /// <summary>
    /// Raised when the user requests navigating to the inventory view pre-filtered to low/out-of-stock items.
    /// </summary>
    public event Action? NavigateToCriticalAlertsRequested;

    /// <summary>
    /// Raised when the user requests navigating to the Cartera (Crédito propio) view.
    /// </summary>
    public event Action? NavigateToStoreCreditsRequested;

    /// <summary>
    /// Raised when the user requests navigating to the Sales and Movements view.
    /// </summary>
    public event Action? NavigateToSalesRequested;

    /// <summary>
    /// Gets the page title displayed in the dashboard header.
    /// </summary>
    public string Title => "Dashboard General";

    /// <summary>
    /// Gets the subtitle describing the dashboard section.
    /// </summary>
    public string Subtitle => "Resumen operativo de ventas, inventario y cartera";

    /// <summary>
    /// Initializes a new instance of <see cref="DashboardViewModel"/> and loads initial summary data.
    /// </summary>
    public DashboardViewModel(
        IInventoryService inventoryService,
        IStoreCreditService? storeCreditService = null,
        ISettingsService? settingsService = null,
        IAuthService? authService = null)
    {
        _inventoryService = inventoryService;
        _storeCreditService = storeCreditService;
        _settingsService = settingsService;
        _authService = authService;
        LoadData();
    }

    /// <summary>Clears cached summary distributions, analytics series, and critical alerts between user sessions.</summary>
    public void ResetSessionState()
    {
        CategoryDistributions.Clear();
        CriticalAlerts.Clear();
        ClearSalesAnalytics();
        SelectedPeriodDays = DefaultPeriodDays;
        ErrorMessage = string.Empty;
        IsLoading = false;
        IsScopedToCurrentEmployee = false;
        SalesScopeLabel = "Ventas de la tienda";
        TotalAlertsCount = 0;
        OpenCreditsCount = 0;
        OverdueCreditsCount = 0;
        PaidCreditsCount = 0;
        TotalReceivableBalance = 0m;
        OnPropertyChanged(nameof(HasNoCategories));
        OnPropertyChanged(nameof(HasNoAlerts));
        OnPropertyChanged(nameof(SalesTrendSubtitle));
    }

    /// <summary>
    /// Refreshes sales analytics, category stock distributions, critical replenishment alerts, and active credit totals.
    /// </summary>
    public void LoadData() => LoadData(referenceDate: null);

    /// <summary>
    /// Refreshes dashboard widgets using an optional reference date for deterministic time-window calculations.
    /// </summary>
    internal void LoadData(DateTime? referenceDate)
    {
        IsLoading = true;
        ErrorMessage = string.Empty;

        try
        {
            if (_settingsService != null)
                CurrencyCode = _settingsService.GetSettings().CurrencyCode;

            LoadStockAndAlerts();
            LoadStoreCreditSummary();

            if (RolePermissions.IsAuthenticatedOrUnconfigured(_authService))
                LoadSalesAnalytics(referenceDate);
            else
                ClearSalesAnalytics();
        }
        catch (Exception ex)
        {
            ClearSalesAnalytics();
            ErrorMessage = $"No se pudieron actualizar las estadísticas: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(HasNoCategories));
            OnPropertyChanged(nameof(HasNoAlerts));
            OnPropertyChanged(nameof(SalesTrendSubtitle));
        }
    }

    /// <summary>
    /// Switches the rolling analytics period (7, 30, or 90 days) and reloads chart series.
    /// </summary>
    [RelayCommand]
    public void SelectPeriod(string? daysParameter)
    {
        if (!int.TryParse(daysParameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days))
            return;

        SelectPeriodDays(days);
    }

    /// <summary>
    /// Switches the rolling analytics period to one of the supported windows (7, 30, or 90 days).
    /// </summary>
    public void SelectPeriodDays(int days, DateTime? referenceDate = null)
    {
        if (days is not (7 or 30 or 90))
            return;

        if (SelectedPeriodDays == days && !HasError && SalesTrendBars.Count > 0 && referenceDate == null)
            return;

        SelectedPeriodDays = days;
        LoadData(referenceDate);
    }

    /// <summary>
    /// Retries loading all dashboard panels after an error or manual refresh request.
    /// </summary>
    [RelayCommand]
    public void RetryLoad() => LoadData();

    /// <summary>
    /// Requests navigation to the Inventory section without active alert filtering.
    /// </summary>
    [RelayCommand]
    public void GoToInventory() => NavigateToInventoryRequested?.Invoke();

    /// <summary>
    /// Requests navigation to the Inventory section filtered to critical low-stock products.
    /// </summary>
    [RelayCommand]
    public void ReviewCriticalProducts() => NavigateToCriticalAlertsRequested?.Invoke();

    /// <summary>
    /// Requests navigation to the Cartera (Crédito propio) section.
    /// </summary>
    [RelayCommand]
    public void ReviewStoreCredits() => NavigateToStoreCreditsRequested?.Invoke();

    /// <summary>
    /// Requests navigation to the Sales section so the user can record or inspect sales.
    /// </summary>
    [RelayCommand]
    public void GoToSales() => NavigateToSalesRequested?.Invoke();

    private void LoadStockAndAlerts()
    {
        var items = _inventoryService.GetProductStockSummary().ToList();

        var groupedCategories = items
            .GroupBy(item => string.IsNullOrWhiteSpace(item.Category) ? "Sin categoría" : item.Category.Trim(),
                StringComparer.OrdinalIgnoreCase)
            .Select(group => (Category: group.Key, TotalUnits: group.Sum(i => i.TotalStock)))
            .OrderByDescending(entry => entry.TotalUnits)
            .ThenBy(entry => entry.Category, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var maxUnits = groupedCategories.Count > 0
            ? Math.Max(1, groupedCategories.Max(c => c.TotalUnits))
            : 1;

        CategoryDistributions.Clear();
        foreach (var entry in groupedCategories)
        {
            var percentage = Math.Round(entry.TotalUnits * 100.0 / maxUnits, 1);
            CategoryDistributions.Add(new CategoryStockBarItem(
                entry.Category,
                entry.TotalUnits,
                percentage,
                $"{entry.TotalUnits} uds."));
        }

        var alertProducts = items
            .Where(item => item.IsLowStock || item.IsOutOfStock)
            .OrderBy(item => item.TotalStock)
            .ThenBy(item => item.ProductName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        TotalAlertsCount = alertProducts.Count;

        CriticalAlerts.Clear();
        foreach (var item in alertProducts.Take(MaxCriticalAlertsDisplayed))
        {
            CriticalAlerts.Add(new StockAlertItem(
                item.ProductId,
                item.ProductName,
                item.TotalStock,
                $"{item.TotalStock} uds."));
        }
    }

    private void LoadStoreCreditSummary()
    {
        if (_storeCreditService == null)
            return;

        var creditSummary = _storeCreditService.GetSummary();
        OpenCreditsCount = creditSummary.OpenAccountsCount;
        OverdueCreditsCount = creditSummary.OverdueAccountsCount;
        PaidCreditsCount = creditSummary.PaidAccountsCount;
        TotalReceivableBalance = creditSummary.TotalReceivableBalance;
    }

    private void LoadSalesAnalytics(DateTime? referenceDate)
    {
        var analytics = _inventoryService.GetDashboardAnalytics(SelectedPeriodDays, referenceDate);

        CurrencyCode = string.IsNullOrWhiteSpace(analytics.CurrencyCode) ? CurrencyCode : analytics.CurrencyCode;
        IsScopedToCurrentEmployee = analytics.IsScopedToCurrentEmployee;
        SalesScopeLabel = analytics.ScopeLabel;
        IsWeeklyTrend = analytics.IsWeeklyGrouped;
        PeriodNetSales = analytics.TotalNetSales;
        PeriodSalesCount = analytics.TotalSalesCount;
        PeriodUnitsSold = analytics.TotalUnitsSold;
        PeriodAverageTicket = analytics.AverageTicket;
        PeriodChangePercent = analytics.PeriodChangePercent;

        PopulateTrendBars(analytics.SalesTrend);
        PopulatePaymentMix(analytics.PaymentMix);
        PopulateTopProducts(analytics.TopProducts);
    }

    private void PopulateTrendBars(IReadOnlyList<DashboardSalesBucketDto> buckets)
    {
        SalesTrendBars.Clear();
        if (buckets.Count == 0)
        {
            TrendPeakAmount = 0m;
            return;
        }

        var peak = buckets.Max(b => b.NetSalesAmount);
        TrendPeakAmount = peak;

        // Thin out x-axis labels on denser ranges so labels never collide horizontally.
        var labelStep = buckets.Count switch
        {
            <= 7 => 1,
            <= 15 => 2,
            _ => 5
        };

        for (var i = 0; i < buckets.Count; i++)
        {
            var bucket = buckets[i];
            var hasSales = bucket.NetSalesAmount > 0m;
            var height = hasSales && peak > 0m
                ? Math.Max(MinNonZeroBarHeight, Math.Round((double)(bucket.NetSalesAmount / peak) * MaxTrendBarHeight, 1))
                : 0.0;

            var showAxisLabel = i == 0 || i == buckets.Count - 1 || i % labelStep == 0;
            // Avoid crowding the penultimate label directly next to the final day tick.
            if (labelStep > 1 && i == buckets.Count - 2)
                showAxisLabel = false;

            var amountFormatted = CurrencyFormatter.Format(bucket.NetSalesAmount, CurrencyCode);
            var salesWord = bucket.SalesCount == 1 ? "venta" : "ventas";
            var tooltip = hasSales
                ? $"{bucket.RangeLabel} · {amountFormatted} · {bucket.SalesCount} {salesWord} · {bucket.UnitsSold} uds."
                : $"{bucket.RangeLabel} · Sin ventas";

            SalesTrendBars.Add(new DashboardSalesBarItem(
                bucket.Label,
                showAxisLabel,
                bucket.RangeLabel,
                bucket.NetSalesAmount,
                bucket.SalesCount,
                bucket.UnitsSold,
                height,
                hasSales,
                amountFormatted,
                tooltip));
        }
    }

    private void PopulatePaymentMix(IReadOnlyList<DashboardPaymentMixItemDto> items)
    {
        PaymentMixItems.Clear();
        foreach (var item in items)
        {
            PaymentMixItems.Add(new DashboardPaymentMixRowItem(
                item.PaymentMethod,
                item.Label,
                item.NetAmount,
                item.SalesCount,
                item.SharePercentage,
                CurrencyFormatter.Format(item.NetAmount, CurrencyCode),
                $"{item.SharePercentage.ToString("0.#", CultureInfo.InvariantCulture)}%",
                item.SalesCount == 1 ? "1 venta" : $"{item.SalesCount} ventas"));
        }
    }

    private void PopulateTopProducts(IReadOnlyList<DashboardTopProductDto> products)
    {
        TopSellingProducts.Clear();
        for (var i = 0; i < products.Count; i++)
        {
            var product = products[i];
            TopSellingProducts.Add(new DashboardTopProductRowItem(
                i + 1,
                product.ProductId,
                product.ProductSku,
                product.ProductName,
                product.UnitsSold,
                product.NetSalesAmount,
                product.ShareOfTopPercentage,
                CurrencyFormatter.Format(product.NetSalesAmount, CurrencyCode),
                $"{product.UnitsSold} uds."));
        }
    }

    private void ClearSalesAnalytics()
    {
        SalesTrendBars.Clear();
        PaymentMixItems.Clear();
        TopSellingProducts.Clear();
        IsWeeklyTrend = false;
        PeriodNetSales = 0m;
        PeriodSalesCount = 0;
        PeriodUnitsSold = 0;
        PeriodAverageTicket = 0m;
        PeriodChangePercent = null;
        TrendPeakAmount = 0m;
    }
}
