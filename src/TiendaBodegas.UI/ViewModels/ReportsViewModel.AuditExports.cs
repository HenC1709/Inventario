using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.UI.ViewModels;

public partial class ReportsViewModel
{
    /// <summary>
    /// Exports the currently filtered per-employee audit events to an RFC-4180 CSV file.
    /// </summary>
    [RelayCommand]
    public void ExportEmployeeAuditCsv()
    {
        ClearStatus();
        if (_employeeAuditService == null)
        {
            SetErrorStatus("El servicio de auditoría por empleado no está disponible.");
            return;
        }

        if (!PopulateEmployeeAudit())
            return;

        var path = _dialogService.ShowSaveFileDialog(
            "auditoria_empleados.csv",
            "Archivo CSV (*.csv)|*.csv");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var csv = _exportService.GenerateEmployeeAuditCsv(EmployeeAuditEvents);
            File.WriteAllText(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            SetSuccessStatus("Auditoría por empleado exportada a CSV correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar el CSV de auditoría: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports the per-employee summary and detailed GUID audit trail to a two-sheet Excel workbook.
    /// </summary>
    [RelayCommand]
    public void ExportEmployeeAuditExcel()
    {
        ClearStatus();
        if (_employeeAuditService == null || _excelExportService == null)
        {
            SetErrorStatus("El servicio de exportación Excel de auditoría no está disponible.");
            return;
        }

        if (!PopulateEmployeeAudit())
            return;

        var scopeSummaries = GetScopedSummariesForExport();

        TrySaveBinaryReport(
            "auditoria_empleados.xlsx",
            "Libro de Excel (*.xlsx)|*.xlsx",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _excelExportService.GenerateEmployeeAuditExcel(
                    scopeSummaries,
                    EmployeeAuditEvents,
                    settings?.BusinessName,
                    settings?.CurrencyCode);
            },
            "Auditoría por empleado exportada a Excel correctamente.",
            "No se pudo exportar el Excel de auditoría");
    }

    /// <summary>
    /// Exports the per-employee summary and detailed GUID audit trail to a formatted PDF document.
    /// </summary>
    [RelayCommand]
    public void ExportEmployeeAuditPdf()
    {
        ClearStatus();
        if (_employeeAuditService == null || _pdfExportService == null)
        {
            SetErrorStatus("El servicio de exportación PDF de auditoría no está disponible.");
            return;
        }

        if (!PopulateEmployeeAudit())
            return;

        var scopeSummaries = GetScopedSummariesForExport();

        TrySaveBinaryReport(
            "auditoria_empleados.pdf",
            "Documento PDF (*.pdf)|*.pdf",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _pdfExportService.GenerateEmployeeAuditPdf(
                    scopeSummaries,
                    EmployeeAuditEvents,
                    settings?.BusinessName,
                    settings?.CurrencyCode);
            },
            "Auditoría por empleado exportada a PDF correctamente.",
            "No se pudo exportar el PDF de auditoría");
    }

    /// <summary>
    /// Exports a portable UTF-8 JSON audit package keyed by employee GUID for external monitoring PCs or future servers.
    /// </summary>
    [RelayCommand]
    public void ExportAuditPackageJson()
    {
        ClearStatus();
        if (_employeeAuditService == null)
        {
            SetErrorStatus("El servicio de auditoría por empleado no está disponible.");
            return;
        }

        if (!ValidateEmployeeAuditDateRange())
            return;

        string json;
        try
        {
            json = _employeeAuditService.ExportAuditPackageJson(
                SelectedEmployeeAuditFilter?.UserGuid,
                EmployeeAuditFromDate,
                EmployeeAuditToDate);
        }
        catch (InvalidOperationException ex)
        {
            SetErrorStatus(ex.Message);
            return;
        }

        var path = _dialogService.ShowSaveFileDialog(
            $"paquete_auditoria_{DateTime.Now:yyyyMMdd_HHmm}.json",
            "Paquete de auditoría JSON (*.json)|*.json");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            SetSuccessStatus("Paquete de auditoría JSON exportado correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar el paquete JSON de auditoría: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports the product modifications report to an RFC-4180 CSV file.
    /// </summary>
    [RelayCommand]
    public void ExportModificationsCsv()
    {
        ClearStatus();
        if (!PopulateModificationsReport())
            return;

        var path = _dialogService.ShowSaveFileDialog(
            "reporte_modificaciones.csv",
            "Archivo CSV (*.csv)|*.csv");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var csv = _exportService.GenerateModificationsCsv(ModificationItems);
            File.WriteAllText(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            SetSuccessStatus("Reporte de modificaciones CSV exportado correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo exportar el CSV de modificaciones: {ex.Message}");
        }
    }

    /// <summary>
    /// Exports the product modifications report to a formatted Excel workbook.
    /// </summary>
    [RelayCommand]
    public void ExportModificationsExcel()
    {
        ClearStatus();
        if (_excelExportService == null)
        {
            SetErrorStatus("El servicio de exportación Excel no está disponible.");
            return;
        }

        if (!PopulateModificationsReport())
            return;

        TrySaveBinaryReport(
            "reporte_modificaciones.xlsx",
            "Libro de Excel (*.xlsx)|*.xlsx",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _excelExportService.GenerateModificationsExcel(ModificationItems, settings?.BusinessName);
            },
            "Reporte de modificaciones Excel exportado correctamente.",
            "No se pudo exportar el Excel de modificaciones");
    }

    /// <summary>
    /// Exports the product modifications report to a formatted PDF document.
    /// </summary>
    [RelayCommand]
    public void ExportModificationsPdf()
    {
        ClearStatus();
        if (_pdfExportService == null)
        {
            SetErrorStatus("El servicio de exportación PDF no está disponible.");
            return;
        }

        if (!PopulateModificationsReport())
            return;

        TrySaveBinaryReport(
            "reporte_modificaciones.pdf",
            "Documento PDF (*.pdf)|*.pdf",
            () =>
            {
                var settings = _settingsService?.GetSettings();
                return _pdfExportService.GenerateModificationsPdf(ModificationItems, settings?.BusinessName);
            },
            "Reporte de modificaciones PDF exportado correctamente.",
            "No se pudo exportar el PDF de modificaciones");
    }

    private IReadOnlyList<EmployeeAuditSummaryDto> GetScopedSummariesForExport()
    {
        var selectedGuid = SelectedEmployeeAuditFilter?.UserGuid;
        return selectedGuid.HasValue
            ? EmployeeAuditSummaries.Where(s => s.UserGuid == selectedGuid.Value).ToList()
            : EmployeeAuditSummaries.ToList();
    }
}
