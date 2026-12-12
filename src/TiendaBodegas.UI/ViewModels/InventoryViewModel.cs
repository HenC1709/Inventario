using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    /// <summary>Gets whether the All Products tab is currently selected.</summary>
    public bool IsAllProductsTabActive => !IsCombosTabActive;

    /// <summary>Gets the tab caption showing total inventory items.</summary>
    public string AllProductsTabLabel => $"Todos los productos ({TotalProductsCount})";

    /// <summary>Gets the tab caption showing assembled market combos.</summary>
    public string CombosTabLabel => $"Combos de mercado ({CombosCount})";

    /// <summary>Gets the contextual empty-state message for the active inventory tab.</summary>
    public string EmptyResultsMessage => IsCombosTabActive && CombosCount == 0
        ? "Aún no has creado ningún combo de mercado. Crea uno para agrupar productos y descontar su stock automáticamente."
        : IsCombosTabActive
            ? "No se encontraron combos de mercado con los filtros seleccionados."
            : "No se encontraron productos con los filtros seleccionados.";

    /// <summary>Gets whether the empty state should offer a direct button to create the first market combo.</summary>
    public bool ShowCreateFirstComboButton => IsCombosTabActive && CombosCount == 0 && CanManageCatalog;

    /// <summary>Gets whether the signed-in user is an employee operating on the shared inventory without catalog edit rights.</summary>
    public bool IsEmployeeInventoryMode => !CanManageCatalog;

    /// <summary>Gets the header status badge showing shared-inventory employee GUID tracking when applicable.</summary>
    public string InventoryScopeBadgeText => IsEmployeeInventoryMode && !string.IsNullOrWhiteSpace(ActiveActorShortGuid)
        ? $"Inventario compartido · ID {ActiveActorShortGuid}"
        : "Sincronizado localmente";

    /// <summary>
    /// Raised whenever the total number of catalog products changes so shell badges stay synchronized.
    /// </summary>
    public event Action<int>? TotalProductCountChanged;

    /// <summary>
    /// Raised whenever a new pending dispatch is created from an inventory row so shell badges refresh.
    /// </summary>
    public event Action? DispatchCreated;

    /// <summary>
    /// Gets the selectable category filter options including "Categoría: Todas".
    /// </summary>
    public ObservableCollection<StringFilterOption> CategoryFilters { get; } = new();

    /// <summary>
    /// Gets the selectable stock status filter options.
    /// </summary>
    public IReadOnlyList<StringFilterOption> StatusFilters { get; } = new[]
    {
        new StringFilterOption(null, "Estado: Todos"),
        new StringFilterOption(StatusInStock, StatusInStock),
        new StringFilterOption(StatusLowStock, StatusLowStock),
        new StringFilterOption(StatusOutOfStock, StatusOutOfStock),
        new StringFilterOption(StatusAlerts, "Bajo / Sin Stock")
    };

    /// <summary>
    /// Gets the selectable supplier filter options including "Proveedor: Todos".
    /// </summary>
    public ObservableCollection<SupplierFilterOption> SupplierFilters { get; } = new();

    /// <summary>
    /// Gets the current page slice of filtered and sorted inventory rows.
    /// </summary>
    public ObservableCollection<ProductStockSummaryDto> PagedItems { get; } = new();

    /// <summary>
    /// Gets the page index descriptors rendered in the pagination footer.
    /// </summary>
    public ObservableCollection<PageNumberItem> PageNumbers { get; } = new();

    /// <summary>
    /// Gets the total inventory sale valuation formatted according to the active currency.
    /// </summary>
    public string FormattedEstimatedValue =>
        CurrencyFormatter.Format(EstimatedTotalValue, CurrencyCode, includeCodePrefix: false);

    /// <summary>
    /// Gets the Purchase Price column header text including the active currency code.
    /// </summary>
    public string PurchasePriceHeader => $"PRECIO COMPRA ({CurrencyCode})";

    /// <summary>
    /// Gets the Sale Price column header text including the active currency code.
    /// </summary>
    public string SalePriceHeader => $"PRECIO VENTA ({CurrencyCode})";

    /// <summary>
    /// Gets the attention badge caption shown inside the low-stock KPI card.
    /// </summary>
    public string LowStockAlertBadgeText => LowAndOutOfStockCount > 0 ? "¡Atención!" : "Óptimo";

    /// <summary>
    /// Gets whether at least one product currently has low or zero stock and warrants warning emphasis.
    /// </summary>
    public bool HasLowOrOutOfStockAlerts => LowAndOutOfStockCount > 0;

    /// <summary>
    /// Gets the number of currently active dropdown filters (category, status, and supplier).
    /// </summary>
    public int ActiveFilterCount
    {
        get
        {
            var count = 0;
            if (!string.IsNullOrWhiteSpace(SelectedCategoryFilter?.Value))
                count++;
            if (!string.IsNullOrWhiteSpace(SelectedStatusFilter?.Value))
                count++;
            if (SelectedSupplierFilter?.SupplierId.HasValue == true)
                count++;
            return count;
        }
    }

    /// <summary>Gets whether at least one dropdown filter (category, status, or supplier) is active.</summary>
    public bool HasActiveFilters => ActiveFilterCount > 0;

    /// <summary>Gets whether the search box currently contains non-whitespace text.</summary>
    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>Gets whether either search text or any dropdown filter is active.</summary>
    public bool HasAnyActiveCriteria => HasActiveFilters || HasSearchText;

    /// <summary>Gets whether the Low / Out of Stock alert filter is currently selected.</summary>
    public bool IsLowStockFilterActive =>
        string.Equals(SelectedStatusFilter?.Value, StatusAlerts, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets whether the full unfiltered catalog is currently displayed.</summary>
    public bool IsShowingAllProducts => !HasAnyActiveCriteria;

    /// <summary>Gets a concise tooltip summary of active dropdown filters.</summary>
    public string ActiveFiltersSummaryText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(SelectedCategoryFilter?.Value))
                parts.Add($"Categoría: {SelectedCategoryFilter.Value}");
            if (!string.IsNullOrWhiteSpace(SelectedStatusFilter?.Value))
                parts.Add($"Estado: {SelectedStatusFilter.Label}");
            if (SelectedSupplierFilter?.SupplierId.HasValue == true)
                parts.Add($"Proveedor: {SelectedSupplierFilter.Label}");

            return parts.Count > 0
                ? string.Join(" · ", parts)
                : "Sin filtros activos";
        }
    }

    /// <summary>
    /// Gets the pagination summary text describing the visible item range.
    /// </summary>
    public string PaginationInfoText
    {
        get
        {
            if (FilteredItemsCount == 0)
                return "Mostrando 0 de 0 productos";

            var start = ((CurrentPage - 1) * PageSize) + 1;
            var end = Math.Min(CurrentPage * PageSize, FilteredItemsCount);
            return $"Mostrando {start}-{end} de {FilteredItemsCount} productos";
        }
    }

    /// <summary>
    /// Gets a value indicating whether the current filter criteria yielded zero matching products.
    /// </summary>
    public bool HasNoResults => FilteredItemsCount == 0;

    /// <summary>
    /// Gets a value indicating whether navigating to the previous page is available.
    /// </summary>
    public bool CanGoPrevious => CurrentPage > 1;

    /// <summary>
    /// Gets a value indicating whether navigating to the next page is available.
    /// </summary>
    public bool CanGoNext => CurrentPage < TotalPages;

    /// <summary>Gets the sort indicator glyph for the SKU column.</summary>
    public string SkuSortIndicator => GetSortIndicator(SortSkuKey);

    /// <summary>Gets the sort indicator glyph for the Product column.</summary>
    public string NameSortIndicator => GetSortIndicator(SortNameKey);

    /// <summary>Gets the sort indicator glyph for the Category column.</summary>
    public string CategorySortIndicator => GetSortIndicator(SortCategoryKey);

    /// <summary>Gets the sort indicator glyph for the Purchase Price column.</summary>
    public string PurchasePriceSortIndicator => GetSortIndicator(SortPurchasePriceKey);

    /// <summary>Gets the sort indicator glyph for the Sale Price column.</summary>
    public string SalePriceSortIndicator => GetSortIndicator(SortSalePriceKey);

    /// <summary>Gets the sort indicator glyph for the Stock column.</summary>
    public string StockSortIndicator => GetSortIndicator(SortStockKey);

    /// <summary>
    /// Initializes a new instance of <see cref="InventoryViewModel"/> and loads initial inventory data.
    /// </summary>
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
            string.Equals(item.Category, CombosCategoryName, StringComparison.OrdinalIgnoreCase));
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
    /// Clears search and dropdown filters and returns to page 1.
    /// </summary>
    /// <summary>Clears active search/filter criteria, page rows, and status state between user sessions.</summary>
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

    [RelayCommand]
    public void ResetFilters()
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

        ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    /// <summary>
    /// Filters the table to show only low-stock and out-of-stock products.
    /// </summary>
    [RelayCommand]
    public void FilterLowStock()
    {
        ClearStatus();
        _isUpdatingFilters = true;
        try
        {
            SearchText = string.Empty;
            SelectedCategoryFilter = CategoryFilters.FirstOrDefault();
            SelectedSupplierFilter = SupplierFilters.FirstOrDefault();
            SelectedStatusFilter = StatusFilters.First(option => option.Value == StatusAlerts);
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    /// <summary>
    /// Toggles or sets sorting for the specified column key across the entire filtered result set.
    /// </summary>
    [RelayCommand]
    public void SortBy(string columnKey)
    {
        if (string.IsNullOrWhiteSpace(columnKey))
            return;

        if (string.Equals(SortColumn, columnKey, StringComparison.Ordinal))
        {
            SortAscending = !SortAscending;
        }
        else
        {
            SortColumn = columnKey;
            SortAscending = true;
        }

        NotifySortIndicators();
        ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    /// <summary>
    /// Moves pagination back one page when possible.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    public void PreviousPage()
    {
        if (!CanGoPrevious)
            return;

        CurrentPage--;
        UpdateCurrentPageSlice();
    }

    /// <summary>
    /// Advances pagination forward one page when possible.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanGoNext))]
    public void NextPage()
    {
        if (!CanGoNext)
            return;

        CurrentPage++;
        UpdateCurrentPageSlice();
    }

    /// <summary>
    /// Jumps directly to the specified page number within valid bounds.
    /// </summary>
    [RelayCommand]
    public void GoToPage(int page)
    {
        if (page < 1 || page > TotalPages || page == CurrentPage)
            return;

        CurrentPage = page;
        UpdateCurrentPageSlice();
    }

    /// <summary>
    /// Dynamically recalculates <see cref="PageSize"/> from the rendered table height in DIPs
    /// so visible product rows fill the screen without leaving unused empty space.
    /// </summary>
    /// <param name="availableTableHeightDips">Actual height in DIPs of the DataGrid viewport (header + rows).</param>
    public void UpdatePageSizeForViewportHeight(double availableTableHeightDips)
    {
        if (double.IsNaN(availableTableHeightDips) || double.IsInfinity(availableTableHeightDips) || availableTableHeightDips <= 0)
            return;

        var usableRowsHeight = Math.Max(0.0, availableTableHeightDips - TableHeaderHeightDips - 2.0);
        var fittingRows = Math.Max(DefaultPageSize, (int)Math.Floor(usableRowsHeight / TableRowHeightDips));

        if (fittingRows != PageSize)
        {
            PageSize = fittingRows;
        }
    }

    partial void OnPageSizeChanged(int value)
    {
        if (value < DefaultPageSize)
        {
            PageSize = DefaultPageSize;
            return;
        }

        TotalPages = Math.Max(1, (int)Math.Ceiling(FilteredItemsCount / (double)PageSize));
        if (CurrentPage > TotalPages)
            CurrentPage = TotalPages;
        else if (CurrentPage < 1)
            CurrentPage = 1;

        UpdateCurrentPageSlice();
    }

    /// <summary>
    /// Opens the modal product form to add a new product and optional initial stock.
    /// </summary>
    [RelayCommand]
    public void CreateProduct()
    {
        ClearStatus();
        if (!CanManageCatalog)
        {
            SetErrorStatus("Solo el empleador (administrador) puede agregar productos al catálogo.");
            return;
        }

        var defaultMinStock = _settingsService?.GetSettings().DefaultLowStockThreshold ?? 10;
        var formViewModel = new ProductFormViewModel(
            _catalogService,
            _inventoryService,
            defaultMinStock: defaultMinStock,
            currencySymbol: CurrencySymbol,
            currencyCode: CurrencyCode,
            unitOfWork: _unitOfWork);
        if (_dialogService.ShowProductForm(formViewModel))
        {
            LoadData();
            SetSuccessStatus("Producto agregado al inventario.");
        }
    }

    /// <summary>Switches the inventory table to show all products.</summary>
    [RelayCommand]
    public void ShowAllProductsTab()
    {
        if (!IsCombosTabActive)
            return;

        IsCombosTabActive = false;
        ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    /// <summary>Switches the inventory table to the dedicated Combos de mercado section.</summary>
    [RelayCommand]
    public void ShowCombosTab()
    {
        if (IsCombosTabActive)
            return;

        IsCombosTabActive = true;
        ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    /// <summary>
    /// Opens the independent market combo assembly modal that previews component stock deductions,
    /// creates the combo as a standalone inventory product, and deducts component stocks atomically.
    /// </summary>
    [RelayCommand]
    public void CreateMarketCombo()
    {
        ClearStatus();
        if (!CanManageCatalog)
        {
            SetErrorStatus("Solo el empleador (administrador) puede crear combos de mercado.");
            return;
        }

        var settings = _settingsService?.GetSettings();
        var defaultMinStock = Math.Min(2, settings?.DefaultLowStockThreshold ?? 2);
        var formViewModel = new MarketComboFormViewModel(
            _inventoryService,
            currencyCode: CurrencyCode,
            defaultMinStock: defaultMinStock,
            barcodeService: _barcodeService,
            dialogService: _dialogService,
            pdfExportService: _pdfExportService,
            printerService: _printerService,
            businessName: settings?.BusinessName);

        if (_dialogService.ShowMarketComboForm(formViewModel) && formViewModel.CreatedResult != null)
        {
            var result = formViewModel.CreatedResult;
            LoadData();
            IsCombosTabActive = true;
            ApplyFiltersAndPagination(resetToFirstPage: true);

            if (formViewModel.OpenBarcodeAfterSave && HasBarcodeService)
            {
                var createdCombo = _allItems.FirstOrDefault(p => p.ProductId == result.ComboProductId);
                if (createdCombo != null)
                    OpenProductBarcode(createdCombo);
            }

            SetSuccessStatus(
                $"Combo \"{result.ComboName}\" ({result.ComboSku}) creado con {result.AssembledQuantity} u. y stock descontado en {result.Deductions.Count} componente(s).");
        }
    }

    /// <summary>
    /// Increments the product's stock by 1 unit directly from the table row without opening the product editor.
    /// </summary>
    [RelayCommand]
    public void QuickIncreaseStock(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        try
        {
            var modification = _inventoryService.AdjustStockQuick(item.ProductId, 1);
            LoadData();
            SetSuccessStatus($"Stock de \"{item.ProductName}\" actualizado a {modification.NewStock} u. (+1).");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Decrements the product's stock by 1 unit directly from the table row without opening the product editor.
    /// </summary>
    [RelayCommand]
    public void QuickDecreaseStock(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        try
        {
            var modification = _inventoryService.AdjustStockQuick(item.ProductId, -1);
            LoadData();
            SetSuccessStatus($"Stock de \"{item.ProductName}\" actualizado a {modification.NewStock} u. (-1).");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Opens the quick stock adjustment dialog to add or reduce a custom quantity without editing product metadata.
    /// </summary>
    [RelayCommand]
    public void OpenStockAdjustment(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        var formViewModel = new StockAdjustmentFormViewModel(_inventoryService, item, startAsAddition: true);
        if (_dialogService.ShowStockAdjustmentForm(formViewModel) && formViewModel.AppliedModification != null)
        {
            LoadData();
            var mod = formViewModel.AppliedModification;
            SetSuccessStatus($"Stock de \"{item.ProductName}\" ajustado ({mod.SignedDeltaText}) a {mod.NewStock} u.");
        }
    }

    /// <summary>
    /// Opens the dispatch ticket dialog to register a product shipping exit and optionally print an 80 mm thermal ticket.
    /// </summary>
    [RelayCommand]
    public void OpenDispatchTicket(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        if (item.TotalStock <= 0)
        {
            SetErrorStatus($"No hay stock disponible de \"{item.ProductName}\" para registrar un envío.");
            return;
        }

        if (_dispatchService == null)
        {
            SetErrorStatus("El servicio de envíos no está disponible en esta sesión.");
            return;
        }

        var formViewModel = new DispatchTicketFormViewModel(
            _dispatchService,
            item,
            _settingsService,
            CurrencyCode,
            dialogService: _dialogService);

        if (_dialogService.ShowDispatchTicketForm(formViewModel) && formViewModel.CreatedOrder != null)
        {
            LoadData();
            DispatchCreated?.Invoke();
            SetSuccessStatus($"Envío {formViewModel.CreatedOrder.FolioCode} creado en Pendiente de revisión (revíselo en la pestaña Envíos).");
        }
    }

    /// <summary>Gets whether QR code generation is configured.</summary>
    public bool HasQrService => _qrCodeService != null;

    /// <summary>Gets whether QR code reading and verification is configured.</summary>
    public bool HasQrScannerService => _qrScannerService != null;

    /// <summary>Gets whether Code 128 and EAN-13 barcode generation is configured.</summary>
    public bool HasBarcodeService => _barcodeService != null;

    /// <summary>Gets whether E6.4 barcode reading and quick stock/sales capture is configured.</summary>
    public bool HasBarcodeScannerService => _barcodeScannerService != null;

    /// <summary>Gets whether at least one QR or barcode action is configured for the Codes dropdown menu.</summary>
    public bool HasAnyCodeAction => HasQrService || HasQrScannerService || HasBarcodeService || HasBarcodeScannerService;

    /// <summary>Gets whether at least one QR separator should be shown between QR and Barcode menu items.</summary>
    public bool ShowCodesMenuSeparator => (HasQrService || HasQrScannerService) && (HasBarcodeService || HasBarcodeScannerService);

    /// <summary>
    /// Opens the E6.4 barcode scanner modal to look up products, register quick sales, adjust stock on the fly,
    /// or jump directly to a scanned SKU inside the inventory table.
    /// </summary>
    [RelayCommand]
    public void OpenBarcodeScanner()
    {
        ClearStatus();
        if (_barcodeScannerService == null)
        {
            SetErrorStatus("El servicio de lectura de códigos de barras no está disponible.");
            return;
        }

        var vm = new BarcodeScannerViewModel(
            _barcodeScannerService,
            _inventoryService,
            _dialogService,
            _barcodeImageReader,
            _settingsService,
            allowLocateProduct: true,
            windowTitle: "Leer código de barras");
        _dialogService.ShowBarcodeScanner(vm);

        if (vm.DidModifyInventory)
            LoadData();

        if (!string.IsNullOrWhiteSpace(vm.LocatedProductSku))
        {
            _isUpdatingFilters = true;
            try
            {
                SelectedCategoryFilter = CategoryFilters.FirstOrDefault();
                SelectedStatusFilter = StatusFilters[0];
                SelectedSupplierFilter = SupplierFilters.FirstOrDefault();
                SearchText = vm.LocatedProductSku;
            }
            finally
            {
                _isUpdatingFilters = false;
            }

            ApplyFiltersAndPagination(resetToFirstPage: true);
            SetSuccessStatus($"Producto ubicado mediante código de barras: {vm.LocatedProductSku}.");
        }
    }

    /// <summary>
    /// Opens the Code 128 / EAN-13 barcode label preview modal for the selected product row.
    /// </summary>
    [RelayCommand]
    public void OpenProductBarcode(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        if (_barcodeService == null)
        {
            SetErrorStatus("El servicio de generación de códigos de barras no está disponible.");
            return;
        }

        var vm = new BarcodeLabelViewModel(
            _barcodeService,
            _dialogService,
            product: item,
            pdfExportService: _pdfExportService,
            printerService: _printerService,
            settingsService: _settingsService,
            currencyCode: CurrencyCode);
        _dialogService.ShowBarcodeLabel(vm);
    }

    /// <summary>
    /// Opens the barcode label studio modal to generate custom labels or export a batch A4 PDF sheet
    /// for all currently visible inventory products.
    /// </summary>
    [RelayCommand]
    public void OpenBarcodeStudio()
    {
        ClearStatus();
        if (_barcodeService == null)
        {
            SetErrorStatus("El servicio de generación de códigos de barras no está disponible.");
            return;
        }

        var vm = new BarcodeLabelViewModel(
            _barcodeService,
            _dialogService,
            product: null,
            pdfExportService: _pdfExportService,
            printerService: _printerService,
            settingsService: _settingsService,
            currencyCode: CurrencyCode,
            batchProducts: _filteredItems);
        _dialogService.ShowBarcodeLabel(vm);
    }

    /// <summary>
    /// Opens the QR scanner modal to verify product, dispatch, movement, or custom QR codes
    /// and optionally filter the inventory table to a scanned product.
    /// </summary>
    [RelayCommand]
    public void OpenQrScanner()
    {
        ClearStatus();
        if (_qrScannerService == null)
        {
            SetErrorStatus("El servicio de lectura de QR no está disponible.");
            return;
        }

        var vm = new QrScannerViewModel(
            _qrScannerService,
            _dialogService,
            _qrImageReader,
            _dispatchService,
            _authService,
            allowLocateProduct: true,
            allowLocateDispatch: false,
            windowTitle: "Leer y verificar código QR");
        _dialogService.ShowQrScanner(vm);

        if (vm.DidModifyDispatches)
        {
            LoadData();
            DispatchCreated?.Invoke();
        }

        if (!string.IsNullOrWhiteSpace(vm.LocatedProductSku))
        {
            _isUpdatingFilters = true;
            try
            {
                SelectedCategoryFilter = CategoryFilters.FirstOrDefault();
                SelectedStatusFilter = StatusFilters[0];
                SelectedSupplierFilter = SupplierFilters.FirstOrDefault();
                SearchText = vm.LocatedProductSku;
            }
            finally
            {
                _isUpdatingFilters = false;
            }

            ApplyFiltersAndPagination(resetToFirstPage: true);
            SetSuccessStatus($"Producto ubicado mediante código QR: {vm.LocatedProductSku}.");
        }
    }

    /// <summary>
    /// Opens the QR preview modal displaying a product QR code encoding SKU and product ID.
    /// </summary>
    [RelayCommand]
    public void OpenProductQr(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        if (_qrCodeService == null)
        {
            SetErrorStatus("El servicio de generación de QR no está disponible.");
            return;
        }

        var artifact = _qrCodeService.CreateProductQr(item, CurrencyCode);
        var vm = new QrCodePreviewViewModel(
            _qrCodeService,
            _dialogService,
            artifact,
            _printerService,
            _settingsService,
            "Código QR de Producto");
        _dialogService.ShowQrCodePreview(vm);
    }

    /// <summary>
    /// Opens the custom/normal QR generator modal for creating arbitrary store, WhatsApp, or catalog QR codes.
    /// </summary>
    [RelayCommand]
    public void OpenCustomQrGenerator()
    {
        ClearStatus();
        if (_qrCodeService == null)
        {
            SetErrorStatus("El servicio de generación de QR no está disponible.");
            return;
        }

        var vm = new QrCodePreviewViewModel(
            _qrCodeService,
            _dialogService,
            initialArtifact: null,
            _printerService,
            _settingsService,
            "Generar código QR");
        _dialogService.ShowQrCodePreview(vm);
    }

    /// <summary>
    /// Opens the modal product form for the row represented by <paramref name="item"/>.
    /// </summary>
    [RelayCommand]
    public void EditProductByItem(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        if (!CanManageCatalog)
        {
            SetErrorStatus("Solo el empleador (administrador) puede editar productos del catálogo.");
            return;
        }

        var product = _catalogService.GetAllProducts().FirstOrDefault(p => p.Id == item.ProductId);
        if (product == null)
        {
            SetErrorStatus("No se encontró el producto seleccionado.");
            return;
        }

        var formViewModel = new ProductFormViewModel(
            _catalogService,
            _inventoryService,
            product,
            currencySymbol: CurrencySymbol,
            currencyCode: CurrencyCode,
            unitOfWork: _unitOfWork);
        if (_dialogService.ShowProductForm(formViewModel))
        {
            LoadData();
            SetSuccessStatus("Producto actualizado correctamente.");
        }
    }

    /// <summary>
    /// Requests confirmation and deletes the product represented by <paramref name="item"/> when allowed.
    /// </summary>
    [RelayCommand]
    public void DeleteProductByItem(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        if (!CanManageCatalog)
        {
            SetErrorStatus("Solo el empleador (administrador) puede eliminar productos del catálogo.");
            return;
        }

        if (!_dialogService.Confirm(
            $"Se eliminará \"{item.ProductName}\" ({item.ProductSku}) del inventario.",
            "¿Eliminar producto?"))
        {
            return;
        }

        try
        {
            _catalogService.DeleteProduct(item.ProductId);
            LoadData();
            SetSuccessStatus("Producto eliminado correctamente.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Exports all currently filtered and sorted inventory items to a user-selected CSV file.
    /// </summary>
    [RelayCommand]
    public void ExportCsv()
    {
        ClearStatus();
        if (_filteredItems.Count == 0)
        {
            SetErrorStatus("No hay productos visibles para exportar.");
            return;
        }

        var targetPath = _dialogService.ShowSaveFileDialog(
            "inventario_productos.csv",
            "Archivo CSV (*.csv)|*.csv");

        if (string.IsNullOrWhiteSpace(targetPath))
            return;

        try
        {
            var csv = _exportService.GenerateInventoryCsv(_filteredItems);
            File.WriteAllText(targetPath, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            SetSuccessStatus("Archivo CSV exportado correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo guardar el archivo CSV: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports all currently filtered and sorted inventory items to a formatted Excel workbook.
    /// </summary>
    [RelayCommand]
    public void ExportExcel()
    {
        ClearStatus();
        if (_excelExportService == null)
        {
            SetErrorStatus("El servicio de exportación Excel no está disponible.");
            return;
        }

        if (_filteredItems.Count == 0)
        {
            SetErrorStatus("No hay productos visibles para exportar.");
            return;
        }

        var targetPath = _dialogService.ShowSaveFileDialog(
            "inventario_productos.xlsx",
            "Libro de Excel (*.xlsx)|*.xlsx");

        if (string.IsNullOrWhiteSpace(targetPath))
            return;

        try
        {
            var settings = _settingsService?.GetSettings();
            var excelBytes = _excelExportService.GenerateInventoryExcel(
                _filteredItems,
                settings?.BusinessName,
                CurrencyCode);
            File.WriteAllBytes(targetPath, excelBytes);
            SetSuccessStatus("Archivo Excel exportado correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo guardar el archivo Excel: {ex.Message}");
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_isUpdatingFilters)
            ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    partial void OnSelectedCategoryFilterChanged(StringFilterOption? value)
    {
        if (!_isUpdatingFilters)
            ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    partial void OnSelectedStatusFilterChanged(StringFilterOption? value)
    {
        if (!_isUpdatingFilters)
            ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    partial void OnSelectedSupplierFilterChanged(SupplierFilterOption? value)
    {
        if (!_isUpdatingFilters)
            ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    /// <summary>
    /// Filters and sorts the cached inventory collection and updates page bounds.
    /// </summary>
    private void ApplyFiltersAndPagination(bool resetToFirstPage)
    {
        var term = SearchText.Trim();
        var categoryFilter = SelectedCategoryFilter?.Value;
        var statusFilter = SelectedStatusFilter?.Value;
        var supplierFilterId = SelectedSupplierFilter?.SupplierId;

        IEnumerable<ProductStockSummaryDto> query = _allItems.Where(item =>
        {
            var matchesTab = !IsCombosTabActive
                || string.Equals(item.Category, CombosCategoryName, StringComparison.OrdinalIgnoreCase);

            var matchesTerm = string.IsNullOrEmpty(term)
                || item.ProductName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || item.ProductSku.Contains(term, StringComparison.OrdinalIgnoreCase)
                || item.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
                || item.SupplierName.Contains(term, StringComparison.OrdinalIgnoreCase);

            var matchesCategory = string.IsNullOrEmpty(categoryFilter)
                || string.Equals(item.Category, categoryFilter, StringComparison.OrdinalIgnoreCase);

            var matchesSupplier = !supplierFilterId.HasValue
                || item.SupplierId == supplierFilterId.Value;

            var matchesStatus = statusFilter switch
            {
                null => true,
                StatusAlerts => item.IsLowStock || item.IsOutOfStock,
                _ => string.Equals(item.StockStatusLabel, statusFilter, StringComparison.Ordinal)
            };

            return matchesTab && matchesTerm && matchesCategory && matchesSupplier && matchesStatus;
        });

        query = ApplySort(query);
        _filteredItems = query.ToList();
        FilteredItemsCount = _filteredItems.Count;
        TotalPages = Math.Max(1, (int)Math.Ceiling(FilteredItemsCount / (double)PageSize));

        if (resetToFirstPage || CurrentPage < 1)
            CurrentPage = 1;
        else if (CurrentPage > TotalPages)
            CurrentPage = TotalPages;

        UpdateCurrentPageSlice();
        NotifyFilterIndicators();
    }

    /// <summary>
    /// Applies the active sort column and direction to the filtered sequence.
    /// </summary>
    private IEnumerable<ProductStockSummaryDto> ApplySort(IEnumerable<ProductStockSummaryDto> query)
    {
        return SortColumn switch
        {
            SortSkuKey => SortAscending
                ? query.OrderBy(i => i.ProductSku, StringComparer.OrdinalIgnoreCase)
                : query.OrderByDescending(i => i.ProductSku, StringComparer.OrdinalIgnoreCase),
            SortNameKey => SortAscending
                ? query.OrderBy(i => i.ProductName, StringComparer.OrdinalIgnoreCase)
                : query.OrderByDescending(i => i.ProductName, StringComparer.OrdinalIgnoreCase),
            SortCategoryKey => SortAscending
                ? query.OrderBy(i => i.Category, StringComparer.OrdinalIgnoreCase)
                : query.OrderByDescending(i => i.Category, StringComparer.OrdinalIgnoreCase),
            SortPurchasePriceKey => SortAscending
                ? query.OrderBy(i => i.PurchasePrice)
                : query.OrderByDescending(i => i.PurchasePrice),
            SortSalePriceKey => SortAscending
                ? query.OrderBy(i => i.SalePrice)
                : query.OrderByDescending(i => i.SalePrice),
            SortStockKey => SortAscending
                ? query.OrderBy(i => i.TotalStock)
                : query.OrderByDescending(i => i.TotalStock),
            _ => query
        };
    }

    /// <summary>
    /// Updates <see cref="PagedItems"/>, <see cref="PageNumbers"/>, and pagination state notifications for <see cref="CurrentPage"/>.
    /// </summary>
    private void UpdateCurrentPageSlice()
    {
        PagedItems.Clear();
        foreach (var item in _filteredItems.Skip((CurrentPage - 1) * PageSize).Take(PageSize))
        {
            PagedItems.Add(item);
        }

        PageNumbers.Clear();
        for (var i = 1; i <= TotalPages; i++)
        {
            PageNumbers.Add(new PageNumberItem(i, i == CurrentPage));
        }

        OnPropertyChanged(nameof(PaginationInfoText));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    private string GetSortIndicator(string columnKey)
    {
        if (!string.Equals(SortColumn, columnKey, StringComparison.Ordinal))
            return "↕";

        return SortAscending ? "↑" : "↓";
    }

    private void NotifySortIndicators()
    {
        OnPropertyChanged(nameof(SkuSortIndicator));
        OnPropertyChanged(nameof(NameSortIndicator));
        OnPropertyChanged(nameof(CategorySortIndicator));
        OnPropertyChanged(nameof(PurchasePriceSortIndicator));
        OnPropertyChanged(nameof(SalePriceSortIndicator));
        OnPropertyChanged(nameof(StockSortIndicator));
    }

    private void NotifyFilterIndicators()
    {
        OnPropertyChanged(nameof(ActiveFilterCount));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(HasSearchText));
        OnPropertyChanged(nameof(HasAnyActiveCriteria));
        OnPropertyChanged(nameof(IsLowStockFilterActive));
        OnPropertyChanged(nameof(IsShowingAllProducts));
        OnPropertyChanged(nameof(ActiveFiltersSummaryText));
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
