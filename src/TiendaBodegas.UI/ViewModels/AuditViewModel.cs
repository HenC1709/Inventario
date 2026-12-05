using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.UI.Converters;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel for the dedicated admin-only Audit tab, displaying per-employee GUID summaries,
/// date-range and category filters, chronological event trails, and CSV/Excel/PDF/JSON exports.
/// </summary>
public partial class AuditViewModel : ObservableObject
{
    private const string InvalidDateRangeMessage = "La fecha 'Desde' no puede ser posterior a la fecha 'Hasta'.";

    private readonly IEmployeeAuditService _employeeAuditService;
    private readonly IUserService _userService;
    private readonly IInventoryExportService _exportService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService? _settingsService;
    private readonly IExcelExportService? _excelExportService;
    private readonly IPdfExportService? _pdfExportService;
    private bool _isUpdatingFilters;

    [ObservableProperty]
    private DateTime? _fromDate;

    [ObservableProperty]
    private DateTime? _toDate;

    [ObservableProperty]
    private EmployeeFilterOption? _selectedEmployeeFilter;

    [ObservableProperty]
    private StringFilterOption _selectedCategoryFilter;

    [ObservableProperty]
    private EmployeeAuditSummaryDto? _selectedEmployeeSummary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedTotalSalesAmount))]
    private string _currencyCode = "USD";

    [ObservableProperty]
    private int _auditedUsersCount;

    [ObservableProperty]
    private int _totalSalesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedTotalSalesAmount))]
    private decimal _totalSalesAmount;

    [ObservableProperty]
    private int _totalAdjustmentsCount;

    [ObservableProperty]
    private int _totalEventsCount;

    [ObservableProperty]
    private string _summaryLineText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    /// <summary>Gets the per-employee summary metrics keyed by immutable user GUID.</summary>
    public ObservableCollection<EmployeeAuditSummaryDto> EmployeeSummaries { get; } = new();

    /// <summary>Gets the chronological audit events matching the active employee, date, and category filters.</summary>
    public ObservableCollection<EmployeeAuditEventDto> AuditEvents { get; } = new();

    /// <summary>Gets the selectable employee (GUID) dropdown filter options.</summary>
    public ObservableCollection<EmployeeFilterOption> EmployeeFilters { get; } = new();

    /// <summary>Gets the selectable event category filter options.</summary>
    public IReadOnlyList<StringFilterOption> CategoryFilters { get; } = new[]
    {
        new StringFilterOption(null, "Categoría: Todas"),
        new StringFilterOption("Venta", "Ventas"),
        new StringFilterOption("Entrada", "Entradas"),
        new StringFilterOption("Inventario", "Ajustes inventario"),
        new StringFilterOption("Envío", "Envíos"),
        new StringFilterOption("Cartera", "Cartera / Abonos")
    };

    /// <summary>Gets whether the filtered event list is empty.</summary>
    public bool HasNoAuditEvents => AuditEvents.Count == 0;

    /// <summary>Gets whether the employee summary list is empty.</summary>
    public bool HasNoEmployeeSummaries => EmployeeSummaries.Count == 0;

    /// <summary>Gets the total sales amount in the active period formatted in the configured currency.</summary>
    public string FormattedTotalSalesAmount =>
        CurrencyAmountConverter.Format(TotalSalesAmount, CurrencyCode, includeCodePrefix: false);

    /// <summary>Gets the page heading.</summary>
    public string Title => "Auditoría por Empleado";

    /// <summary>Gets the page subtitle explaining GUID separation over the shared inventory.</summary>
    public string Subtitle => "Seguimiento individual por GUID de ventas, ajustes de inventario y envíos sobre el stock compartido";

    /// <summary>
    /// Initializes a new instance of <see cref="AuditViewModel"/>.
    /// </summary>
    public AuditViewModel(
        IEmployeeAuditService employeeAuditService,
        IUserService userService,
        IInventoryExportService exportService,
        IDialogService dialogService,
        ISettingsService? settingsService = null,
        IExcelExportService? excelExportService = null,
        IPdfExportService? pdfExportService = null)
    {
        _employeeAuditService = employeeAuditService;
        _userService = userService;
        _exportService = exportService;
        _dialogService = dialogService;
        _settingsService = settingsService;
        _excelExportService = excelExportService;
        _pdfExportService = pdfExportService;
        _selectedCategoryFilter = CategoryFilters[0];

        if (_settingsService != null)
        {
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;
            _settingsService.SettingsChanged += s =>
            {
                var changed = !string.Equals(CurrencyCode, s.CurrencyCode, StringComparison.OrdinalIgnoreCase);
                CurrencyCode = s.CurrencyCode;
                if (changed && (EmployeeSummaries.Count > 0 || AuditEvents.Count > 0))
                    LoadData();
            };
        }
    }

    /// <summary>
    /// Reloads active currency, employee filter options, summaries, and filtered audit events.
    /// </summary>
    public void LoadData()
    {
        ClearStatus();
        if (_settingsService != null)
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;

        RefreshEmployeeFilters();
        ApplyFilters();
    }

    /// <summary>
    /// Resets date range, employee GUID, and category filters to show all audited activity.
    /// </summary>
    [RelayCommand]
    public void ClearFilters()
    {
        ClearStatus();
        _isUpdatingFilters = true;
        try
        {
            FromDate = null;
            ToDate = null;
            SelectedEmployeeSummary = null;
            if (EmployeeFilters.Count > 0)
                SelectedEmployeeFilter = EmployeeFilters[0];
            SelectedCategoryFilter = CategoryFilters[0];
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    /// <summary>
    /// Copies the canonical GUID of the given employee summary row to the clipboard.
    /// </summary>
    [RelayCommand]
    public void CopyEmployeeGuid(EmployeeAuditSummaryDto? summary)
    {
        if (summary == null || string.IsNullOrWhiteSpace(summary.FullGuidText))
            return;

        _dialogService.CopyTextToClipboard(summary.FullGuidText);
        SetSuccessStatus($"GUID de «{summary.DisplayName}» copiado ({summary.ShortGuid}).");
    }

    /// <summary>
    /// Exports the currently filtered audit events to an RFC-4180 CSV file.
    /// </summary>
    [RelayCommand]
    public void ExportCsv()
    {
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

    partial void OnFromDateChanged(DateTime? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnToDateChanged(DateTime? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedCategoryFilterChanged(StringFilterOption value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedEmployeeFilterChanged(EmployeeFilterOption? value)
    {
        if (_isUpdatingFilters)
            return;

        _isUpdatingFilters = true;
        try
        {
            SelectedEmployeeSummary = value?.UserGuid is Guid guid
                ? EmployeeSummaries.FirstOrDefault(s => s.UserGuid == guid)
                : null;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    partial void OnSelectedEmployeeSummaryChanged(EmployeeAuditSummaryDto? value)
    {
        if (_isUpdatingFilters)
            return;

        _isUpdatingFilters = true;
        try
        {
            SelectedEmployeeFilter = value != null
                ? EmployeeFilters.FirstOrDefault(f => f.UserGuid == value.UserGuid) ?? EmployeeFilters.FirstOrDefault()
                : EmployeeFilters.FirstOrDefault();
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    private void ApplyFilters()
    {
        if (!ValidateDateRange())
        {
            AuditEvents.Clear();
            TotalEventsCount = 0;
            OnPropertyChanged(nameof(HasNoAuditEvents));
            return;
        }

        if (IsErrorMessage && StatusMessage == InvalidDateRangeMessage)
            ClearStatus();

        try
        {
            var summaries = _employeeAuditService.GetEmployeeAuditSummaries(FromDate, ToDate);
            var selectedGuid = SelectedEmployeeFilter?.UserGuid;
            var category = SelectedCategoryFilter?.Value;
            var events = _employeeAuditService.GetEmployeeAuditEvents(selectedGuid, FromDate, ToDate, category);

            _isUpdatingFilters = true;
            try
            {
                EmployeeSummaries.Clear();
                foreach (var item in summaries)
                    EmployeeSummaries.Add(item);

                SelectedEmployeeSummary = selectedGuid.HasValue
                    ? EmployeeSummaries.FirstOrDefault(s => s.UserGuid == selectedGuid.Value)
                    : null;
            }
            finally
            {
                _isUpdatingFilters = false;
            }

            AuditEvents.Clear();
            foreach (var ev in events)
                AuditEvents.Add(ev);

            var kpiScope = GetScopedSummaries();
            AuditedUsersCount = kpiScope.Count;
            TotalSalesCount = kpiScope.Sum(s => s.SalesCount);
            TotalSalesAmount = kpiScope.Sum(s => s.SalesTotalAmount);
            TotalAdjustmentsCount = kpiScope.Sum(s => s.AdjustmentsCount);
            TotalEventsCount = AuditEvents.Count;

            var scopeLabel = selectedGuid.HasValue && SelectedEmployeeFilter != null
                ? SelectedEmployeeFilter.Label
                : "todos los empleados";
            SummaryLineText = AuditEvents.Count == 0
                ? $"Sin eventos auditados para {scopeLabel} en el rango seleccionado."
                : $"{AuditEvents.Count} evento(s) registrados para {scopeLabel}.";

            OnPropertyChanged(nameof(HasNoAuditEvents));
            OnPropertyChanged(nameof(HasNoEmployeeSummaries));
        }
        catch (InvalidOperationException ex)
        {
            EmployeeSummaries.Clear();
            AuditEvents.Clear();
            AuditedUsersCount = 0;
            TotalSalesCount = 0;
            TotalSalesAmount = 0m;
            TotalAdjustmentsCount = 0;
            TotalEventsCount = 0;
            OnPropertyChanged(nameof(HasNoAuditEvents));
            OnPropertyChanged(nameof(HasNoEmployeeSummaries));
            SetErrorStatus(ex.Message);
        }
    }

    private void RefreshEmployeeFilters()
    {
        _isUpdatingFilters = true;
        try
        {
            var previousGuid = SelectedEmployeeFilter?.UserGuid;
            EmployeeFilters.Clear();
            EmployeeFilters.Add(new EmployeeFilterOption(null, "Empleado: Todos"));

            foreach (var user in _userService.GetUsers())
            {
                EmployeeFilters.Add(new EmployeeFilterOption(user.UserGuid, $"{user.DisplayName} ({user.ShortGuid})"));
            }

            SelectedEmployeeFilter = previousGuid.HasValue
                ? EmployeeFilters.FirstOrDefault(f => f.UserGuid == previousGuid.Value) ?? EmployeeFilters[0]
                : EmployeeFilters[0];
        }
        catch (InvalidOperationException)
        {
            // Non-admin session: leave filter options empty.
        }
        finally
        {
            _isUpdatingFilters = false;
        }
    }

    private bool ValidateDateRange()
    {
        if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            SetErrorStatus(InvalidDateRangeMessage);
            return false;
        }

        return true;
    }

    private IReadOnlyList<EmployeeAuditSummaryDto> GetScopedSummaries()
    {
        var selectedGuid = SelectedEmployeeFilter?.UserGuid;
        return selectedGuid.HasValue
            ? EmployeeSummaries.Where(s => s.UserGuid == selectedGuid.Value).ToList()
            : EmployeeSummaries.ToList();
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
}
