using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.UI.Converters;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Internal workspace tabs inside the Audit module.
/// </summary>
public enum AuditTab
{
    ActivityLog,
    ByEmployee,
    CriticalOperations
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
public partial class AuditViewModel : ObservableObject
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

    private readonly List<EmployeeAuditSummaryDto> _allScopeSummaries = new();
    private readonly List<EmployeeAuditEventDto> _allScopeEvents = new();
    private DispatcherTimer? _searchDebounceTimer;
    private bool _isUpdatingFilters;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActivityLogTab))]
    [NotifyPropertyChangedFor(nameof(IsByEmployeeTab))]
    [NotifyPropertyChangedFor(nameof(IsCriticalOperationsTab))]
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
    private string _summaryLineText = string.Empty;

    [ObservableProperty]
    private string _criticalSummaryLineText = string.Empty;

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

    /// <summary>Gets whether the right-side detail drawer is open.</summary>
    public bool IsDetailDrawerOpen => SelectedAuditEvent != null;

    /// <summary>Gets the total sales amount in the active period formatted in the configured currency.</summary>
    public string FormattedTotalSalesAmount =>
        CurrencyAmountConverter.Format(TotalSalesAmount, CurrencyCode, includeCodePrefix: false);

    /// <summary>Gets the page heading.</summary>
    public string Title => "Auditoría del Sistema";

    /// <summary>Gets the page subtitle explaining GUID separation over the shared inventory.</summary>
    public string Subtitle => "Trazabilidad por empleado (GUID), bitácora cronológica y monitoreo de operaciones sensibles";

    // Detail drawer presentation properties derived strictly from structured fields (never fabricated)

    public string SelectedEventDateFormatted =>
        SelectedAuditEvent != null
            ? SelectedAuditEvent.Date.ToString("dd MMM yyyy · HH:mm", CultureInfo.GetCultureInfo("es-ES"))
            : UnavailableLabel;

    public string SelectedEventSubtitleDisplay
    {
        get
        {
            if (SelectedAuditEvent == null)
                return string.Empty;

            if (!string.IsNullOrWhiteSpace(SelectedAuditEvent.CriticalReasonLabel))
                return $"{SelectedAuditEvent.Category} · {SelectedAuditEvent.CriticalReasonLabel}";

            return SelectedAuditEvent.Category;
        }
    }

    public string SelectedEventActorRoleDisplay
    {
        get
        {
            if (SelectedAuditEvent?.ActorGuid is not Guid guid || guid == Guid.Empty)
                return UnavailableLabel;

            var summary = _allScopeSummaries.FirstOrDefault(s => s.UserGuid == guid);
            return summary != null && !string.IsNullOrWhiteSpace(summary.RoleLabel)
                ? summary.RoleLabel
                : UnavailableLabel;
        }
    }

    public string SelectedEventShortGuidDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.FullActorGuid)
            ? $"{SelectedAuditEvent.ShortActorGuid}..."
            : UnavailableLabel;

    public string SelectedEventEffectiveCurrency =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.CurrencyCode)
            ? SelectedAuditEvent.CurrencyCode!
            : CurrencyCode;

    public string SelectedEventCurrencyDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.CurrencyCode)
            ? SelectedAuditEvent.CurrencyCode!
            : (SelectedAuditEvent?.MonetaryAmount.HasValue == true ? CurrencyCode : UnavailableLabel);

    public string SelectedEventAmountFormatted =>
        SelectedAuditEvent?.MonetaryAmount is decimal amount
            ? CurrencyAmountConverter.Format(amount, SelectedEventEffectiveCurrency, includeCodePrefix: true)
            : UnavailableLabel;

    public string SelectedEventPaymentMethodDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.PaymentMethodLabel)
            ? SelectedAuditEvent.PaymentMethodLabel!
            : UnavailableLabel;

    public string SelectedEventReceiptDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.ReceiptReference)
            ? SelectedAuditEvent.ReceiptReference!
            : UnavailableLabel;

    public string SelectedEventTransactionIdDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.TransactionId)
            ? SelectedAuditEvent.TransactionId!
            : UnavailableLabel;

    public string SelectedEventSubjectLabel =>
        string.Equals(SelectedAuditEvent?.Category, "Cartera", StringComparison.OrdinalIgnoreCase)
            ? "Cliente asociado"
            : "Producto asociado";

    public string SelectedEventSkuLabel =>
        string.Equals(SelectedAuditEvent?.Category, "Cartera", StringComparison.OrdinalIgnoreCase)
            ? "ID de crédito"
            : "SKU";

    public string SelectedEventFullGuidDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.FullActorGuid)
            ? SelectedAuditEvent.FullActorGuid
            : UnavailableLabel;

    public string SelectedEventReferenceDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.Reference)
            ? SelectedAuditEvent.Reference
            : UnavailableLabel;

    public string SelectedEventSkuDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.ProductSku)
            ? SelectedAuditEvent.ProductSku
            : UnavailableLabel;

    public bool SelectedEventHasSeparateCustomer =>
        SelectedAuditEvent != null
        && !string.Equals(SelectedAuditEvent.Category, "Cartera", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(SelectedAuditEvent.CustomerName);

    public string SelectedEventCustomerDisplay =>
        !string.IsNullOrWhiteSpace(SelectedAuditEvent?.CustomerName)
            ? SelectedAuditEvent.CustomerName!
            : UnavailableLabel;

    public string SelectedEventObservationsDisplay
    {
        get
        {
            if (SelectedAuditEvent == null)
                return UnavailableLabel;

            if (!string.IsNullOrWhiteSpace(SelectedAuditEvent.RawNotes))
                return SelectedAuditEvent.RawNotes!;

            if (!SelectedAuditEvent.HasBalanceTransition
                && !SelectedAuditEvent.HasStatusTransition
                && string.IsNullOrWhiteSpace(SelectedAuditEvent.PaymentMethodLabel)
                && !string.IsNullOrWhiteSpace(SelectedAuditEvent.Notes))
            {
                return SelectedAuditEvent.Notes;
            }

            return "Sin observaciones registradas.";
        }
    }

    public bool SelectedEventHasBalanceComparison => SelectedAuditEvent?.HasBalanceTransition == true;

    public string SelectedEventPreviousBalanceFormatted =>
        SelectedAuditEvent?.PreviousBalance is decimal prev
            ? CurrencyAmountConverter.Format(prev, SelectedEventEffectiveCurrency, includeCodePrefix: true)
            : UnavailableLabel;

    public string SelectedEventNewBalanceFormatted =>
        SelectedAuditEvent?.NewBalance is decimal next
            ? CurrencyAmountConverter.Format(next, SelectedEventEffectiveCurrency, includeCodePrefix: true)
            : UnavailableLabel;

    public bool SelectedEventHasStatusComparison => SelectedAuditEvent?.HasStatusTransition == true;

    public bool SelectedEventHasStockComparison => SelectedAuditEvent?.HasStockTransition == true;

    public bool SelectedEventHasDiffTable => SelectedEventDiffRows.Count > 0;

    public string SelectedEventPreviousStockDisplay =>
        SelectedAuditEvent?.PreviousStock is int prev ? $"{prev} u." : UnavailableLabel;

    public string SelectedEventNewStockDisplay =>
        SelectedAuditEvent?.NewStock is int next ? $"{next} u." : UnavailableLabel;

    public bool SelectedEventHasAnyComparison =>
        SelectedEventHasBalanceComparison || SelectedEventHasStatusComparison || SelectedEventHasStockComparison;

    public bool SelectedEventHasCopyableGuid => !string.IsNullOrWhiteSpace(SelectedAuditEvent?.FullActorGuid);
    public bool SelectedEventHasCopyableReference => !string.IsNullOrWhiteSpace(SelectedAuditEvent?.Reference);
    public bool SelectedEventHasCopyableReceipt => !string.IsNullOrWhiteSpace(SelectedAuditEvent?.ReceiptReference);
    public bool SelectedEventHasCopyableSku => !string.IsNullOrWhiteSpace(SelectedAuditEvent?.ProductSku);
    public bool SelectedEventCanFilterByEmployee => SelectedAuditEvent?.ActorGuid is Guid g && g != Guid.Empty;
    public bool CanPrintSelectedReceipt => _selectedSettlementReceipt != null && _printerService != null;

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
        IPrinterService? printerService = null)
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
    public void CloseDetailDrawer() => SelectedAuditEvent = null;

    [RelayCommand]
    public void DismissStatusMessage() => ClearStatus();

    [RelayCommand]
    public void ClearSearch() => SearchQuery = string.Empty;

    /// <summary>
    /// Applies a quick date-range preset (or clears it when clicking the already-active preset).
    /// </summary>
    [RelayCommand]
    public void ApplyDatePreset(string? presetKey)
    {
        if (string.IsNullOrWhiteSpace(presetKey)
            || !Enum.TryParse<AuditDatePreset>(presetKey, ignoreCase: true, out var targetPreset))
        {
            return;
        }

        if (targetPreset == SelectedDatePreset && targetPreset != AuditDatePreset.Custom)
        {
            SetDateRangeInternal(null, null, AuditDatePreset.All);
            return;
        }

        var today = DateTime.Today;
        switch (targetPreset)
        {
            case AuditDatePreset.Today:
                SetDateRangeInternal(today, today, AuditDatePreset.Today);
                break;
            case AuditDatePreset.Yesterday:
                var yesterday = today.AddDays(-1);
                SetDateRangeInternal(yesterday, yesterday, AuditDatePreset.Yesterday);
                break;
            case AuditDatePreset.Last7Days:
                SetDateRangeInternal(today.AddDays(-6), today, AuditDatePreset.Last7Days);
                break;
            case AuditDatePreset.Last30Days:
                SetDateRangeInternal(today.AddDays(-29), today, AuditDatePreset.Last30Days);
                break;
            case AuditDatePreset.ThisMonth:
                var monthStart = new DateTime(today.Year, today.Month, 1);
                SetDateRangeInternal(monthStart, today, AuditDatePreset.ThisMonth);
                break;
            case AuditDatePreset.Custom:
                SelectedDatePreset = AuditDatePreset.Custom;
                break;
            default:
                SetDateRangeInternal(null, null, AuditDatePreset.All);
                break;
        }
    }

    /// <summary>
    /// Removes a single active filter chip without clearing unrelated filters.
    /// </summary>
    [RelayCommand]
    public void RemoveFilterChip(ActiveAuditFilterChip? chip)
    {
        if (chip == null)
            return;

        switch (chip.Key)
        {
            case "DateRange":
                SetDateRangeInternal(null, null, AuditDatePreset.All);
                break;
            case "Employee":
                if (EmployeeFilters.Count > 0)
                    SelectedEmployeeFilter = EmployeeFilters[0];
                break;
            case "Category":
                SelectedCategoryFilter = CategoryFilters[0];
                break;
            case "Search":
                SearchQuery = string.Empty;
                break;
        }
    }

    /// <summary>
    /// Filters the chronological log by the chosen employee and switches to the Activity Log tab.
    /// </summary>
    [RelayCommand]
    public void InspectEmployeeActivity(EmployeeAuditSummaryDto? summary)
    {
        if (summary == null)
            return;

        SelectedEmployeeSummary = summary;
        ActiveTab = AuditTab.ActivityLog;
    }

    /// <summary>
    /// Resets date range, employee GUID, category, and search filters to show all audited activity.
    /// </summary>
    /// <summary>Clears cached audit data, selections, and active filters between user sessions.</summary>
    public void ResetSessionState()
    {
        ClearStatus();
        StopDebounceTimer();
        _isUpdatingFilters = true;
        try
        {
            FromDate = null;
            ToDate = null;
            SelectedDatePreset = AuditDatePreset.All;
            SearchQuery = string.Empty;
            SelectedEmployeeSummary = null;
            SelectedAuditEvent = null;
            SelectedCategoryFilter = CategoryFilters[0];
            EmployeeFilters.Clear();
            SelectedEmployeeFilter = null;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        EmployeeSummaries.Clear();
        AuditEvents.Clear();
        CriticalEvents.Clear();
        ActiveFilterChips.Clear();
        SelectedEventDiffRows.Clear();
    }

    [RelayCommand]
    public void ClearFilters()
    {
        ClearStatus();
        StopDebounceTimer();
        _isUpdatingFilters = true;
        try
        {
            FromDate = null;
            ToDate = null;
            SelectedDatePreset = AuditDatePreset.All;
            SearchQuery = string.Empty;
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

        TryCopyToClipboard(summary.FullGuidText, $"GUID de «{summary.DisplayName}» copiado ({summary.ShortGuid}).");
    }

    [RelayCommand]
    public void CopySelectedEventGuid()
    {
        if (SelectedAuditEvent == null || string.IsNullOrWhiteSpace(SelectedAuditEvent.FullActorGuid))
            return;

        TryCopyToClipboard(SelectedAuditEvent.FullActorGuid, $"GUID de «{SelectedAuditEvent.ActorName}» copiado ({SelectedAuditEvent.ShortActorGuid}).");
    }

    [RelayCommand]
    public void CopySelectedEventReference()
    {
        if (SelectedAuditEvent == null || string.IsNullOrWhiteSpace(SelectedAuditEvent.Reference))
            return;

        TryCopyToClipboard(SelectedAuditEvent.Reference, $"Referencia {SelectedAuditEvent.Reference} copiada al portapapeles.");
    }

    [RelayCommand]
    public void CopySelectedEventReceipt()
    {
        if (SelectedAuditEvent == null || string.IsNullOrWhiteSpace(SelectedAuditEvent.ReceiptReference))
            return;

        TryCopyToClipboard(SelectedAuditEvent.ReceiptReference, $"Comprobante {SelectedAuditEvent.ReceiptReference} copiado al portapapeles.");
    }

    [RelayCommand]
    public void CopySelectedEventSku()
    {
        if (SelectedAuditEvent == null || string.IsNullOrWhiteSpace(SelectedAuditEvent.ProductSku))
            return;

        TryCopyToClipboard(SelectedAuditEvent.ProductSku, $"Identificador {SelectedAuditEvent.ProductSku} copiado al portapapeles.");
    }

    private void TryCopyToClipboard(string text, string successMessage)
    {
        try
        {
            _dialogService.CopyTextToClipboard(text);
            SetSuccessStatus(successMessage);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    [RelayCommand]
    public void FilterBySelectedEventEmployee()
    {
        if (SelectedAuditEvent?.ActorGuid is not Guid guid || guid == Guid.Empty)
            return;

        var option = EmployeeFilters.FirstOrDefault(f => f.UserGuid == guid);
        if (option != null)
            SelectedEmployeeFilter = option;
    }

    /// <summary>
    /// Prints the 80 mm settlement receipt for the selected store credit settlement event when authorized and available.
    /// </summary>
    [RelayCommand]
    public void PrintSelectedEventReceipt()
    {
        if (_selectedSettlementReceipt == null || _printerService == null)
            return;

        try
        {
            var settings = _settingsService?.GetSettings();
            var printed = _printerService.PrintStoreCreditSettlementReceipt(
                _selectedSettlementReceipt,
                settings?.BusinessName,
                SelectedEventEffectiveCurrency);

            if (printed)
                SetSuccessStatus($"Comprobante {_selectedSettlementReceipt.ReceiptCode} enviado a impresión 80 mm.");
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir el comprobante: {ex.Message}");
        }
    }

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

    partial void OnFromDateChanged(DateTime? value)
    {
        if (_isUpdatingFilters)
            return;

        SelectedDatePreset = ResolvePresetFromDates(FromDate, ToDate);
        ApplyFilters();
    }

    partial void OnToDateChanged(DateTime? value)
    {
        if (_isUpdatingFilters)
            return;

        SelectedDatePreset = ResolvePresetFromDates(FromDate, ToDate);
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
                ? _allScopeSummaries.FirstOrDefault(s => s.UserGuid == guid)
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

    partial void OnSearchQueryChanged(string value)
    {
        if (_isUpdatingFilters)
            return;

        ScheduleSearchFilter();
    }

    partial void OnSelectedAuditEventChanged(EmployeeAuditEventDto? value)
    {
        _selectedSettlementReceipt = null;
        SelectedEventDiffRows.Clear();

        if (value != null)
        {
            if (value.HasStockTransition)
            {
                SelectedEventDiffRows.Add(new AuditFieldDiffRow(
                    "Stock",
                    $"{value.PreviousStock} u.",
                    $"{value.NewStock} u."));
            }

            if (!value.HasBalanceTransition && value.HasStatusTransition)
            {
                SelectedEventDiffRows.Add(new AuditFieldDiffRow(
                    "Estado",
                    value.PreviousStatus!,
                    value.NewStatus!,
                    IsNeutral: string.Equals(value.PreviousStatus, value.NewStatus, StringComparison.OrdinalIgnoreCase)));
            }

            if (string.Equals(value.EventType, "Settlement", StringComparison.OrdinalIgnoreCase)
                && value.StoreCreditAccountId is int creditId
                && _storeCreditService != null)
            {
                try
                {
                    _selectedSettlementReceipt = _storeCreditService.GetSettlementReceipt(creditId);
                }
                catch (InvalidOperationException)
                {
                    _selectedSettlementReceipt = null;
                }
            }
        }

        OnPropertyChanged(nameof(SelectedEventHasDiffTable));
        OnPropertyChanged(nameof(CanPrintSelectedReceipt));
    }

    private void SetDateRangeInternal(DateTime? from, DateTime? to, AuditDatePreset preset)
    {
        _isUpdatingFilters = true;
        try
        {
            FromDate = from;
            ToDate = to;
            SelectedDatePreset = preset;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    private static AuditDatePreset ResolvePresetFromDates(DateTime? from, DateTime? to)
    {
        if (!from.HasValue && !to.HasValue)
            return AuditDatePreset.All;

        var today = DateTime.Today;
        if (from?.Date == today && to?.Date == today)
            return AuditDatePreset.Today;

        var yesterday = today.AddDays(-1);
        if (from?.Date == yesterday && to?.Date == yesterday)
            return AuditDatePreset.Yesterday;

        if (from?.Date == today.AddDays(-6) && to?.Date == today)
            return AuditDatePreset.Last7Days;

        if (from?.Date == today.AddDays(-29) && to?.Date == today)
            return AuditDatePreset.Last30Days;

        var monthStart = new DateTime(today.Year, today.Month, 1);
        if (from?.Date == monthStart && to?.Date == today)
            return AuditDatePreset.ThisMonth;

        return AuditDatePreset.Custom;
    }

    private void ScheduleSearchFilter()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            ApplySearchFilter();
            return;
        }

        if (_searchDebounceTimer == null)
        {
            _searchDebounceTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(220)
            };
            _searchDebounceTimer.Tick += (_, _) =>
            {
                _searchDebounceTimer.Stop();
                ApplySearchFilter();
            };
        }

        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void StopDebounceTimer()
    {
        _searchDebounceTimer?.Stop();
    }

    private void ApplyFilters()
    {
        if (!ValidateDateRange())
        {
            _allScopeEvents.Clear();
            AuditEvents.Clear();
            CriticalEvents.Clear();
            SelectedAuditEvent = null;
            TotalEventsCount = 0;
            CriticalEventsCount = 0;
            RebuildActiveFilterChips();
            NotifyCollectionStateChanged();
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

            _allScopeSummaries.Clear();
            _allScopeSummaries.AddRange(summaries);

            _allScopeEvents.Clear();
            _allScopeEvents.AddRange(events);

            ApplySearchFilter();
        }
        catch (InvalidOperationException ex)
        {
            _allScopeSummaries.Clear();
            _allScopeEvents.Clear();
            EmployeeSummaries.Clear();
            AuditEvents.Clear();
            CriticalEvents.Clear();
            SelectedAuditEvent = null;
            AuditedUsersCount = 0;
            TotalSalesCount = 0;
            TotalSalesAmount = 0m;
            TotalAdjustmentsCount = 0;
            TotalEventsCount = 0;
            CriticalEventsCount = 0;
            RebuildActiveFilterChips();
            NotifyCollectionStateChanged();
            SetErrorStatus(ex.Message);
        }
    }

    private void ApplySearchFilter()
    {
        var query = (SearchQuery ?? string.Empty).Trim();
        var selectedGuid = SelectedEmployeeFilter?.UserGuid;

        IEnumerable<EmployeeAuditSummaryDto> visibleSummaries = _allScopeSummaries;
        if (!string.IsNullOrEmpty(query))
            visibleSummaries = visibleSummaries.Where(s => MatchesSummarySearch(s, query));

        _isUpdatingFilters = true;
        try
        {
            EmployeeSummaries.Clear();
            foreach (var item in visibleSummaries)
                EmployeeSummaries.Add(item);

            SelectedEmployeeSummary = selectedGuid.HasValue
                ? EmployeeSummaries.FirstOrDefault(s => s.UserGuid == selectedGuid.Value)
                : null;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        IEnumerable<EmployeeAuditEventDto> visibleEvents = _allScopeEvents;
        if (!string.IsNullOrEmpty(query))
            visibleEvents = visibleEvents.Where(e => MatchesEventSearch(e, query));

        AuditEvents.Clear();
        CriticalEvents.Clear();
        foreach (var ev in visibleEvents)
        {
            AuditEvents.Add(ev);
            if (ev.IsCriticalOperation)
                CriticalEvents.Add(ev);
        }

        if (SelectedAuditEvent != null && !AuditEvents.Contains(SelectedAuditEvent))
            SelectedAuditEvent = null;

        // Preserve existing KPI formulas strictly against the scoped employee summaries.
        var kpiScope = GetScopedSummaries();
        AuditedUsersCount = kpiScope.Count;
        TotalSalesCount = kpiScope.Sum(s => s.SalesCount);
        TotalSalesAmount = kpiScope.Sum(s => s.SalesTotalAmount);
        TotalAdjustmentsCount = kpiScope.Sum(s => s.AdjustmentsCount);
        TotalEventsCount = AuditEvents.Count;
        CriticalEventsCount = CriticalEvents.Count;

        var scopeLabel = selectedGuid.HasValue && SelectedEmployeeFilter != null
            ? SelectedEmployeeFilter.Label
            : "todos los empleados";
        SummaryLineText = AuditEvents.Count == 0
            ? $"Sin eventos auditados para {scopeLabel} con los criterios actuales."
            : $"{AuditEvents.Count} evento(s) registrados para {scopeLabel}. Haz clic en una fila para ver el detalle.";

        CriticalSummaryLineText = CriticalEvents.Count == 0
            ? "No se detectaron operaciones críticas en el período y filtros seleccionados."
            : $"{CriticalEvents.Count} operación(es) sensible(s) detectadas (anulaciones, reversiones, reembolsos, liquidaciones y ajustes manuales).";

        RebuildActiveFilterChips();
        NotifyCollectionStateChanged();
    }

    private static bool MatchesEventSearch(EmployeeAuditEventDto ev, string query)
    {
        return ContainsIgnoreCase(ev.ActorName, query)
            || ContainsIgnoreCase(ev.FullActorGuid, query)
            || ContainsIgnoreCase(ev.ShortActorGuid, query)
            || ContainsIgnoreCase(ev.ProductSku, query)
            || ContainsIgnoreCase(ev.ProductName, query)
            || ContainsIgnoreCase(ev.CustomerName, query)
            || ContainsIgnoreCase(ev.Reference, query)
            || ContainsIgnoreCase(ev.ReceiptReference, query)
            || ContainsIgnoreCase(ev.TransactionId, query)
            || ContainsIgnoreCase(ev.ActionLabel, query)
            || ContainsIgnoreCase(ev.Category, query)
            || ContainsIgnoreCase(ev.PaymentMethodLabel, query)
            || ContainsIgnoreCase(ev.Notes, query)
            || ContainsIgnoreCase(ev.CriticalReasonLabel, query);
    }

    private static bool MatchesSummarySearch(EmployeeAuditSummaryDto summary, string query)
    {
        return ContainsIgnoreCase(summary.DisplayName, query)
            || ContainsIgnoreCase(summary.Username, query)
            || ContainsIgnoreCase(summary.FullGuidText, query)
            || ContainsIgnoreCase(summary.ShortGuid, query)
            || ContainsIgnoreCase(summary.RoleLabel, query)
            || ContainsIgnoreCase(summary.StatusLabel, query);
    }

    private static bool ContainsIgnoreCase(string? text, string query) =>
        !string.IsNullOrEmpty(text) && text.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void RebuildActiveFilterChips()
    {
        ActiveFilterChips.Clear();

        if (FromDate.HasValue || ToDate.HasValue)
        {
            var dateValue = (FromDate, ToDate) switch
            {
                (DateTime f, DateTime t) when f.Date == t.Date => f.ToString("dd/MM/yyyy"),
                (DateTime f, DateTime t) => $"{f:dd/MM/yyyy} a {t:dd/MM/yyyy}",
                (DateTime f, null) => $"Desde {f:dd/MM/yyyy}",
                (null, DateTime t) => $"Hasta {t:dd/MM/yyyy}",
                _ => string.Empty
            };
            ActiveFilterChips.Add(new ActiveAuditFilterChip("DateRange", "Fecha", dateValue));
        }

        if (SelectedEmployeeFilter?.UserGuid is Guid)
            ActiveFilterChips.Add(new ActiveAuditFilterChip("Employee", "Empleado", SelectedEmployeeFilter.Label));

        if (!string.IsNullOrWhiteSpace(SelectedCategoryFilter?.Value))
            ActiveFilterChips.Add(new ActiveAuditFilterChip("Category", "Categoría", SelectedCategoryFilter.Label));

        if (!string.IsNullOrWhiteSpace(SearchQuery))
            ActiveFilterChips.Add(new ActiveAuditFilterChip("Search", "Búsqueda", SearchQuery.Trim()));

        OnPropertyChanged(nameof(HasActiveFilters));
    }

    private void NotifyCollectionStateChanged()
    {
        OnPropertyChanged(nameof(HasNoAuditEvents));
        OnPropertyChanged(nameof(HasNoEmployeeSummaries));
        OnPropertyChanged(nameof(HasNoCriticalEvents));
        OnPropertyChanged(nameof(HasCriticalEvents));
    }

    private void RefreshEmployeeFilters()
    {
        _isUpdatingFilters = true;
        try
        {
            var previousGuid = SelectedEmployeeFilter?.UserGuid;
            EmployeeFilters.Clear();
            EmployeeFilters.Add(new EmployeeFilterOption(null, "Todos los empleados"));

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
            ? _allScopeSummaries.Where(s => s.UserGuid == selectedGuid.Value).ToList()
            : _allScopeSummaries.ToList();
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
