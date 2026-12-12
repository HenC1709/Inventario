using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.UI.ViewModels;

public partial class InventoryViewModel
{
    public bool HasQrService => _qrCodeService != null;

    public bool HasQrScannerService => _qrScannerService != null;

    public bool HasBarcodeService => _barcodeService != null;

    public bool HasBarcodeScannerService => _barcodeScannerService != null;

    public bool HasAnyCodeAction => HasQrService || HasQrScannerService || HasBarcodeService || HasBarcodeScannerService;

    public bool ShowCodesMenuSeparator => (HasQrService || HasQrScannerService) && (HasBarcodeService || HasBarcodeScannerService);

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
            LocateScannedProduct(vm.LocatedProductSku, "código de barras");
    }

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
            LocateScannedProduct(vm.LocatedProductSku, "código QR");
    }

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

    private void LocateScannedProduct(string sku, string sourceLabel)
    {
        _isUpdatingFilters = true;
        try
        {
            SelectedCategoryFilter = CategoryFilters.FirstOrDefault();
            SelectedStatusFilter = StatusFilters[0];
            SelectedSupplierFilter = SupplierFilters.FirstOrDefault();
            SearchText = sku;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFiltersAndPagination(resetToFirstPage: true);
        SetSuccessStatus($"Producto ubicado mediante {sourceLabel}: {sku}.");
    }
}
