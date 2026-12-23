using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.UI.ViewModels;

public partial class AuditViewModel
{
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

    [RelayCommand]
    public void FilterBySelectedEventEmployee()
    {
        if (SelectedAuditEvent?.ActorGuid is not Guid guid || guid == Guid.Empty)
            return;

        var option = EmployeeFilters.FirstOrDefault(f => f.UserGuid == guid);
        if (option != null)
            SelectedEmployeeFilter = option;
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

    internal Dispatcher? SearchDispatcherOverride { get; set; }

    private void ScheduleSearchFilter()
    {
        var dispatcher = SearchDispatcherOverride ?? System.Windows.Application.Current?.Dispatcher;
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
            _searchDebounceTimer.Tick += OnSearchDebounceTick;
        }

        _pendingSearchVersion = _sessionVersion;
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void OnSearchDebounceTick(object? sender, EventArgs e)
    {
        _searchDebounceTimer?.Stop();
        if (_disposed || _pendingSearchVersion != _sessionVersion)
            return;

        ApplySearchFilter();
    }

    private void StopDebounceTimer()
    {
        _pendingSearchVersion = -1;
        if (_searchDebounceTimer != null)
        {
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Tick -= OnSearchDebounceTick;
            _searchDebounceTimer = null;
        }
    }

    private void ApplyFilters()
    {
        if (!ValidateDateRange())
        {
            _allScopeEvents.Clear();
            _allScopeCashClosures.Clear();
            AuditEvents.Clear();
            CriticalEvents.Clear();
            CashClosures.Clear();
            SelectedAuditEvent = null;
            SelectedCashClosure = null;
            TotalEventsCount = 0;
            CriticalEventsCount = 0;
            CashClosuresCount = 0;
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

            _allScopeCashClosures.Clear();
            if (_cashClosureService != null)
            {
                _allScopeCashClosures.AddRange(_cashClosureService.GetClosures(selectedGuid, FromDate, ToDate));
            }

            ApplySearchFilter();
        }
        catch (InvalidOperationException ex)
        {
            _allScopeSummaries.Clear();
            _allScopeEvents.Clear();
            _allScopeCashClosures.Clear();
            EmployeeSummaries.Clear();
            AuditEvents.Clear();
            CriticalEvents.Clear();
            CashClosures.Clear();
            SelectedAuditEvent = null;
            SelectedCashClosure = null;
            AuditedUsersCount = 0;
            TotalSalesCount = 0;
            TotalSalesAmount = 0m;
            TotalAdjustmentsCount = 0;
            TotalEventsCount = 0;
            CriticalEventsCount = 0;
            CashClosuresCount = 0;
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

        IEnumerable<CashClosureSummaryDto> visibleClosures = _allScopeCashClosures;
        if (!string.IsNullOrEmpty(query))
            visibleClosures = visibleClosures.Where(c => MatchesCashClosureSearch(c, query));

        CashClosures.Clear();
        foreach (var closure in visibleClosures)
            CashClosures.Add(closure);

        if (SelectedCashClosure != null && !CashClosures.Contains(SelectedCashClosure))
            SelectedCashClosure = null;

        // Preserve existing KPI formulas strictly against the scoped employee summaries.
        var kpiScope = GetScopedSummaries();
        AuditedUsersCount = kpiScope.Count;
        TotalSalesCount = kpiScope.Sum(s => s.SalesCount);
        TotalSalesAmount = kpiScope.Sum(s => s.SalesTotalAmount);
        TotalAdjustmentsCount = kpiScope.Sum(s => s.AdjustmentsCount);
        TotalEventsCount = AuditEvents.Count;
        CriticalEventsCount = CriticalEvents.Count;
        CashClosuresCount = CashClosures.Count;

        var scopeLabel = selectedGuid.HasValue && SelectedEmployeeFilter != null
            ? SelectedEmployeeFilter.Label
            : "todos los empleados";
        SummaryLineText = AuditEvents.Count == 0
            ? $"Sin eventos auditados para {scopeLabel} con los criterios actuales."
            : $"{AuditEvents.Count} evento(s) registrados para {scopeLabel}. Haz clic en una fila para ver el detalle.";

        CriticalSummaryLineText = CriticalEvents.Count == 0
            ? "No se detectaron operaciones críticas en el período y filtros seleccionados."
            : $"{CriticalEvents.Count} operación(es) sensible(s) detectadas (anulaciones, reversiones, reembolsos, liquidaciones y ajustes manuales).";

        CashClosuresSummaryLineText = CashClosures.Count == 0
            ? $"Sin cierres de caja registrados para {scopeLabel} en el período actual."
            : $"{CashClosures.Count} cierre(s) de caja registrados para {scopeLabel}.";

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

    private static bool MatchesCashClosureSearch(CashClosureSummaryDto closure, string query)
    {
        return ContainsIgnoreCase(closure.FolioCode, query)
            || ContainsIgnoreCase(closure.EmployeeName, query)
            || ContainsIgnoreCase(closure.ShortEmployeeGuid, query)
            || ContainsIgnoreCase(closure.EmployeeGuid.ToString("D"), query)
            || ContainsIgnoreCase(closure.ClosedByName, query)
            || ContainsIgnoreCase(closure.DifferenceStatusLabel, query)
            || ContainsIgnoreCase(closure.CurrencyCode, query)
            || ContainsIgnoreCase(closure.Notes, query);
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
}
