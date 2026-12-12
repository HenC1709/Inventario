using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;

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
/// ViewModel powering the executive dashboard with category stock distribution bars,
/// replenishment alerts, and live active store credit summary.
/// </summary>
public partial class DashboardViewModel : ObservableObject
{
    private const int MaxCriticalAlertsDisplayed = 5;

    private readonly IInventoryService _inventoryService;
    private readonly IStoreCreditService? _storeCreditService;
    private readonly ISettingsService? _settingsService;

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
    private string _currencyCode = "USD";

    /// <summary>
    /// Gets the stock distribution rows per category ordered from highest to lowest total units.
    /// </summary>
    public ObservableCollection<CategoryStockBarItem> CategoryDistributions { get; } = new();

    /// <summary>
    /// Gets the top critical products requiring replenishment.
    /// </summary>
    public ObservableCollection<StockAlertItem> CriticalAlerts { get; } = new();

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
    /// Gets the page title displayed in the dashboard header.
    /// </summary>
    public string Title => "Dashboard General";

    /// <summary>
    /// Gets the subtitle describing the dashboard section.
    /// </summary>
    public string Subtitle => "Resumen ejecutivo del estado del almacén";

    /// <summary>
    /// Initializes a new instance of <see cref="DashboardViewModel"/> and loads initial summary data.
    /// </summary>
    public DashboardViewModel(
        IInventoryService inventoryService,
        IStoreCreditService? storeCreditService = null,
        ISettingsService? settingsService = null)
    {
        _inventoryService = inventoryService;
        _storeCreditService = storeCreditService;
        _settingsService = settingsService;
        LoadData();
    }

    /// <summary>Clears cached summary distributions and critical alerts between user sessions.</summary>
    public void ResetSessionState()
    {
        CategoryDistributions.Clear();
        CriticalAlerts.Clear();
        OpenCreditsCount = 0;
        OverdueCreditsCount = 0;
        PaidCreditsCount = 0;
        TotalReceivableBalance = 0m;
        OnPropertyChanged(nameof(HasNoCategories));
        OnPropertyChanged(nameof(HasNoAlerts));
    }

    /// <summary>
    /// Refreshes category stock distributions, critical replenishment alerts, and active credit totals.
    /// </summary>
    public void LoadData()
    {
        if (_settingsService != null)
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;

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

        if (_storeCreditService != null)
        {
            var creditSummary = _storeCreditService.GetSummary();
            OpenCreditsCount = creditSummary.OpenAccountsCount;
            OverdueCreditsCount = creditSummary.OverdueAccountsCount;
            PaidCreditsCount = creditSummary.PaidAccountsCount;
            TotalReceivableBalance = creditSummary.TotalReceivableBalance;
        }

        OnPropertyChanged(nameof(HasNoCategories));
        OnPropertyChanged(nameof(HasNoAlerts));
    }

    /// <summary>
    /// Requests navigation to the Inventory section without active alert filtering.
    /// </summary>
    [RelayCommand]
    public void GoToInventory()
    {
        NavigateToInventoryRequested?.Invoke();
    }

    /// <summary>
    /// Requests navigation to the Inventory section filtered to critical low-stock products.
    /// </summary>
    [RelayCommand]
    public void ReviewCriticalProducts()
    {
        NavigateToCriticalAlertsRequested?.Invoke();
    }

    /// <summary>
    /// Requests navigation to the Cartera (Crédito propio) section.
    /// </summary>
    [RelayCommand]
    public void ReviewStoreCredits()
    {
        NavigateToStoreCreditsRequested?.Invoke();
    }
}
