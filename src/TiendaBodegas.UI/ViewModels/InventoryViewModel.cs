using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Unified Inventory ViewModel providing live KPIs, multi-criteria filtering, cross-page sorting, pagination, CRUD, and CSV export.
/// </summary>
public partial class InventoryViewModel : ObservableObject
{
    public const int DefaultPageSize = 6;
    public const double TableHeaderHeightDips = 42.0;
    public const double TableRowHeightDips = 48.0;

    public const string StatusInStock = "En Stock";
    public const string StatusLowStock = "Bajo Stock";
    public const string StatusOutOfStock = "Sin Stock";
    public const string StatusAlerts = "Alertas";
    public const string CombosCategoryName = "Combos";

    public const string SortSkuKey = "Sku";
    public const string SortNameKey = "Name";
    public const string SortCategoryKey = "Category";
    public const string SortPurchasePriceKey = "PurchasePrice";
    public const string SortSalePriceKey = "SalePrice";
    public const string SortStockKey = "Stock";

    private readonly ICatalogService _catalogService;
    private readonly IInventoryService _inventoryService;
    private readonly IInventoryExportService _exportService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService? _settingsService;
    private readonly IExcelExportService? _excelExportService;
    private readonly IPrinterService? _printerService;
    private readonly IDispatchService? _dispatchService;
    private readonly IAuthService? _authService;
    private readonly IQrCodeService? _qrCodeService;
    private readonly IQrScannerService? _qrScannerService;
    private readonly IQrImageReader? _qrImageReader;
    private readonly IBarcodeService? _barcodeService;
    private readonly IPdfExportService? _pdfExportService;
    private readonly IUnitOfWork? _unitOfWork;
    private readonly IBarcodeScannerService? _barcodeScannerService;
    private readonly IBarcodeImageReader? _barcodeImageReader;

    private List<ProductStockSummaryDto> _allItems = new();
    private List<ProductStockSummaryDto> _filteredItems = new();
    private bool _isUpdatingFilters;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private StringFilterOption? _selectedCategoryFilter;

    [ObservableProperty]
    private StringFilterOption? _selectedStatusFilter;

    [ObservableProperty]
    private SupplierFilterOption? _selectedSupplierFilter;

    [ObservableProperty]
    private string? _sortColumn;

    [ObservableProperty]
    private bool _sortAscending = true;

    [ObservableProperty]
    private int _pageSize = DefaultPageSize;

    [ObservableProperty]
    private int _currentPage = 1;

    [ObservableProperty]
    private int _totalPages = 1;

    [ObservableProperty]
    private int _filteredItemsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AllProductsTabLabel))]
    private int _totalProductsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CombosTabLabel))]
    [NotifyPropertyChangedFor(nameof(ShowCreateFirstComboButton))]
    private int _combosCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllProductsTabActive))]
    [NotifyPropertyChangedFor(nameof(EmptyResultsMessage))]
    [NotifyPropertyChangedFor(nameof(ShowCreateFirstComboButton))]
    private bool _isCombosTabActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LowStockAlertBadgeText))]
    [NotifyPropertyChangedFor(nameof(HasLowOrOutOfStockAlerts))]
    private int _lowAndOutOfStockCount;

    [ObservableProperty]
    private int _activeCategoriesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedEstimatedValue))]
    private decimal _estimatedTotalValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedEstimatedValue))]
    [NotifyPropertyChangedFor(nameof(PurchasePriceHeader))]
    [NotifyPropertyChangedFor(nameof(SalePriceHeader))]
    private string _currencyCode = "USD";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedEstimatedValue))]
    private string _currencySymbol = "$";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmployeeInventoryMode))]
    [NotifyPropertyChangedFor(nameof(InventoryScopeBadgeText))]
    private bool _canManageCatalog = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InventoryScopeBadgeText))]
    private string _activeActorShortGuid = string.Empty;

    public bool IsAllProductsTabActive => !IsCombosTabActive;

    public string AllProductsTabLabel => $"Todos los productos ({TotalProductsCount})";

    public string CombosTabLabel => $"Combos de mercado ({CombosCount})";

    public string EmptyResultsMessage => IsCombosTabActive && CombosCount == 0
        ? "Aún no has creado ningún combo de mercado. Crea uno para agrupar productos y descontar su stock automáticamente."
        : IsCombosTabActive
            ? "No se encontraron combos de mercado con los filtros seleccionados."
            : "No se encontraron productos con los filtros seleccionados.";

    public bool ShowCreateFirstComboButton => IsCombosTabActive && CombosCount == 0 && CanManageCatalog;

    public bool IsEmployeeInventoryMode => !CanManageCatalog;

    public string InventoryScopeBadgeText => IsEmployeeInventoryMode && !string.IsNullOrWhiteSpace(ActiveActorShortGuid)
        ? $"Inventario compartido · ID {ActiveActorShortGuid}"
        : "Sincronizado localmente";

    public event Action<int>? TotalProductCountChanged;

    public event Action? DispatchCreated;

    public ObservableCollection<StringFilterOption> CategoryFilters { get; } = new();

    public IReadOnlyList<StringFilterOption> StatusFilters { get; } = new[]
    {
        new StringFilterOption(null, "Estado: Todos"),
        new StringFilterOption(StatusInStock, StatusInStock),
        new StringFilterOption(StatusLowStock, StatusLowStock),
        new StringFilterOption(StatusOutOfStock, StatusOutOfStock),
        new StringFilterOption(StatusAlerts, "Bajo / Sin Stock")
    };

    public ObservableCollection<SupplierFilterOption> SupplierFilters { get; } = new();

    public ObservableCollection<ProductStockSummaryDto> PagedItems { get; } = new();

    public ObservableCollection<PageNumberItem> PageNumbers { get; } = new();

    public string FormattedEstimatedValue =>
        CurrencyFormatter.Format(EstimatedTotalValue, CurrencyCode, includeCodePrefix: false);

    public string PurchasePriceHeader => $"PRECIO COMPRA ({CurrencyCode})";

    public string SalePriceHeader => $"PRECIO VENTA ({CurrencyCode})";

    public string LowStockAlertBadgeText => LowAndOutOfStockCount > 0 ? "¡Atención!" : "Óptimo";

    public bool HasLowOrOutOfStockAlerts => LowAndOutOfStockCount > 0;

    public InventoryViewModel(
        ICatalogService catalogService,
        IInventoryService inventoryService,
        IInventoryExportService exportService,
        IDialogService dialogService,
        ISettingsService? settingsService = null,
        IExcelExportService? excelExportService = null,
        IPrinterService? printerService = null,
        IDispatchService? dispatchService = null,
        IAuthService? authService = null,
        IQrCodeService? qrCodeService = null,
        IQrScannerService? qrScannerService = null,
        IQrImageReader? qrImageReader = null,
        IBarcodeService? barcodeService = null,
        IPdfExportService? pdfExportService = null,
        IBarcodeScannerService? barcodeScannerService = null,
        IBarcodeImageReader? barcodeImageReader = null,
        IUnitOfWork? unitOfWork = null)
    {
        _catalogService = catalogService;
        _inventoryService = inventoryService;
        _exportService = exportService;
        _dialogService = dialogService;
        _settingsService = settingsService;
        _excelExportService = excelExportService;
        _printerService = printerService;
        _dispatchService = dispatchService;
        _authService = authService;
        _qrCodeService = qrCodeService;
        _qrScannerService = qrScannerService;
        _qrImageReader = qrImageReader;
        _barcodeService = barcodeService;
        _pdfExportService = pdfExportService;
        _barcodeScannerService = barcodeScannerService;
        _barcodeImageReader = barcodeImageReader;
        _unitOfWork = unitOfWork;
        _selectedStatusFilter = StatusFilters[0];

        if (_settingsService != null)
        {
            ApplySettings(_settingsService.GetSettings(), reloadData: false);
            _settingsService.SettingsChanged += OnSettingsChanged;
        }

        LoadData();
    }

    /// <summary>
    /// Reloads inventory summaries, recomputes KPIs, refreshes filter dropdowns, and updates the current page.
    /// </summary>
    public void LoadData()
    {
        var currentUser = _authService?.CurrentUser;
        CanManageCatalog = RolePermissions.IsAuthorized(_authService, RolePermissions.CanManageCatalog);
        ActiveActorShortGuid = currentUser?.ShortGuid ?? string.Empty;

        if (_settingsService != null)
        {
            var settings = _settingsService.GetSettings();
            CurrencyCode = settings.CurrencyCode;
            CurrencySymbol = settings.CurrencySymbol;
        }

        _allItems = _inventoryService.GetProductStockSummary().ToList();

        TotalProductsCount = _allItems.Count;
        CombosCount = _allItems.Count(item =>
            item.IsMarketCombo
            || string.Equals(item.Category, CombosCategoryName, StringComparison.OrdinalIgnoreCase));
        LowAndOutOfStockCount = _allItems.Count(item => item.IsLowStock || item.IsOutOfStock);
        ActiveCategoriesCount = _allItems
            .Select(item => item.Category.Trim())
            .Where(category => !string.IsNullOrEmpty(category))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        EstimatedTotalValue = _allItems.Sum(item => item.SalePrice * item.TotalStock);

        TotalProductCountChanged?.Invoke(TotalProductsCount);

        _isUpdatingFilters = true;
        try
        {
            var previousCategory = SelectedCategoryFilter?.Value;
            CategoryFilters.Clear();
            CategoryFilters.Add(new StringFilterOption(null, "Categoría: Todas"));
            foreach (var category in _allItems
                .Select(item => item.Category.Trim())
                .Where(c => !string.IsNullOrEmpty(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            {
                CategoryFilters.Add(new StringFilterOption(category, category));
            }

            SelectedCategoryFilter = previousCategory != null
                ? CategoryFilters.FirstOrDefault(c => string.Equals(c.Value, previousCategory, StringComparison.OrdinalIgnoreCase))
                    ?? CategoryFilters[0]
                : CategoryFilters[0];

            var previousSupplierId = SelectedSupplierFilter?.SupplierId;
            SupplierFilters.Clear();
            SupplierFilters.Add(new SupplierFilterOption(null, "Proveedor: Todos"));
            if (RolePermissions.IsAuthorized(_authService, RolePermissions.CanAccessSuppliers))
            {
                foreach (var supplier in _catalogService.GetAllSuppliers()
                    .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
                {
                    SupplierFilters.Add(new SupplierFilterOption(supplier.Id, supplier.Name));
                }
            }
            else
            {
                foreach (var supplier in _allItems
                    .Where(item => item.SupplierId.HasValue && !string.IsNullOrWhiteSpace(item.SupplierName))
                    .GroupBy(item => item.SupplierId!.Value)
                    .Select(group => (Id: group.Key, Name: group.First().SupplierName))
                    .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
                {
                    SupplierFilters.Add(new SupplierFilterOption(supplier.Id, supplier.Name));
                }
            }

            SelectedSupplierFilter = previousSupplierId.HasValue
                ? SupplierFilters.FirstOrDefault(s => s.SupplierId == previousSupplierId.Value) ?? SupplierFilters[0]
                : SupplierFilters[0];

            SelectedStatusFilter ??= StatusFilters[0];
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFiltersAndPagination(resetToFirstPage: false);
    }

    /// <summary>
    /// Clears active search/filter criteria, page rows, and status state between user sessions.
    /// </summary>
    public void ResetSessionState()
    {
        ClearStatus();
        _isUpdatingFilters = true;
        try
        {
            SearchText = string.Empty;
            IsCombosTabActive = false;
            SelectedCategoryFilter = CategoryFilters.FirstOrDefault();
            SelectedStatusFilter = StatusFilters[0];
            SelectedSupplierFilter = SupplierFilters.FirstOrDefault();
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        PagedItems.Clear();
        PageNumbers.Clear();
    }

    private void ClearStatus()
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;
    }

    private void SetSuccessStatus(string message)
    {
        IsErrorMessage = false;
        StatusMessage = message;
    }

    private void SetErrorStatus(string message)
    {
        IsErrorMessage = true;
        StatusMessage = message;
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        ApplySettings(settings, reloadData: true);
    }

    private void ApplySettings(AppSettings settings, bool reloadData)
    {
        CurrencyCode = settings.CurrencyCode;
        CurrencySymbol = settings.CurrencySymbol;
        if (reloadData)
            LoadData();
    }
}
