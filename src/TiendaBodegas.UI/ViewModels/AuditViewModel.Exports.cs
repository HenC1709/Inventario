using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;

namespace TiendaBodegas.UI.ViewModels;

public partial class AuditViewModel
{
    /// <summary>
    /// Exports the currently filtered audit events to an RFC-4180 CSV file.
    /// </summary>
    [RelayCommand]
    public void ExportCsv()
    {
        IsExportMenuOpen = false;
        ClearStatus();
        if (!ValidateDateRange())
            return;

        ApplyFilters();
        var path = _dialogService.ShowSaveFileDialog(
            "auditoria_empleados.csv",
            "Archivo CSV (*.csv)|*.csv");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var csv = _exportService.GenerateEmployeeAuditCsv(AuditEvents);
            File.WriteAllText(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            SetSuccessStatus("Auditoría exportada a CSV correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar el CSV de auditoría: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports the filtered employee summaries and audit timeline to a two-sheet Excel workbook.
    /// </summary>
    [RelayCommand]
    public void ExportExcel()
    {
        IsExportMenuOpen = false;
        ClearStatus();
        if (_excelExportService == null)
        {
            SetErrorStatus("El servicio de exportación Excel no está disponible.");
            return;
        }

        if (!ValidateDateRange())
            return;

        ApplyFilters();
        var scopedSummaries = GetScopedSummaries();
        TrySaveBinary(
            "auditoria_empleados.xlsx",
            "Libro de Excel (*.xlsx)|*.xlsx",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _excelExportService.GenerateEmployeeAuditExcel(
                    scopedSummaries,
                    AuditEvents,
                    settings?.BusinessName,
                    settings?.CurrencyCode);
            },
            "Auditoría exportada a Excel correctamente.",
            "No se pudo exportar el Excel de auditoría");
    }

    /// <summary>
    /// Exports the filtered employee summaries and audit timeline to a formatted PDF document.
    /// </summary>
    [RelayCommand]
    public void ExportPdf()
    {
        IsExportMenuOpen = false;
        ClearStatus();
        if (_pdfExportService == null)
        {
            SetErrorStatus("El servicio de exportación PDF no está disponible.");
            return;
        }

        if (!ValidateDateRange())
            return;

        ApplyFilters();
        var scopedSummaries = GetScopedSummaries();
        TrySaveBinary(
            "auditoria_empleados.pdf",
            "Documento PDF (*.pdf)|*.pdf",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _pdfExportService.GenerateEmployeeAuditPdf(
                    scopedSummaries,
                    AuditEvents,
                    settings?.BusinessName,
                    settings?.CurrencyCode);
            },
            "Auditoría exportada a PDF correctamente.",
            "No se pudo exportar el PDF de auditoría");
    }

    /// <summary>
    /// Exports a portable UTF-8 JSON audit package for the active employee GUID and date range.
    /// </summary>
    [RelayCommand]
    public void ExportAuditPackageJson()
    {
        IsExportMenuOpen = false;
        ClearStatus();
        if (!ValidateDateRange())
            return;

        var path = _dialogService.ShowSaveFileDialog(
            $"paquete_auditoria_{DateTime.Now:yyyyMMdd_HHmm}.json",
            "Paquete de auditoría JSON (*.json)|*.json");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var json = _employeeAuditService.ExportAuditPackageJson(
                SelectedEmployeeFilter?.UserGuid,
                FromDate,
                ToDate);
            File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            SetSuccessStatus("Paquete de auditoría JSON exportado correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetErrorStatus($"No se pudo exportar el paquete JSON de auditoría: {ex.Message}");
        }
    }

    private void TrySaveBinary(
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
