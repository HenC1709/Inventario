using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.UI.ViewModels;

public partial class InventoryViewModel
{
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

    [RelayCommand]
    public void ViewComboDetailsByItem(ProductStockSummaryDto? item)
    {
        if (item == null)
            return;

        ClearStatus();
        try
        {
            var detail = _inventoryService.GetMarketComboDetails(item.ProductId);
            if (detail == null)
            {
                SetErrorStatus("Este producto no tiene componentes de combo registrados.");
                return;
            }

            var settings = _settingsService?.GetSettings();
            var formViewModel = new MarketComboFormViewModel(
                _inventoryService,
                currencyCode: CurrencyCode,
                defaultMinStock: detail.MinStock,
                barcodeService: _barcodeService,
                dialogService: _dialogService,
                pdfExportService: _pdfExportService,
                printerService: _printerService,
                businessName: settings?.BusinessName,
                comboToEdit: detail,
                isReadOnly: true);

            _dialogService.ShowMarketComboForm(formViewModel);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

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

        if (_inventoryService.IsMarketCombo(item.ProductId))
        {
            var detail = _inventoryService.GetMarketComboDetails(item.ProductId);
            if (detail == null)
            {
                SetErrorStatus("No se encontraron los detalles del combo seleccionado.");
                return;
            }

            var settings = _settingsService?.GetSettings();
            var comboFormViewModel = new MarketComboFormViewModel(
                _inventoryService,
                currencyCode: CurrencyCode,
                defaultMinStock: detail.MinStock,
                barcodeService: _barcodeService,
                dialogService: _dialogService,
                pdfExportService: _pdfExportService,
                printerService: _printerService,
                businessName: settings?.BusinessName,
                comboToEdit: detail,
                isReadOnly: false);

            if (_dialogService.ShowMarketComboForm(comboFormViewModel) && comboFormViewModel.UpdatedResult != null)
            {
                var updated = comboFormViewModel.UpdatedResult;
                LoadData();
                SetSuccessStatus($"Combo \"{updated.ComboName}\" ({updated.ComboSku}) actualizado correctamente.");
            }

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

        var confirmMessage = item.TotalStock > 0
            ? $"Se eliminará permanentemente \"{item.ProductName}\" ({item.ProductSku}) del catálogo y se revertirá su stock inicial de {item.TotalStock} u. El registro de eliminación permanecerá en auditoría. Esta acción no se puede deshacer."
            : $"Se eliminará permanentemente \"{item.ProductName}\" ({item.ProductSku}) del catálogo. El registro de eliminación permanecerá en auditoría. Esta acción no se puede deshacer.";

        if (!_dialogService.Confirm(confirmMessage, "¿Eliminar producto permanentemente?"))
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
}
