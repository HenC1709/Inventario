using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel coordinating inventory valuation CSV downloads and 30-day low-rotation audit generation.
/// </summary>
public partial class ReportsViewModel : ObservableObject, IDisposable
{
    public const int DefaultAuditDays = 30;
    private const string InvalidDateRangeMessage = "La fecha 'Desde' no puede ser posterior a la fecha 'Hasta'.";

    private readonly IInventoryService _inventoryService;
    private readonly IInventoryExportService _exportService;
    private readonly IDialogService _dialogService;
    private readonly IPdfExportService? _pdfExportService;
    private readonly IPrinterService? _printerService;
    private readonly ISettingsService? _settingsService;
    private readonly IExcelExportService? _excelExportService;
    private readonly IEmployeeAuditService? _employeeAuditService;
    private readonly IUserService? _userService;
    private bool _isUpdatingAuditFilters;
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLowRotationPreview))]
    private bool _hasGeneratedAudit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowModificationsPreview))]
    private bool _hasGeneratedModificationsReport;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmployeeAuditPreview))]
    private bool _hasGeneratedEmployeeAudit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLowRotationPreview))]
    [NotifyPropertyChangedFor(nameof(ShowModificationsPreview))]
    [NotifyPropertyChangedFor(nameof(ShowEmployeeAuditPreview))]
    private bool _isShowingModificationsReport;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLowRotationPreview))]
    [NotifyPropertyChangedFor(nameof(ShowModificationsPreview))]
    [NotifyPropertyChangedFor(nameof(ShowEmployeeAuditPreview))]
    private bool _isShowingEmployeeAudit;

    [ObservableProperty]
    private string _auditSummaryText = string.Empty;

    [ObservableProperty]
    private string _modificationsSummaryText = string.Empty;

    [ObservableProperty]
    private string _employeeAuditSummaryText = string.Empty;

    [ObservableProperty]
    private string _currencyCode = "USD";

    [ObservableProperty]
    private StringFilterOption? _selectedModificationActionFilter;

    [ObservableProperty]
    private EmployeeFilterOption? _selectedModificationEmployeeFilter;

    [ObservableProperty]
    private EmployeeFilterOption? _selectedEmployeeAuditFilter;

    [ObservableProperty]
    private DateTime? _employeeAuditFromDate;

    [ObservableProperty]
    private DateTime? _employeeAuditToDate;

    [ObservableProperty]
    private StringFilterOption? _selectedEmployeeAuditCategoryFilter;

    [ObservableProperty]
    private EmployeeAuditSummaryDto? _selectedEmployeeAuditSummary;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    /// <summary>
    /// Gets the collection of low-rotation products produced by the latest audit query.
    /// </summary>
    public ObservableCollection<LowRotationProductDto> LowRotationItems { get; } = new();

    /// <summary>
    /// Gets the collection of audited product modifications produced by the latest modifications report query.
    /// </summary>
    public ObservableCollection<ProductModificationDto> ModificationItems { get; } = new();

    /// <summary>
    /// Gets the per-employee summary metrics keyed by immutable user GUID.
    /// </summary>
    public ObservableCollection<EmployeeAuditSummaryDto> EmployeeAuditSummaries { get; } = new();

    /// <summary>
    /// Gets the detailed chronological audit trail filtered by selected employee GUID and category.
    /// </summary>
    public ObservableCollection<EmployeeAuditEventDto> EmployeeAuditEvents { get; } = new();

    /// <summary>
    /// Gets selectable employee (GUID) filters shared across Modifications and Employee Audit views.
    /// </summary>
    public ObservableCollection<EmployeeFilterOption> EmployeeAuditFilters { get; } = new();

    /// <summary>
    /// Gets selectable category filters for narrowing the per-employee audit trail.
    /// </summary>
    public IReadOnlyList<StringFilterOption> EmployeeAuditCategoryFilters { get; } = new[]
    {
        new StringFilterOption(null, "Categoría: Todas"),
        new StringFilterOption("Venta", "Ventas"),
        new StringFilterOption("Entrada", "Entradas"),
        new StringFilterOption("Inventario", "Ajustes inventario"),
        new StringFilterOption("Envío", "Envíos"),
        new StringFilterOption("Cartera", "Cartera y abonos")
    };

    /// <summary>
    /// Gets selectable action filters for narrowing the modifications report preview.
    /// </summary>
    public IReadOnlyList<StringFilterOption> ModificationActionFilters { get; } = new[]
    {
        new StringFilterOption(null, "Acción: Todas"),
        new StringFilterOption("Suma rápida", "Suma rápida"),
        new StringFilterOption("Reducción rápida", "Reducción rápida"),
        new StringFilterOption("Envío pendiente", "Envío pendiente"),
        new StringFilterOption("Envío aceptado", "Envío aceptado"),
        new StringFilterOption("Envío despachado", "Envío despachado"),
        new StringFilterOption("Envío detenido", "Envío detenido"),
        new StringFilterOption("Devolución de envío", "Devolución de envío"),
        new StringFilterOption("Envío", "Envío directo"),
        new StringFilterOption("Armado de combo", "Armado de combo"),
        new StringFilterOption("Edición de combo", "Edición de combo"),
        new StringFilterOption("Desarme de combo", "Desarme de combo"),
        new StringFilterOption("Edición de producto", "Edición de producto"),
        new StringFilterOption("Creación de producto", "Creación de producto"),
        new StringFilterOption("Eliminación de producto", "Eliminación de producto")
    };

    /// <summary>
    /// Gets a value indicating whether the generated low-rotation audit returned zero items.
    /// </summary>
    public bool HasNoLowRotationItems => LowRotationItems.Count == 0;

    /// <summary>
    /// Gets a value indicating whether the modifications report returned zero items.
    /// </summary>
    public bool HasNoModificationItems => ModificationItems.Count == 0;

    /// <summary>
    /// Gets a value indicating whether the employee audit trail returned zero events.
    /// </summary>
    public bool HasNoEmployeeAuditEvents => EmployeeAuditEvents.Count == 0;

    /// <summary>
    /// Gets whether the employee audit service is configured.
    /// </summary>
    public bool HasEmployeeAuditService => _employeeAuditService != null;

    /// <summary>
    /// Gets whether the low-rotation preview table should be visible.
    /// </summary>
    public bool ShowLowRotationPreview => HasGeneratedAudit && !IsShowingModificationsReport && !IsShowingEmployeeAudit;

    /// <summary>
    /// Gets whether the product modifications preview table should be visible.
    /// </summary>
    public bool ShowModificationsPreview => HasGeneratedModificationsReport && IsShowingModificationsReport && !IsShowingEmployeeAudit;

    /// <summary>
    /// Gets whether the per-employee GUID audit workspace should be visible.
    /// </summary>
    public bool ShowEmployeeAuditPreview => HasGeneratedEmployeeAudit && IsShowingEmployeeAudit;

    /// <summary>
    /// Gets the page title displayed in the reports header.
    /// </summary>
    public string Title => "Reportes";

    /// <summary>
    /// Gets the subtitle describing the reports section.
    /// </summary>
    public string Subtitle => "Generación de documentos, modificaciones y auditorías por empleado";

    /// <summary>
    /// Initializes a new instance of <see cref="ReportsViewModel"/>.
    /// </summary>
    public ReportsViewModel(
        IInventoryService inventoryService,
        IInventoryExportService exportService,
        IDialogService dialogService,
        IPdfExportService? pdfExportService = null,
        IPrinterService? printerService = null,
        ISettingsService? settingsService = null,
        IExcelExportService? excelExportService = null,
        IEmployeeAuditService? employeeAuditService = null,
        IUserService? userService = null)
    {
        _inventoryService = inventoryService;
        _exportService = exportService;
        _dialogService = dialogService;
        _pdfExportService = pdfExportService;
        _printerService = printerService;
        _settingsService = settingsService;
        _excelExportService = excelExportService;
        _employeeAuditService = employeeAuditService;
        _userService = userService;
        _selectedModificationActionFilter = ModificationActionFilters[0];
        _selectedEmployeeAuditCategoryFilter = EmployeeAuditCategoryFilters[0];

        if (_settingsService != null)
        {
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;
            _settingsService.SettingsChanged += OnSettingsChanged;
        }
    }

    /// <summary>
    /// Unsubscribes from external settings change notifications.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_settingsService != null)
            _settingsService.SettingsChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        if (_disposed)
            return;

        var changed = !string.Equals(CurrencyCode, settings.CurrencyCode, StringComparison.OrdinalIgnoreCase);
        CurrencyCode = settings.CurrencyCode;
        if (changed && HasGeneratedEmployeeAudit && EmployeeAuditSummaries.Count > 0)
            PopulateEmployeeAudit();
    }

    /// <summary>
    /// Clears stale feedback banners and refreshes the active preview table if already generated.
    /// </summary>
    public void LoadData()
    {
        ClearStatus();
        if (_settingsService != null)
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;

        RefreshEmployeeFilters();

        if (HasGeneratedAudit)
            PopulateLowRotationAudit();
        if (HasGeneratedModificationsReport)
            PopulateModificationsReport();
        if (HasGeneratedEmployeeAudit)
            PopulateEmployeeAudit();
    }

    /// <summary>Clears administrative report collections, filters, flags, summaries, and status messages between user sessions.</summary>
    public void ResetSessionState()
    {
        ClearStatus();
        _isUpdatingAuditFilters = true;
        try
        {
            HasGeneratedAudit = false;
            HasGeneratedModificationsReport = false;
            HasGeneratedEmployeeAudit = false;
            IsShowingModificationsReport = false;
            IsShowingEmployeeAudit = false;

            AuditSummaryText = string.Empty;
            ModificationsSummaryText = string.Empty;
            EmployeeAuditSummaryText = string.Empty;

            EmployeeAuditFromDate = null;
            EmployeeAuditToDate = null;
            SelectedModificationActionFilter = ModificationActionFilters[0];
            SelectedModificationEmployeeFilter = null;
            SelectedEmployeeAuditFilter = null;
            SelectedEmployeeAuditCategoryFilter = EmployeeAuditCategoryFilters[0];
            SelectedEmployeeAuditSummary = null;
            EmployeeAuditFilters.Clear();
        }
        finally
        {
            _isUpdatingAuditFilters = false;
        }

        LowRotationItems.Clear();
        ModificationItems.Clear();
        EmployeeAuditSummaries.Clear();
        EmployeeAuditEvents.Clear();

        OnPropertyChanged(nameof(HasNoLowRotationItems));
        OnPropertyChanged(nameof(HasNoModificationItems));
        OnPropertyChanged(nameof(HasNoEmployeeAuditEvents));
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
