using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;

namespace TiendaBodegas.UI.ViewModels;

public partial class ReportsViewModel
{
    /// <summary>
    /// Generates a category valuation report and saves it to a user-selected CSV file.
    /// </summary>
    [RelayCommand]
    public void ExportValuationCsv()
    {
        ClearStatus();
        if (!TryGetCategoryValuationReport(out var report))
            return;

        var path = _dialogService.ShowSaveFileDialog(
            "valoracion_inventario.csv",
            "Archivo CSV (*.csv)|*.csv");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var csv = _exportService.GenerateValuationCsv(report);
            File.WriteAllText(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            SetSuccessStatus("Reporte de valoración CSV exportado correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar la valoración: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports the low-rotation product audit to a user-selected CSV file.
    /// </summary>
    [RelayCommand]
    public void ExportLowRotationCsv()
    {
        ClearStatus();
        if (!PopulateLowRotationAudit())
            return;

        var path = _dialogService.ShowSaveFileDialog(
            "productos_rotacion_baja.csv",
            "Archivo CSV (*.csv)|*.csv");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var csv = _exportService.GenerateLowRotationCsv(LowRotationItems);
            File.WriteAllText(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            SetSuccessStatus("Auditoría de rotación baja exportada a CSV correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar la auditoría: {ex.Message}");
        }
    }

    /// <summary>
    /// Generates a category valuation report in PDF format using the active currency and saves it to a user-selected file.
    /// </summary>
    [RelayCommand]
    public void ExportValuationPdf()
    {
        ClearStatus();
        if (_pdfExportService == null)
        {
            SetErrorStatus("El servicio de exportación PDF no está disponible.");
            return;
        }

        if (!TryGetCategoryValuationReport(out var report))
            return;

        var path = _dialogService.ShowSaveFileDialog(
            "valoracion_inventario.pdf",
            "Documento PDF (*.pdf)|*.pdf");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var settings = _settingsService?.GetSettings();
            var pdfBytes = _pdfExportService.GenerateValuationPdf(report, settings?.BusinessName, settings?.CurrencyCode);
            File.WriteAllBytes(path, pdfBytes);
            SetSuccessStatus("Reporte de valoración PDF exportado correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar el PDF de valoración: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports the 30-day low-rotation product audit to a formatted PDF document.
    /// </summary>
    [RelayCommand]
    public void ExportLowRotationPdf()
    {
        ClearStatus();
        if (_pdfExportService == null)
        {
            SetErrorStatus("El servicio de exportación PDF no está disponible.");
            return;
        }

        if (!PopulateLowRotationAudit())
            return;

        var path = _dialogService.ShowSaveFileDialog(
            "productos_rotacion_baja.pdf",
            "Documento PDF (*.pdf)|*.pdf");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var settings = _settingsService?.GetSettings();
            var pdfBytes = _pdfExportService.GenerateLowRotationPdf(LowRotationItems, settings?.BusinessName, DefaultAuditDays);
            File.WriteAllBytes(path, pdfBytes);
            SetSuccessStatus("Auditoría de rotación baja exportada a PDF correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar el PDF de auditoría: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports the full product inventory summary to a formatted PDF document.
    /// </summary>
    [RelayCommand]
    public void ExportInventoryPdf()
    {
        ClearStatus();
        if (_pdfExportService == null)
        {
            SetErrorStatus("El servicio de exportación PDF no está disponible.");
            return;
        }

        if (!TryGetProductStockSummary(out var items))
            return;

        var path = _dialogService.ShowSaveFileDialog(
            "inventario_productos.pdf",
            "Documento PDF (*.pdf)|*.pdf");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var settings = _settingsService?.GetSettings();
            var pdfBytes = _pdfExportService.GenerateInventoryPdf(items, settings?.BusinessName, settings?.CurrencyCode);
            File.WriteAllBytes(path, pdfBytes);
            SetSuccessStatus("Reporte de inventario PDF exportado correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar el PDF de inventario: {ex.Message}");
        }
    }

    /// <summary>
    /// Generates a formatted Excel workbook for category valuation using the active currency.
    /// </summary>
    [RelayCommand]
    public void ExportValuationExcel()
    {
        ClearStatus();
        if (_excelExportService == null)
        {
            SetErrorStatus("El servicio de exportación Excel no está disponible.");
            return;
        }

        if (!TryGetCategoryValuationReport(out var report))
            return;

        TrySaveBinaryReport(
            "valoracion_inventario.xlsx",
            "Libro de Excel (*.xlsx)|*.xlsx",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _excelExportService.GenerateValuationExcel(report, settings?.BusinessName, settings?.CurrencyCode);
            },
            "Reporte de valoración Excel exportado correctamente.",
            "No se pudo exportar el Excel de valoración");
    }

    /// <summary>
    /// Exports the 30-day low-rotation product audit to a formatted Excel workbook.
    /// </summary>
    [RelayCommand]
    public void ExportLowRotationExcel()
    {
        ClearStatus();
        if (_excelExportService == null)
        {
            SetErrorStatus("El servicio de exportación Excel no está disponible.");
            return;
        }

        if (!PopulateLowRotationAudit())
            return;

        TrySaveBinaryReport(
            "productos_rotacion_baja.xlsx",
            "Libro de Excel (*.xlsx)|*.xlsx",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _excelExportService.GenerateLowRotationExcel(LowRotationItems, settings?.BusinessName, DefaultAuditDays);
            },
            "Auditoría de rotación baja exportada a Excel correctamente.",
            "No se pudo exportar el Excel de auditoría");
    }

    /// <summary>
    /// Exports the full product inventory summary to a formatted Excel workbook.
    /// </summary>
    [RelayCommand]
    public void ExportInventoryExcel()
    {
        ClearStatus();
        if (_excelExportService == null)
        {
            SetErrorStatus("El servicio de exportación Excel no está disponible.");
            return;
        }

        if (!TryGetProductStockSummary(out var items))
            return;

        TrySaveBinaryReport(
            "inventario_productos.xlsx",
            "Libro de Excel (*.xlsx)|*.xlsx",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _excelExportService.GenerateInventoryExcel(items, settings?.BusinessName, settings?.CurrencyCode);
            },
            "Reporte de inventario Excel exportado correctamente.",
            "No se pudo exportar el Excel de inventario");
    }

    /// <summary>
    /// Prints an 80 mm thermal receipt for the most recent inventory movement.
    /// </summary>
    [RelayCommand]
    public void PrintLatestMovementTicket()
    {
        ClearStatus();
        if (_printerService == null)
        {
            SetErrorStatus("El servicio de impresión no está disponible.");
            return;
        }

        try
        {
            var latestMovement = _inventoryService.GetMovementDetails().FirstOrDefault();
            if (latestMovement == null)
            {
                SetErrorStatus("No hay movimientos registrados para imprimir.");
                return;
            }

            var settings = _settingsService?.GetSettings();
            if (_printerService.PrintMovementTicket(latestMovement, settings?.BusinessName, settings?.CurrencyCode))
            {
                SetSuccessStatus("Ticket 80 mm enviado a impresión correctamente.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir el ticket: {ex.Message}");
        }
    }

    private bool TryGetCategoryValuationReport(out List<TiendaBodegas.Application.DTOs.CategoryValuationDto> report)
    {
        try
        {
            report = _inventoryService.GetCategoryValuationReport().ToList();
            if (report.Count == 0)
            {
                SetErrorStatus("No hay productos registrados para generar la valoración.");
                return false;
            }

            return true;
        }
        catch (InvalidOperationException ex)
        {
            report = new List<TiendaBodegas.Application.DTOs.CategoryValuationDto>();
            SetErrorStatus(ex.Message);
            return false;
        }
    }

    private bool TryGetProductStockSummary(out List<TiendaBodegas.Application.DTOs.ProductStockSummaryDto> items)
    {
        try
        {
            items = _inventoryService.GetProductStockSummary().ToList();
            if (items.Count == 0)
            {
                SetErrorStatus("No hay productos registrados para exportar.");
                return false;
            }

            return true;
        }
        catch (InvalidOperationException ex)
        {
            items = new List<TiendaBodegas.Application.DTOs.ProductStockSummaryDto>();
            SetErrorStatus(ex.Message);
            return false;
        }
    }

    private void TrySaveBinaryReport(
        string defaultFileName,
        string filter,
        Func<byte[]> generateBytes,
        string successMessage,
        string errorPrefix)
    {
        var path = _dialogService.ShowSaveFileDialog(defaultFileName, filter);
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            File.WriteAllBytes(path, generateBytes());
            SetSuccessStatus(successMessage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"{errorPrefix}: {ex.Message}");
        }
    }
}
