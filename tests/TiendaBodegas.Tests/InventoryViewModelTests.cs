using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Infrastructure.Persistence.Json;
using TiendaBodegas.Infrastructure.Persistence.Repositories;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Unit and integration tests covering unified <see cref="InventoryViewModel"/> KPIs, filtering, sorting, pagination, CSV export, and stock synchronization.
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class InventoryViewModelTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary directory for each test execution.
    /// </summary>
    public InventoryViewModelTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasInvTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies that KPI metrics match the seeded catalog dataset (100 products, 13 alerts, 4 categories).
    /// </summary>
    [Fact]
    public void KpiProperties_WithPrototypeSeedData_CalculateExpectedTotals()
    {
        using var provider = BuildSeededProvider();
        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var summary = inventoryService.GetProductStockSummary().ToList();
        var expectedTotalValue = summary.Sum(item => item.SalePrice * item.TotalStock);
        var vm = provider.GetRequiredService<InventoryViewModel>();

        Assert.Equal(100, vm.TotalProductsCount);
        Assert.Equal(13, vm.LowAndOutOfStockCount);
        Assert.Equal(4, vm.ActiveCategoriesCount);
        Assert.Equal(expectedTotalValue, vm.EstimatedTotalValue);
        Assert.Equal(CurrencyFormatter.Format(expectedTotalValue, "USD", includeCodePrefix: false), vm.FormattedEstimatedValue);
        Assert.Equal("¡Atención!", vm.LowStockAlertBadgeText);
    }

    /// <summary>
    /// Verifies that KPI click commands filter alert items and reset all filters cleanly.
    /// </summary>
    [Fact]
    public void KpiCommands_FilterLowStockAndResetFilters_UpdateVisibleItems()
    {
        using var provider = BuildSeededProvider();
        var vm = provider.GetRequiredService<InventoryViewModel>();

        vm.FilterLowStockCommand.Execute(null);
        Assert.Equal(13, vm.FilteredItemsCount);
        Assert.Equal(3, vm.TotalPages);
        Assert.All(vm.PagedItems, item => Assert.True(item.IsLowStock || item.IsOutOfStock));

        vm.ResetFiltersCommand.Execute(null);
        Assert.Equal(100, vm.FilteredItemsCount);
        Assert.Equal(6, vm.PagedItems.Count);
        Assert.Equal(17, vm.TotalPages);
    }

    /// <summary>
    /// Verifies live search and Category, Status, and Supplier dropdown filters independently and combined.
    /// </summary>
    [Fact]
    public void SearchAndDropdownFilters_FilterByTextCategoryStatusAndSupplier()
    {
        using var provider = BuildSeededProvider();
        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var allItems = inventoryService.GetProductStockSummary().ToList();
        var expectedBeveragesCount = allItems.Count(i => string.Equals(i.Category, "Bebidas", StringComparison.OrdinalIgnoreCase));
        var expectedBeveragesInStockCount = allItems.Count(i =>
            string.Equals(i.Category, "Bebidas", StringComparison.OrdinalIgnoreCase) && !i.IsLowStock && !i.IsOutOfStock);
        var expectedOutOfStockCount = allItems.Count(i => i.IsOutOfStock);
        var expectedHomeSupplierCount = allItems.Count(i => i.SupplierName.Contains("Hogar", StringComparison.OrdinalIgnoreCase));
        var vm = provider.GetRequiredService<InventoryViewModel>();

        vm.SearchText = "Espresso";
        var bySearch = Assert.Single(vm.PagedItems);
        Assert.Equal("SKU-10482", bySearch.ProductSku);

        vm.ResetFiltersCommand.Execute(null);
        vm.SelectedCategoryFilter = vm.CategoryFilters.First(c => c.Value == "Bebidas");
        Assert.Equal(expectedBeveragesCount, vm.FilteredItemsCount);

        vm.SelectedStatusFilter = vm.StatusFilters.First(s => s.Value == InventoryViewModel.StatusInStock);
        Assert.Equal(expectedBeveragesInStockCount, vm.FilteredItemsCount);
        Assert.All(vm.PagedItems, item =>
        {
            Assert.Equal("Bebidas", item.Category);
            Assert.False(item.IsLowStock);
            Assert.False(item.IsOutOfStock);
        });

        vm.ResetFiltersCommand.Execute(null);
        vm.SelectedStatusFilter = vm.StatusFilters.First(s => s.Value == InventoryViewModel.StatusOutOfStock);
        Assert.Equal(expectedOutOfStockCount, vm.FilteredItemsCount);
        Assert.All(vm.PagedItems, item => Assert.Equal(0, item.TotalStock));

        vm.ResetFiltersCommand.Execute(null);
        vm.SelectedSupplierFilter = vm.SupplierFilters.First(s => s.Label.Contains("Hogar"));
        Assert.Equal(expectedHomeSupplierCount, vm.FilteredItemsCount);
    }

    /// <summary>
    /// Verifies that sorting applies across the full filtered set before pagination slicing.
    /// </summary>
    [Fact]
    public void SortByCommand_SortsAcrossAllPagesAscendingAndDescending()
    {
        using var provider = BuildSeededProvider();
        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var allItems = inventoryService.GetProductStockSummary().ToList();
        var expectedMinSalePrice = allItems.Min(i => i.SalePrice);
        var expectedMaxSalePrice = allItems.Max(i => i.SalePrice);
        var vm = provider.GetRequiredService<InventoryViewModel>();

        vm.SortByCommand.Execute(InventoryViewModel.SortSalePriceKey);
        Assert.Equal("↑", vm.SalePriceSortIndicator);
        Assert.Equal(expectedMinSalePrice, vm.PagedItems.First().SalePrice);

        vm.SortByCommand.Execute(InventoryViewModel.SortSalePriceKey);
        Assert.Equal("↓", vm.SalePriceSortIndicator);
        Assert.Equal(expectedMaxSalePrice, vm.PagedItems.First().SalePrice);

        vm.SortByCommand.Execute(InventoryViewModel.SortStockKey);
        Assert.Equal("↑", vm.StockSortIndicator);
        Assert.Equal(0, vm.PagedItems.First().TotalStock);
    }

    /// <summary>
    /// Verifies page slicing, page indicator text, and forward/backward/jump pagination commands.
    /// </summary>
    [Fact]
    public void PaginationCommands_NavigatePagesAndUpdateInfoText()
    {
        using var provider = BuildSeededProvider();
        var vm = provider.GetRequiredService<InventoryViewModel>();

        Assert.Equal(1, vm.CurrentPage);
        Assert.Equal(17, vm.TotalPages);
        Assert.Equal("Mostrando 1-6 de 100 productos", vm.PaginationInfoText);
        Assert.False(vm.CanGoPrevious);
        Assert.True(vm.CanGoNext);

        vm.NextPageCommand.Execute(null);
        Assert.Equal(2, vm.CurrentPage);
        Assert.Equal(6, vm.PagedItems.Count);
        Assert.Equal("Mostrando 7-12 de 100 productos", vm.PaginationInfoText);
        Assert.True(vm.CanGoPrevious);
        Assert.True(vm.CanGoNext);

        vm.GoToPageCommand.Execute(vm.TotalPages);
        Assert.Equal(17, vm.CurrentPage);
        Assert.Equal(4, vm.PagedItems.Count);
        Assert.Equal("Mostrando 97-100 de 100 productos", vm.PaginationInfoText);
        Assert.True(vm.CanGoPrevious);
        Assert.False(vm.CanGoNext);

        vm.GoToPageCommand.Execute(1);
        Assert.Equal(1, vm.CurrentPage);

        vm.SearchText = "Inexistente-XYZ";
        Assert.True(vm.HasNoResults);
        Assert.Equal("Mostrando 0 de 0 productos", vm.PaginationInfoText);
    }

    /// <summary>
    /// Verifies that <see cref="InventoryViewModel.UpdatePageSizeForViewportHeight"/> expands visible rows
    /// to fill the available screen height and recalculates pagination bounds cleanly.
    /// </summary>
    [Fact]
    public void UpdatePageSizeForViewportHeight_ExpandsRowsToFillScreenAndAdjustsPagination()
    {
        using var provider = BuildSeededProvider();
        var vm = provider.GetRequiredService<InventoryViewModel>();

        Assert.Equal(InventoryViewModel.DefaultPageSize, vm.PageSize);
        Assert.Equal(6, vm.PagedItems.Count);
        Assert.Equal(17, vm.TotalPages);

        // Simulate 1080p maximized DataGrid height (~720 DIPs -> (720 - 44) / 48 = 14 rows)
        vm.GoToPageCommand.Execute(vm.TotalPages);
        Assert.Equal(17, vm.CurrentPage);

        vm.UpdatePageSizeForViewportHeight(720.0);

        Assert.Equal(14, vm.PageSize);
        Assert.Equal(8, vm.TotalPages);
        Assert.Equal(8, vm.CurrentPage);
        Assert.Equal(2, vm.PagedItems.Count);
        Assert.Equal("Mostrando 99-100 de 100 productos", vm.PaginationInfoText);

        vm.GoToPageCommand.Execute(1);
        Assert.Equal(14, vm.PagedItems.Count);
        Assert.Equal("Mostrando 1-14 de 100 productos", vm.PaginationInfoText);

        // Small heights never drop below DefaultPageSize (6)
        vm.UpdatePageSizeForViewportHeight(180.0);
        Assert.Equal(InventoryViewModel.DefaultPageSize, vm.PageSize);
        Assert.Equal(17, vm.TotalPages);
        Assert.Equal(6, vm.PagedItems.Count);
    }

    /// <summary>
    /// Verifies row deletion error handling on products with movements and successful deletion on unused products.
    /// </summary>
    [Fact]
    public void DeleteProductByItemCommand_RespectsMovementGuardAndUpdatesCounts()
    {
        var context = new JsonDataContext(_tempDirectory);
        var supplierRepo = new SupplierRepository(context);
        var productRepo = new ProductRepository(context);
        var movementRepo = new StockMovementRepository(context);
        var catalog = new CatalogManager(productRepo, supplierRepo, movementRepo);
        var inventory = new InventoryManager(movementRepo, productRepo, supplierRepo);
        var exporter = new InventoryCsvExporter();
        var dialog = new StubInventoryDialogService { ConfirmResult = true };

        var usedProduct = catalog.CreateProduct("Arroz 1kg", "ARR-001", "Alimentos", null, 1.50m, 2.50m, 5);
        var unusedProduct = catalog.CreateProduct("Sal 1kg", "SAL-001", "Alimentos", null, 0.50m, 1.00m, 5);
        inventory.RegisterEntry(usedProduct.Id, 10, "Compra lote #1");

        var vm = new InventoryViewModel(catalog, inventory, exporter, dialog);
        var observedCount = 0;
        vm.TotalProductCountChanged += count => observedCount = count;

        var usedSummary = vm.PagedItems.First(i => i.ProductId == usedProduct.Id);
        vm.DeleteProductByItemCommand.Execute(usedSummary);
        Assert.True(vm.IsErrorMessage);
        Assert.Contains("movimientos", vm.StatusMessage);
        Assert.Equal(2, vm.TotalProductsCount);

        var unusedSummary = vm.PagedItems.First(i => i.ProductId == unusedProduct.Id);
        vm.DeleteProductByItemCommand.Execute(unusedSummary);
        Assert.False(vm.IsErrorMessage);
        Assert.Equal(1, vm.TotalProductsCount);
        Assert.Equal(1, observedCount);
    }

    /// <summary>
    /// Verifies RFC-4180 CSV escaping and file generation from <see cref="InventoryViewModel.ExportCsvCommand"/>.
    /// </summary>
    [Fact]
    public void ExportCsvCommand_AndCsvExporter_GenerateEscapedCsvAndWriteFile()
    {
        var exporter = new InventoryCsvExporter();
        var items = new[]
        {
            new ProductStockSummaryDto(
                1,
                "SKU-01",
                "Café \"Especial\", 1kg",
                "Alimentos",
                null,
                "Proveedor, S.A.",
                5.50m,
                9.25m,
                10,
                15,
                false,
                false,
                "En Stock")
        };

        var csv = exporter.GenerateInventoryCsv(items);
        Assert.Contains("\"Café \"\"Especial\"\", 1kg\"", csv);
        Assert.Contains("\"Proveedor, S.A.\"", csv);
        Assert.Contains("5.50,9.25,15,10,En Stock", csv);

        var context = new JsonDataContext(_tempDirectory);
        var supplierRepo = new SupplierRepository(context);
        var productRepo = new ProductRepository(context);
        var movementRepo = new StockMovementRepository(context);
        var catalog = new CatalogManager(productRepo, supplierRepo, movementRepo);
        var inventory = new InventoryManager(movementRepo, productRepo, supplierRepo);
        var product = catalog.CreateProduct("Té Verde", "TEA-001", "Bebidas", null, 3.00m, 6.00m, 10);
        inventory.RegisterEntry(product.Id, 20, "Inicial");

        var exportPath = Path.Combine(_tempDirectory, "export.csv");
        var dialog = new StubInventoryDialogService { SaveFilePathResult = exportPath };
        var vm = new InventoryViewModel(catalog, inventory, exporter, dialog);

        vm.ExportCsvCommand.Execute(null);

        Assert.False(vm.IsErrorMessage);
        Assert.True(File.Exists(exportPath));
        var fileContent = File.ReadAllText(exportPath);
        Assert.Contains("TEA-001,Té Verde,Bebidas,Sin proveedor,3.00,6.00,20,10,En Stock", fileContent);
    }

    [Fact]
    public void CsvExporter_NeutralizesFormulaInjectionAcrossExports_AndPreservesPureNumericColumns()
    {
        var exporter = new InventoryCsvExporter();

        var inventoryCsv = exporter.GenerateInventoryCsv(new[]
        {
            new ProductStockSummaryDto(
                1,
                "=1+1",
                "=HYPERLINK(\"http://ejemplo\",\"Ver\")",
                "+cmd|'/C calc'!A0",
                null,
                "  -2+3",
                5.50m,
                9.25m,
                10,
                15,
                false,
                false,
                "@SUM(A1:A2)"),
            new ProductStockSummaryDto(
                2,
                "\t=TAB",
                "\r=CR",
                "Normal",
                null,
                "Proveedor",
                1.00m,
                2.00m,
                1,
                5,
                false,
                false,
                "En Stock")
        });

        Assert.Contains("'=1+1,\"'=HYPERLINK(\"\"http://ejemplo\"\",\"\"Ver\"\")\",'+cmd|'/C calc'!A0,'  -2+3,5.50,9.25,15,10,'@SUM(A1:A2)", inventoryCsv);
        Assert.Contains("'\t=TAB,\"'\r=CR\",Normal,Proveedor,1.00,2.00,5,1,En Stock", inventoryCsv);

        var valuationCsv = exporter.GenerateValuationCsv(new[]
        {
            new CategoryValuationDto("=IMPORTXML()", 2, 5, 150.00m, 100.00m, -50.00m)
        });
        Assert.Contains("'=IMPORTXML(),2,5,150.00,100.00,-50.00", valuationCsv);
        Assert.Contains("TOTAL,2,5,150.00,100.00,-50.00", valuationCsv);

        var lowRotationCsv = exporter.GenerateLowRotationCsv(new[]
        {
            new LowRotationProductDto(1, "+SKU", "-Prod", "@Cat", 3, null, null)
        });
        Assert.Contains("'+SKU,'-Prod,'@Cat,3,Sin movimientos,—", lowRotationCsv);

        var modDate = new DateTime(2026, 12, 10, 14, 30, 0);
        var modificationsCsv = exporter.GenerateModificationsCsv(new[]
        {
            new ProductModificationDto(1, modDate, 1, "SKU-1", "Prod", "Ajuste", -2, 10, 8, "+Admin", "=1+1", null)
        });
        Assert.Contains("2026-12-10 14:30,SKU-1,Prod,Ajuste,'-2,10,8,'+Admin,'=1+1,", modificationsCsv);

        var auditCsv = exporter.GenerateEmployeeAuditCsv(new[]
        {
            new EmployeeAuditEventDto(modDate, null, "@User", "Ventas", "Venta", "SKU-1", "Prod", 3, -12.50m, "  +REF", "\t=DDE()")
        });
        Assert.Contains("2026-12-10 14:30,'@User,,Ventas,Venta,'  +REF,SKU-1,Prod,'+3,-12.50,'\t=DDE()", auditCsv);
    }

    /// <summary>
    /// Verifies that <see cref="ProductFormViewModel"/> registers initial stock on create and delta adjustments on edit.
    /// </summary>
    [Fact]
    public void ProductFormViewModel_CreatesInitialStockAndAdjustsExistingStockViaMovements()
    {
        var context = new JsonDataContext(_tempDirectory);
        var supplierRepo = new SupplierRepository(context);
        var productRepo = new ProductRepository(context);
        var movementRepo = new StockMovementRepository(context);
        var catalog = new CatalogManager(productRepo, supplierRepo, movementRepo);
        var inventory = new InventoryManager(movementRepo, productRepo, supplierRepo);

        var createForm = new ProductFormViewModel(catalog, inventory)
        {
            Sku = "SKU-900",
            Category = "Alimentos",
            Name = "Granola 500g",
            PurchasePriceText = "2.50",
            SalePriceText = "4.50",
            StockText = "15",
            MinStockText = "5"
        };
        createForm.SaveCommand.Execute(null);

        var created = Assert.Single(catalog.GetAllProducts());
        Assert.Equal(15, inventory.GetTotalStockByProduct(created.Id));

        var increaseForm = new ProductFormViewModel(catalog, inventory, created)
        {
            StockText = "22"
        };
        increaseForm.SaveCommand.Execute(null);
        Assert.Equal(22, inventory.GetTotalStockByProduct(created.Id));

        var decreaseForm = new ProductFormViewModel(catalog, inventory, created)
        {
            StockText = "18"
        };
        decreaseForm.SaveCommand.Execute(null);
        Assert.Equal(18, inventory.GetTotalStockByProduct(created.Id));
        Assert.Equal(3, inventory.GetMovements().Count());
    }

    /// <summary>
    /// Verifies toolbar filter indicator properties and STA instantiation of the refactored InventoryView
    /// with grouped Export, Codes, and Filters menus.
    /// </summary>
    [Fact]
    public void InventoryToolbar_TracksActiveFilterIndicatorsAndLoadsGroupedMenusOnStaThread()
    {
        using var provider = BuildSeededProvider();
        var vm = provider.GetRequiredService<InventoryViewModel>();

        Assert.Equal(0, vm.ActiveFilterCount);
        Assert.False(vm.HasActiveFilters);
        Assert.True(vm.IsShowingAllProducts);
        Assert.True(vm.HasAnyCodeAction);
        Assert.True(vm.ShowCodesMenuSeparator);
        Assert.True(vm.HasLowOrOutOfStockAlerts);

        vm.SelectedCategoryFilter = vm.CategoryFilters.First(c => c.Value == "Alimentos");
        vm.SelectedStatusFilter = vm.StatusFilters.First(s => s.Value == InventoryViewModel.StatusAlerts);
        Assert.Equal(2, vm.ActiveFilterCount);
        Assert.True(vm.HasActiveFilters);
        Assert.True(vm.IsLowStockFilterActive);
        Assert.False(vm.IsShowingAllProducts);
        Assert.Contains("Alimentos", vm.ActiveFiltersSummaryText);

        vm.SearchText = "Café";
        Assert.True(vm.HasSearchText);

        vm.ResetFiltersCommand.Execute(null);
        Assert.Equal(0, vm.ActiveFilterCount);
        Assert.False(vm.HasActiveFilters);
        Assert.False(vm.HasSearchText);
        Assert.True(vm.IsShowingAllProducts);

        Exception? staException = null;
        var thread = new Thread(() =>
        {
            try
            {
                WpfTestResources.EnsurePackAndResourceAssembly();

                var resources = new System.Windows.ResourceDictionary();
                resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Colors.xaml", UriKind.Absolute)
                });
                resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Controls.xaml", UriKind.Absolute)
                });

                var view = new TiendaBodegas.UI.Views.InventoryView(resources)
                {
                    DataContext = vm
                };

                var exportButton = Assert.IsType<System.Windows.Controls.Button>(view.FindName("ExportMenuButton"));
                Assert.True(exportButton.ApplyTemplate());
                Assert.NotNull(exportButton.ContextMenu);
                Assert.Equal(2, exportButton.ContextMenu!.Items.OfType<System.Windows.Controls.MenuItem>().Count());

                var codesButton = Assert.IsType<System.Windows.Controls.Button>(view.FindName("CodesMenuButton"));
                Assert.True(codesButton.ApplyTemplate());
                Assert.NotNull(codesButton.ContextMenu);
                Assert.Equal(4, codesButton.ContextMenu!.Items.OfType<System.Windows.Controls.MenuItem>().Count());

                var filtersButton = Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(view.FindName("FiltersToggleButton"));
                Assert.True(filtersButton.ApplyTemplate());
                Assert.IsType<System.Windows.Controls.Primitives.Popup>(view.FindName("FiltersPopup"));

                // Verify theme switching works cleanly on the loaded view resources (Light and Dark).
                TiendaBodegas.UI.Services.ThemeService.ApplyPalette(resources, isDark: true);
                TiendaBodegas.UI.Services.ThemeService.ApplyPalette(resources, isDark: false);
            }
            catch (Exception ex)
            {
                staException = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (staException != null)
            throw new InvalidOperationException("InventoryView STA load failed.", staException);
    }

    private ServiceProvider BuildSeededProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);
        return provider;
    }

    /// <summary>
    /// Cleans up the temporary directory after each test.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class StubInventoryDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; }
        public string? SaveFilePathResult { get; set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => ConfirmResult;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => SaveFilePathResult;
    }
}
