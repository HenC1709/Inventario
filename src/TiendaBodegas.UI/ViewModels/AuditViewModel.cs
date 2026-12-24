using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Internal workspace tabs inside the Audit module.
/// </summary>
public enum AuditTab
{
    ActivityLog,
    ByEmployee,
    CriticalOperations,
    CashClosures
}

/// <summary>
/// Quick date-range presets available in the Audit toolbar.
/// </summary>
public enum AuditDatePreset
{
    All,
    Today,
    Yesterday,
    Last7Days,
    Last30Days,
    ThisMonth,
    Custom
}

/// <summary>
/// Represents an active filter chip that can be inspected and removed individually.
/// </summary>
public sealed record ActiveAuditFilterChip(string Key, string Label, string Value);

/// <summary>
/// Represents a single structured before/after field comparison row displayed inside the detail drawer.
/// </summary>
public sealed record AuditFieldDiffRow(string FieldName, string PreviousValue, string NewValue, bool IsNeutral = false);

/// <summary>
/// ViewModel for the dedicated admin-only Audit module, providing tabbed activity, per-employee summaries,
/// critical operations isolation, debounced search, quick date presets, a right-side event detail drawer,
/// and CSV/Excel/PDF/JSON exports.
/// </summary>
public partial class AuditViewModel : ObservableObject, IDisposable
{
    private const string InvalidDateRangeMessage = "La fecha 'Desde' no puede ser posterior a la fecha 'Hasta'.";
    private const string UnavailableLabel = "No disponible";

    private readonly IEmployeeAuditService _employeeAuditService;
    private readonly IUserService _userService;
    private readonly IInventoryExportService _exportService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService? _settingsService;
    private readonly IExcelExportService? _excelExportService;
    private readonly IPdfExportService? _pdfExportService;
    private readonly IStoreCreditService? _storeCreditService;
    private readonly IPrinterService? _printerService;
    private readonly ICashClosureService? _cashClosureService;
    private readonly IAuthService? _authService;

    private readonly List<EmployeeAuditSummaryDto> _allScopeSummaries = new();
    private readonly List<EmployeeAuditEventDto> _allScopeEvents = new();
    private readonly List<CashClosureSummaryDto> _allScopeCashClosures = new();
    private DispatcherTimer? _searchDebounceTimer;
    private bool _isUpdatingFilters;
    private int _sessionVersion;
    private int _pendingSearchVersion = -1;
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActivityLogTab))]
    [NotifyPropertyChangedFor(nameof(IsByEmployeeTab))]
    [NotifyPropertyChangedFor(nameof(IsCriticalOperationsTab))]
    [NotifyPropertyChangedFor(nameof(IsCashClosuresTab))]
    private AuditTab _activeTab = AuditTab.ActivityLog;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPresetToday))]
    [NotifyPropertyChangedFor(nameof(IsPresetYesterday))]
    [NotifyPropertyChangedFor(nameof(IsPresetLast7Days))]
    [NotifyPropertyChangedFor(nameof(IsPresetLast30Days))]
    [NotifyPropertyChangedFor(nameof(IsPresetThisMonth))]
    [NotifyPropertyChangedFor(nameof(IsPresetCustom))]
    private AuditDatePreset _selectedDatePreset = AuditDatePreset.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchQuery))]
    private string _searchQuery = string.Empty;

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
    [NotifyPropertyChangedFor(nameof(IsDetailDrawerOpen))]
    [NotifyPropertyChangedFor(nameof(SelectedEventDateFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedEventSubtitleDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventActorRoleDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventEffectiveCurrency))]
    [NotifyPropertyChangedFor(nameof(SelectedEventAmountFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedEventCurrencyDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventPaymentMethodDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventReceiptDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventTransactionIdDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventSubjectLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedEventSkuLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedEventFullGuidDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventShortGuidDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventReferenceDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventSkuDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasSeparateCustomer))]
    [NotifyPropertyChangedFor(nameof(SelectedEventCustomerDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventObservationsDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasBalanceComparison))]
    [NotifyPropertyChangedFor(nameof(SelectedEventPreviousBalanceFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedEventNewBalanceFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasStatusComparison))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasStockComparison))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasDiffTable))]
    [NotifyPropertyChangedFor(nameof(SelectedEventPreviousStockDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventNewStockDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasAnyComparison))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasCopyableGuid))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasCopyableReference))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasCopyableReceipt))]
    [NotifyPropertyChangedFor(nameof(SelectedEventHasCopyableSku))]
    [NotifyPropertyChangedFor(nameof(SelectedEventCanFilterByEmployee))]
    [NotifyPropertyChangedFor(nameof(CanPrintSelectedReceipt))]
    private EmployeeAuditEventDto? _selectedAuditEvent;

    private StoreCreditSettlementReceiptDto? _selectedSettlementReceipt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedTotalSalesAmount))]
    [NotifyPropertyChangedFor(nameof(SelectedEventEffectiveCurrency))]
    [NotifyPropertyChangedFor(nameof(SelectedEventAmountFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedEventPreviousBalanceFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedEventNewBalanceFormatted))]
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
    private int _criticalEventsCount;

    [ObservableProperty]
    private int _cashClosuresCount;

    [ObservableProperty]
    private CashClosureSummaryDto? _selectedCashClosure;

    [ObservableProperty]
    private string _summaryLineText = string.Empty;

    [ObservableProperty]
    private string _criticalSummaryLineText = string.Empty;

    [ObservableProperty]
    private string _cashClosuresSummaryLineText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isExportMenuOpen;

    /// <summary>Gets the per-employee summary metrics keyed by immutable user GUID.</summary>
    public ObservableCollection<EmployeeAuditSummaryDto> EmployeeSummaries { get; } = new();

    /// <summary>Gets the chronological audit events matching the active employee, date, category, and search filters.</summary>
    public ObservableCollection<EmployeeAuditEventDto> AuditEvents { get; } = new();

    /// <summary>Gets the subset of filtered audit events classified as sensitive or critical operations.</summary>
    public ObservableCollection<EmployeeAuditEventDto> CriticalEvents { get; } = new();

    /// <summary>Gets the filtered shift cash closures recorded across employees.</summary>
    public ObservableCollection<CashClosureSummaryDto> CashClosures { get; } = new();

    /// <summary>Gets the active filter chips displayed below the toolbar.</summary>
    public ObservableCollection<ActiveAuditFilterChip> ActiveFilterChips { get; } = new();

    /// <summary>Gets structured before/after field diff rows for product/inventory modifications.</summary>
    public ObservableCollection<AuditFieldDiffRow> SelectedEventDiffRows { get; } = new();

    /// <summary>Gets the selectable employee (GUID) dropdown filter options.</summary>
    public ObservableCollection<EmployeeFilterOption> EmployeeFilters { get; } = new();

    /// <summary>Gets the selectable event category filter options.</summary>
    public IReadOnlyList<StringFilterOption> CategoryFilters { get; } = new[]
    {
        new StringFilterOption(null, "Todas las categorías"),
        new StringFilterOption("Venta", "Ventas"),
        new StringFilterOption("Entrada", "Entradas"),
        new StringFilterOption("Inventario", "Ajustes inventario"),
        new StringFilterOption("Envío", "Envíos"),
        new StringFilterOption("Cartera", "Cartera y abonos")
    };

    public bool IsActivityLogTab => ActiveTab == AuditTab.ActivityLog;
    public bool IsByEmployeeTab => ActiveTab == AuditTab.ByEmployee;
    public bool IsCriticalOperationsTab => ActiveTab == AuditTab.CriticalOperations;
    public bool IsCashClosuresTab => ActiveTab == AuditTab.CashClosures;
    public bool HasCashClosureService => _cashClosureService != null;

    public bool IsPresetToday => SelectedDatePreset == AuditDatePreset.Today;
    public bool IsPresetYesterday => SelectedDatePreset == AuditDatePreset.Yesterday;
    public bool IsPresetLast7Days => SelectedDatePreset == AuditDatePreset.Last7Days;
    public bool IsPresetLast30Days => SelectedDatePreset == AuditDatePreset.Last30Days;
    public bool IsPresetThisMonth => SelectedDatePreset == AuditDatePreset.ThisMonth;
    public bool IsPresetCustom => SelectedDatePreset == AuditDatePreset.Custom;

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);
    public bool HasActiveFilters => ActiveFilterChips.Count > 0;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
    public bool HasCriticalEvents => CriticalEvents.Count > 0;

    /// <summary>Gets whether the filtered event list is empty.</summary>
    public bool HasNoAuditEvents => AuditEvents.Count == 0;

    /// <summary>Gets whether the employee summary list is empty.</summary>
    public bool HasNoEmployeeSummaries => EmployeeSummaries.Count == 0;

    /// <summary>Gets whether the critical operations list is empty.</summary>
    public bool HasNoCriticalEvents => CriticalEvents.Count == 0;

    /// <summary>Gets whether the filtered shift cash closure list is empty.</summary>
    public bool HasNoCashClosures => CashClosures.Count == 0;

    /// <summary>Gets whether the right-side detail drawer is open.</summary>
    public bool IsDetailDrawerOpen => SelectedAuditEvent != null;

    /// <summary>Gets the total sales amount in the active period formatted in the configured currency.</summary>
    public string FormattedTotalSalesAmount =>
        CurrencyFormatter.Format(TotalSalesAmount, CurrencyCode, includeCodePrefix: false);

    /// <summary>Gets the page heading.</summary>
    public string Title => "Auditoría del Sistema";

    /// <summary>Gets the page subtitle explaining GUID separation over the shared inventory.</summary>
    public string Subtitle => "Trazabilidad por empleado (GUID), bitácora cronológica y monitoreo de operaciones sensibles";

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
        IPdfExportService? pdfExportService = null,
        IStoreCreditService? storeCreditService = null,
        IPrinterService? printerService = null,
        ICashClosureService? cashClosureService = null,
        IAuthService? authService = null)
    {
        _employeeAuditService = employeeAuditService;
        _userService = userService;
        _exportService = exportService;
        _dialogService = dialogService;
        _settingsService = settingsService;
        _excelExportService = excelExportService;
        _pdfExportService = pdfExportService;
        _storeCreditService = storeCreditService;
        _printerService = printerService;
        _cashClosureService = cashClosureService;
        _authService = authService;
        _selectedCategoryFilter = CategoryFilters[0];

        if (_settingsService != null)
        {
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;
            _settingsService.SettingsChanged += OnSettingsChanged;
        }
    }

    /// <summary>
    /// Unsubscribes from external settings notifications and stops any pending search timer.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _sessionVersion++;
        StopDebounceTimer();

        if (_settingsService != null)
            _settingsService.SettingsChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        if (_disposed)
            return;

        var changed = !string.Equals(CurrencyCode, settings.CurrencyCode, StringComparison.OrdinalIgnoreCase);
        CurrencyCode = settings.CurrencyCode;
        if (changed && (EmployeeSummaries.Count > 0 || AuditEvents.Count > 0 || CashClosures.Count > 0))
            LoadData();
    }

    /// <summary>
    /// Reloads active currency, employee filter options, summaries, and filtered audit events.
    /// </summary>
    public void LoadData()
    {
        ClearStatus();
        IsLoading = true;
        try
        {
            if (_settingsService != null)
                CurrencyCode = _settingsService.GetSettings().CurrencyCode;

            RefreshEmployeeFilters();
            ApplyFilters();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public void RefreshData() => LoadData();

    [RelayCommand]
    public void SelectActivityLogTab() => ActiveTab = AuditTab.ActivityLog;

    [RelayCommand]
    public void SelectByEmployeeTab() => ActiveTab = AuditTab.ByEmployee;

    [RelayCommand]
    public void SelectCriticalOperationsTab() => ActiveTab = AuditTab.CriticalOperations;

    [RelayCommand]
    public void SelectCashClosuresTab()
    {
        SelectedAuditEvent = null;
        ActiveTab = AuditTab.CashClosures;
    }

    /// <summary>Opens the shift cash closure modal from the Audit workspace and refreshes history on save.</summary>
    [RelayCommand]
    public void OpenNewCashClosure()
    {
        ClearStatus();
        if (_cashClosureService == null)
            return;

        try
        {
            var vm = new CashClosureFormViewModel(
                _cashClosureService,
                _authService,
                _userService,
                _settingsService,
                _printerService,
                SelectedEmployeeFilter?.UserGuid);

            if (_dialogService.ShowCashClosureForm(vm) && vm.SavedClosure is { } saved)
            {
                LoadData();
                ActiveTab = AuditTab.CashClosures;
                SetSuccessStatus($"Cierre de caja {saved.FolioCode} registrado ({saved.DifferenceStatusLabel}: {saved.CashDifferenceFormatted}).");
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Reprints the 80 mm thermal ticket for a persisted shift cash closure.</summary>
    [RelayCommand]
    public void PrintCashClosureTicket(CashClosureSummaryDto? closure)
    {
        ClearStatus();
        if (closure == null || _printerService == null)
            return;

        try
        {
            var printed = _printerService.PrintCashClosureTicket(closure);
            SetSuccessStatus(printed
                ? $"Ticket de cierre {closure.FolioCode} enviado a impresión."
                : $"Vista previa del cierre {closure.FolioCode} cerrada.");
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir el ticket de cierre: {ex.Message}");
        }
    }

    [RelayCommand]
    public void DismissStatusMessage() => ClearStatus();

    /// <summary>Clears cached audit data, KPIs, selections, UI menus, pending timers, and active filters between user sessions.</summary>
    public void ResetSessionState()
    {
        _sessionVersion++;
        ClearStatus();
        StopDebounceTimer();

        _allScopeSummaries.Clear();
        _allScopeEvents.Clear();
        _allScopeCashClosures.Clear();
        _selectedSettlementReceipt = null;

        _isUpdatingFilters = true;
        try
        {
            IsLoading = false;
            IsExportMenuOpen = false;
            ActiveTab = AuditTab.ActivityLog;
            FromDate = null;
            ToDate = null;
            SelectedDatePreset = AuditDatePreset.All;
            SearchQuery = string.Empty;
            SelectedEmployeeSummary = null;
            SelectedAuditEvent = null;
            SelectedCashClosure = null;
            SelectedCategoryFilter = CategoryFilters[0];
            EmployeeFilters.Clear();
            SelectedEmployeeFilter = null;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        AuditedUsersCount = 0;
        TotalSalesCount = 0;
        TotalSalesAmount = 0m;
        TotalAdjustmentsCount = 0;
        TotalEventsCount = 0;
        CriticalEventsCount = 0;
        CashClosuresCount = 0;
        SummaryLineText = string.Empty;
        CriticalSummaryLineText = string.Empty;
        CashClosuresSummaryLineText = string.Empty;

        EmployeeSummaries.Clear();
        AuditEvents.Clear();
        CriticalEvents.Clear();
        CashClosures.Clear();
        ActiveFilterChips.Clear();
        SelectedEventDiffRows.Clear();

        NotifyCollectionStateChanged();
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(SelectedEventHasDiffTable));
        OnPropertyChanged(nameof(CanPrintSelectedReceipt));
        OnPropertyChanged(nameof(SelectedEventActorRoleDisplay));
    }

    private void NotifyCollectionStateChanged()
    {
        OnPropertyChanged(nameof(HasNoAuditEvents));
        OnPropertyChanged(nameof(HasNoEmployeeSummaries));
        OnPropertyChanged(nameof(HasNoCriticalEvents));
        OnPropertyChanged(nameof(HasCriticalEvents));
        OnPropertyChanged(nameof(HasNoCashClosures));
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
