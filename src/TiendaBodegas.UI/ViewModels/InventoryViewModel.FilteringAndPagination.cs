using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.UI.ViewModels;

public partial class InventoryViewModel
{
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

    public bool HasActiveFilters => ActiveFilterCount > 0;

    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    public bool HasAnyActiveCriteria => HasActiveFilters || HasSearchText;

    public bool IsLowStockFilterActive =>
        string.Equals(SelectedStatusFilter?.Value, StatusAlerts, StringComparison.OrdinalIgnoreCase);

    public bool IsShowingAllProducts => !HasAnyActiveCriteria;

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

    public bool HasNoResults => FilteredItemsCount == 0;

    public bool CanGoPrevious => CurrentPage > 1;

    public bool CanGoNext => CurrentPage < TotalPages;

    public string SkuSortIndicator => GetSortIndicator(SortSkuKey);

    public string NameSortIndicator => GetSortIndicator(SortNameKey);

    public string CategorySortIndicator => GetSortIndicator(SortCategoryKey);

    public string PurchasePriceSortIndicator => GetSortIndicator(SortPurchasePriceKey);

    public string SalePriceSortIndicator => GetSortIndicator(SortSalePriceKey);

    public string StockSortIndicator => GetSortIndicator(SortStockKey);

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

    [RelayCommand]
    public void ShowAllProductsTab()
    {
        if (!IsCombosTabActive)
            return;

        IsCombosTabActive = false;
        ApplyFiltersAndPagination(resetToFirstPage: true);
    }

    [RelayCommand]
    public void ShowCombosTab()
    {
        if (IsCombosTabActive)
            return;

        IsCombosTabActive = true;
        ApplyFiltersAndPagination(resetToFirstPage: true);
    }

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

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    public void PreviousPage()
    {
        if (!CanGoPrevious)
            return;

        CurrentPage--;
        UpdateCurrentPageSlice();
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    public void NextPage()
    {
        if (!CanGoNext)
            return;

        CurrentPage++;
        UpdateCurrentPageSlice();
    }

    [RelayCommand]
    public void GoToPage(int page)
    {
        if (page < 1 || page > TotalPages || page == CurrentPage)
            return;

        CurrentPage = page;
        UpdateCurrentPageSlice();
    }

    /// <summary>
    /// Recalculates <see cref="PageSize"/> from the rendered DataGrid height in DIPs so visible rows fill the viewport.
    /// </summary>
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

    private void ApplyFiltersAndPagination(bool resetToFirstPage)
    {
        var term = SearchText.Trim();
        var categoryFilter = SelectedCategoryFilter?.Value;
        var statusFilter = SelectedStatusFilter?.Value;
        var supplierFilterId = SelectedSupplierFilter?.SupplierId;

        IEnumerable<ProductStockSummaryDto> query = _allItems.Where(item =>
        {
            var matchesTab = !IsCombosTabActive
                || item.IsMarketCombo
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
}
