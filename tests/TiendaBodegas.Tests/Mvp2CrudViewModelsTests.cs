using System.IO;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Unit tests covering CRUD <see cref="System.ComponentModel.INotifyDataErrorInfo"/> form validation, search filtering, and error reporting.
/// </summary>
public class Mvp2CrudViewModelsTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly SqliteUnitOfWork _unitOfWork;
    private readonly CatalogManager _catalogManager;
    private readonly InventoryManager _inventoryManager;

    /// <summary>
    /// Initializes an isolated SQLite persistence context and application services for each test run.
    /// </summary>
    public Mvp2CrudViewModelsTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasMvp2Tests_" + Guid.NewGuid().ToString("N"));
        var context = new SqliteDataContext(_tempDirectory);
        context.InitializeSchema();
        _unitOfWork = new SqliteUnitOfWork(context);
        var supplierRepo = new SqliteSupplierRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var movementRepo = new SqliteStockMovementRepository(context);

        _catalogManager = new CatalogManager(productRepo, supplierRepo, movementRepo, unitOfWork: _unitOfWork);
        _inventoryManager = new InventoryManager(movementRepo, productRepo, supplierRepo, unitOfWork: _unitOfWork);
    }

    /// <summary>
    /// Verifies that <see cref="ProductFormViewModel"/> keeps the modal open on invalid fields and saves when valid.
    /// </summary>
    [Fact]
    public void ProductFormViewModel_ValidatesWithINotifyDataErrorInfo_AndSavesOnlyWhenValid()
    {
        var supplier = _catalogManager.CreateSupplier("Distribuidora Norte", "contacto@norte.com", "Alimentos");
        _catalogManager.CreateProduct("Existente", "SKU-EXIST", "Alimentos", supplier.Id, 6m, 10m);

        var form = new ProductFormViewModel(_catalogManager, _inventoryManager);
        bool? closeResult = null;
        form.RequestClose += result => closeResult = result;

        form.Name = "";
        form.Sku = "sku-exist";
        form.Category = "";
        form.PurchasePriceText = "-1";
        form.SalePriceText = "0";
        form.StockText = "-2";
        form.MinStockText = "-5";
        form.SaveCommand.Execute(null);

        Assert.True(form.HasErrors);
        Assert.NotEmpty(form.GetErrors(nameof(ProductFormViewModel.Name)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(ProductFormViewModel.Sku)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(ProductFormViewModel.Category)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(ProductFormViewModel.PurchasePriceText)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(ProductFormViewModel.SalePriceText)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(ProductFormViewModel.StockText)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(ProductFormViewModel.MinStockText)).Cast<string>());
        Assert.Null(closeResult);

        form.Name = "Nuevo Producto";
        form.Sku = "SKU-NEW";
        form.Category = "Alimentos";
        form.SelectedSupplier = supplier;
        form.PurchasePriceText = "9.50";
        form.SalePriceText = "15.50";
        form.StockText = "20";
        form.MinStockText = "12";
        form.SaveCommand.Execute(null);

        Assert.False(form.HasErrors);
        Assert.True(closeResult);
        var saved = Assert.Single(_catalogManager.GetAllProducts(), p => p.SKU == "SKU-NEW");
        Assert.Equal("Alimentos", saved.Category);
        Assert.Equal(supplier.Id, saved.SupplierId);
        Assert.Equal(9.50m, saved.PurchasePrice);
        Assert.Equal(15.50m, saved.SalePrice);
        Assert.Equal(12, saved.MinStock);
        Assert.Equal(20, _inventoryManager.GetTotalStockByProduct(saved.Id));
    }

    /// <summary>
    /// Verifies that <see cref="SupplierFormViewModel"/> rejects empty or duplicate fields and persists valid edits.
    /// </summary>
    [Fact]
    public void SupplierFormViewModel_ValidatesWithINotifyDataErrorInfo_AndSavesOnlyWhenValid()
    {
        _catalogManager.CreateSupplier("Existente S.A.", "info@exist.com", "Hogar", SupplierStatus.Active, "PRV-01");

        var form = new SupplierFormViewModel(_catalogManager);
        bool? closeResult = null;
        form.RequestClose += result => closeResult = result;

        form.Code = "prv-01";
        form.SaveCommand.Execute(null);

        Assert.True(form.HasErrors);
        Assert.NotEmpty(form.GetErrors(nameof(SupplierFormViewModel.Code)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(SupplierFormViewModel.Name)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(SupplierFormViewModel.Contact)).Cast<string>());
        Assert.NotEmpty(form.GetErrors(nameof(SupplierFormViewModel.MainCategory)).Cast<string>());
        Assert.Null(closeResult);

        form.Code = "PRV-02";
        form.Name = "Químicos Global";
        form.Contact = "ventas@qlglobal.com";
        form.MainCategory = "Limpieza";
        form.SelectedStatus = SupplierStatus.UnderReview;
        form.SaveCommand.Execute(null);

        Assert.False(form.HasErrors);
        Assert.True(closeResult);
        Assert.Contains(_catalogManager.GetAllSuppliers(), s =>
            s.Code == "PRV-02"
            && s.Name == "Químicos Global"
            && s.Status == SupplierStatus.UnderReview);
    }

    /// <summary>
    /// Verifies search filtering by name/SKU/category and non-crashing error feedback when deleting a product with movements.
    /// </summary>
    [Fact]
    public void InventoryViewModel_FiltersByNameSkuOrCategory_AndShowsErrorWhenDeletingUsedProduct()
    {
        var supplier = _catalogManager.CreateSupplier("Distribuidora Norte", "contacto@norte.com", "Alimentos");
        var rice = _catalogManager.CreateProduct("Arroz Extra", "ARR-001", "Alimentos", supplier.Id, 1.50m, 2.50m);
        var detergent = _catalogManager.CreateProduct("Detergente 3L", "DET-002", "Limpieza", supplier.Id, 2.80m, 4.00m);
        _inventoryManager.RegisterEntry(rice.Id, 10, "Ingreso");

        var dialogStub = new StubDialogService { ConfirmResult = true };
        var viewModel = new InventoryViewModel(_catalogManager, _inventoryManager, new InventoryCsvExporter(), dialogStub);

        viewModel.SearchText = "DET-002";
        var filteredBySku = Assert.Single(viewModel.PagedItems);
        Assert.Equal(detergent.Id, filteredBySku.ProductId);

        viewModel.SearchText = "Limpieza";
        var filteredByCategory = Assert.Single(viewModel.PagedItems);
        Assert.Equal(detergent.Id, filteredByCategory.ProductId);

        viewModel.SearchText = "arroz";
        var filteredByName = Assert.Single(viewModel.PagedItems);
        Assert.Equal(rice.Id, filteredByName.ProductId);

        viewModel.DeleteProductByItemCommand.Execute(filteredByName);

        Assert.True(viewModel.IsErrorMessage);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.StatusMessage));
        Assert.Contains(_catalogManager.GetAllProducts(), p => p.Id == rice.Id);
    }

    /// <summary>
    /// Verifies search filtering by code/name/contact/category and non-crashing error feedback when deleting a supplier with products.
    /// </summary>
    [Fact]
    public void SuppliersViewModel_FiltersByFields_AndShowsErrorWhenDeletingUsedSupplier()
    {
        var north = _catalogManager.CreateSupplier("Distribuidora Norte", "contacto@norte.com", "Alimentos");
        var hogar = _catalogManager.CreateSupplier("Insumos Hogar", "pedidos@hogar.com", "Hogar");
        _catalogManager.CreateProduct("Azúcar 1kg", "AZU-001", "Alimentos", north.Id, 1.10m, 1.80m);

        var dialogStub = new StubDialogService { ConfirmResult = true };
        var viewModel = new SuppliersViewModel(_catalogManager, dialogStub);

        viewModel.SearchText = "pedidos@hogar.com";
        var filteredByContact = Assert.Single(viewModel.Suppliers);
        Assert.Equal(hogar.Id, filteredByContact.Id);

        viewModel.SearchText = "";
        viewModel.SelectedSupplier = north;
        viewModel.DeleteSupplierCommand.Execute(null);

        Assert.True(viewModel.IsErrorMessage);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.StatusMessage));
        Assert.Contains(_catalogManager.GetAllSuppliers(), s => s.Id == north.Id);
    }

    /// <summary>
    /// Verifies row-level supplier edit/delete commands and <see cref="SuppliersViewModel.HasNoSuppliers"/> transitions.
    /// </summary>
    [Fact]
    public void SuppliersViewModel_RowCommandsAndHasNoSuppliers_UpdateDirectoryCleanly()
    {
        var north = _catalogManager.CreateSupplier("Distribuidora Norte", "contacto@norte.com", "Alimentos");
        var unused = _catalogManager.CreateSupplier("Insumos Hogar", "pedidos@hogar.com", "Hogar");
        _catalogManager.CreateProduct("Arroz 1kg", "ARR-001", "Alimentos", north.Id, 1.50m, 2.50m);

        var dialogStub = new StubDialogService
        {
            ConfirmResult = true,
            OnShowSupplierForm = form =>
            {
                form.Name = "Insumos Hogar Actualizado";
                form.SaveCommand.Execute(null);
                return true;
            }
        };
        var viewModel = new SuppliersViewModel(_catalogManager, dialogStub);

        Assert.False(viewModel.HasNoSuppliers);

        viewModel.EditSupplierByItemCommand.Execute(unused);
        Assert.False(viewModel.IsErrorMessage);
        Assert.Contains(viewModel.Suppliers, s => s.Id == unused.Id && s.Name == "Insumos Hogar Actualizado");

        viewModel.DeleteSupplierByItemCommand.Execute(north);
        Assert.True(viewModel.IsErrorMessage);
        Assert.Contains("productos asociados", viewModel.StatusMessage);

        var updatedUnused = viewModel.Suppliers.First(s => s.Id == unused.Id);
        viewModel.DeleteSupplierByItemCommand.Execute(updatedUnused);
        Assert.False(viewModel.IsErrorMessage);
        Assert.Single(viewModel.Suppliers);

        viewModel.SearchText = "SinCoincidencias";
        Assert.True(viewModel.HasNoSuppliers);
    }

    /// <summary>
    /// Regression test for AUD-030: editing stock after another movement changed live stock must recompute the delta
    /// inside the transaction so the resulting stock equals the requested target without drift.
    /// </summary>
    [Fact]
    public void ProductFormViewModel_RecomputesLiveStockDeltaInsideTransaction_PreventingDrift()
    {
        var supplier = _catalogManager.CreateSupplier("Distribuidora Norte", "contacto@norte.com", "Alimentos");
        var product = _catalogManager.CreateProduct("Cafe Molido", "CAF-030", "Alimentos", supplier.Id, 5m, 9m);
        _inventoryManager.RegisterEntry(product.Id, 20, "Carga inicial");

        var form = new ProductFormViewModel(
            _catalogManager,
            _inventoryManager,
            productToEdit: product,
            unitOfWork: _unitOfWork);
        bool? closeResult = null;
        form.RequestClose += result => closeResult = result;

        // Simulate a concurrent sale while the edit modal is open (live stock drops from 20 to 15).
        _inventoryManager.RegisterExit(product.Id, 5, "Venta mientras el modal estaba abierto");
        Assert.Equal(15, _inventoryManager.GetTotalStockByProduct(product.Id));

        form.StockText = "12";
        form.SaveCommand.Execute(null);

        Assert.True(closeResult);
        Assert.Equal(string.Empty, form.FormError);
        Assert.Equal(12, _inventoryManager.GetTotalStockByProduct(product.Id));
    }

    /// <summary>
    /// Cleans up the temporary test directory after execution.
    /// </summary>
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    /// <summary>
    /// Test stub for <see cref="IDialogService"/> returning deterministic outcomes without opening WPF windows.
    /// </summary>
    private sealed class StubDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; }
        public Func<SupplierFormViewModel, bool>? OnShowSupplierForm { get; set; }
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => OnShowSupplierForm?.Invoke(viewModel) ?? false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => ConfirmResult;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }
}
