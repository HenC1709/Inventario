using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.UI.ViewModels;

public partial class ReportsViewModel
{
    /// <summary>
    /// Runs the 30-day low-rotation audit and displays the results preview in the UI.
    /// </summary>
    [RelayCommand]
    public void GenerateLowRotationReport()
    {
        ClearStatus();
        PopulateLowRotationAudit();
        HasGeneratedAudit = true;
        IsShowingModificationsReport = false;
        IsShowingEmployeeAudit = false;
        SetSuccessStatus("Auditoría de rotación baja generada correctamente.");
    }

    /// <summary>
    /// Generates and previews the product modifications audit report.
    /// </summary>
    [RelayCommand]
    public void GenerateModificationsReport()
    {
        ClearStatus();
        RefreshEmployeeFilters();
        PopulateModificationsReport();
        HasGeneratedModificationsReport = true;
        IsShowingModificationsReport = true;
        IsShowingEmployeeAudit = false;
        SetSuccessStatus("Reporte de modificaciones generado correctamente.");
    }

    /// <summary>
    /// Generates and previews the separate per-employee GUID audit workspace.
    /// </summary>
    [RelayCommand]
    public void GenerateEmployeeAuditReport()
    {
        ClearStatus();
        if (_employeeAuditService == null)
        {
            SetErrorStatus("El servicio de auditoría por empleado no está disponible.");
            return;
        }

        try
        {
            if (_settingsService != null)
                CurrencyCode = _settingsService.GetSettings().CurrencyCode;

            RefreshEmployeeFilters();
            PopulateEmployeeAudit();
            HasGeneratedEmployeeAudit = true;
            IsShowingModificationsReport = false;
            IsShowingEmployeeAudit = true;
            SetSuccessStatus("Auditoría por empleado generada correctamente.");
        }
        catch (InvalidOperationException ex)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Clears the active employee filter in the per-employee audit view so all users are shown.
    /// </summary>
    [RelayCommand]
    public void ClearEmployeeAuditFilter()
    {
        _isUpdatingAuditFilters = true;
        try
        {
            EmployeeAuditFromDate = null;
            EmployeeAuditToDate = null;
            SelectedEmployeeAuditSummary = null;
            if (EmployeeAuditFilters.Count > 0)
                SelectedEmployeeAuditFilter = EmployeeAuditFilters[0];
            SelectedEmployeeAuditCategoryFilter = EmployeeAuditCategoryFilters[0];
        }
        finally
        {
            _isUpdatingAuditFilters = false;
        }

        if (HasGeneratedEmployeeAudit)
            PopulateEmployeeAudit();
    }

    partial void OnSelectedModificationActionFilterChanged(StringFilterOption? value)
    {
        if (!_isUpdatingAuditFilters && HasGeneratedModificationsReport)
            PopulateModificationsReport();
    }

    partial void OnSelectedModificationEmployeeFilterChanged(EmployeeFilterOption? value)
    {
        if (!_isUpdatingAuditFilters && HasGeneratedModificationsReport)
            PopulateModificationsReport();
    }

    partial void OnSelectedEmployeeAuditFilterChanged(EmployeeFilterOption? value)
    {
        if (_isUpdatingAuditFilters || !HasGeneratedEmployeeAudit)
            return;

        _isUpdatingAuditFilters = true;
        try
        {
            SelectedEmployeeAuditSummary = value?.UserGuid is Guid guid
                ? EmployeeAuditSummaries.FirstOrDefault(s => s.UserGuid == guid)
                : null;
        }
        finally
        {
            _isUpdatingAuditFilters = false;
        }

        PopulateEmployeeAudit();
    }

    partial void OnSelectedEmployeeAuditCategoryFilterChanged(StringFilterOption? value)
    {
        if (!_isUpdatingAuditFilters && HasGeneratedEmployeeAudit)
            PopulateEmployeeAudit();
    }

    partial void OnEmployeeAuditFromDateChanged(DateTime? value)
    {
        if (!_isUpdatingAuditFilters && HasGeneratedEmployeeAudit)
            PopulateEmployeeAudit();
    }

    partial void OnEmployeeAuditToDateChanged(DateTime? value)
    {
        if (!_isUpdatingAuditFilters && HasGeneratedEmployeeAudit)
            PopulateEmployeeAudit();
    }

    partial void OnSelectedEmployeeAuditSummaryChanged(EmployeeAuditSummaryDto? value)
    {
        if (_isUpdatingAuditFilters || !HasGeneratedEmployeeAudit)
            return;

        _isUpdatingAuditFilters = true;
        try
        {
            SelectedEmployeeAuditFilter = value != null
                ? EmployeeAuditFilters.FirstOrDefault(f => f.UserGuid == value.UserGuid) ?? EmployeeAuditFilters.FirstOrDefault()
                : EmployeeAuditFilters.FirstOrDefault();
        }
        finally
        {
            _isUpdatingAuditFilters = false;
        }

        PopulateEmployeeAudit();
    }

    private void PopulateLowRotationAudit()
    {
        var items = _inventoryService.GetLowRotationProducts(DefaultAuditDays).ToList();

        LowRotationItems.Clear();
        foreach (var item in items)
        {
            LowRotationItems.Add(item);
        }

        AuditSummaryText = LowRotationItems.Count == 0
            ? $"Sin novedades: todos los productos registraron movimientos en los últimos {DefaultAuditDays} días."
            : $"{LowRotationItems.Count} producto(s) sin movimientos en los últimos {DefaultAuditDays} días.";

        OnPropertyChanged(nameof(HasNoLowRotationItems));
    }

    private void PopulateModificationsReport()
    {
        var actionType = SelectedModificationActionFilter?.Value;
        var actorGuid = SelectedModificationEmployeeFilter?.UserGuid;

        var filter = string.IsNullOrWhiteSpace(actionType) && !actorGuid.HasValue
            ? null
            : new ProductModificationFilter(ActionType: actionType, PerformedByGuid: actorGuid);

        try
        {
            var items = _inventoryService.GetProductModifications(filter).ToList();

            ModificationItems.Clear();
            foreach (var item in items)
            {
                ModificationItems.Add(item);
            }

            ModificationsSummaryText = ModificationItems.Count == 0
                ? "Sin modificaciones registradas para el criterio actual."
                : $"{ModificationItems.Count} modificación(es) auditada(s) registradas localmente.";
        }
        catch (InvalidOperationException ex)
        {
            ModificationItems.Clear();
            ModificationsSummaryText = string.Empty;
            SetErrorStatus(ex.Message);
        }

        OnPropertyChanged(nameof(HasNoModificationItems));
    }

    private void PopulateEmployeeAudit()
    {
        if (_employeeAuditService == null)
            return;

        if (EmployeeAuditFromDate.HasValue
            && EmployeeAuditToDate.HasValue
            && EmployeeAuditFromDate.Value.Date > EmployeeAuditToDate.Value.Date)
        {
            EmployeeAuditEvents.Clear();
            SetErrorStatus("La fecha 'Desde' no puede ser posterior a la fecha 'Hasta'.");
            OnPropertyChanged(nameof(HasNoEmployeeAuditEvents));
            return;
        }

        try
        {
            var summaries = _employeeAuditService.GetEmployeeAuditSummaries(EmployeeAuditFromDate, EmployeeAuditToDate);
            var selectedGuid = SelectedEmployeeAuditFilter?.UserGuid;
            var category = SelectedEmployeeAuditCategoryFilter?.Value;
            var events = _employeeAuditService.GetEmployeeAuditEvents(selectedGuid, EmployeeAuditFromDate, EmployeeAuditToDate, category);

            _isUpdatingAuditFilters = true;
            try
            {
                EmployeeAuditSummaries.Clear();
                foreach (var summary in summaries)
                    EmployeeAuditSummaries.Add(summary);

                SelectedEmployeeAuditSummary = selectedGuid.HasValue
                    ? EmployeeAuditSummaries.FirstOrDefault(s => s.UserGuid == selectedGuid.Value)
                    : null;
            }
            finally
            {
                _isUpdatingAuditFilters = false;
            }

            EmployeeAuditEvents.Clear();
            foreach (var ev in events)
                EmployeeAuditEvents.Add(ev);

            var scopeLabel = selectedGuid.HasValue && SelectedEmployeeAuditFilter != null
                ? SelectedEmployeeAuditFilter.Label
                : "todos los empleados";

            EmployeeAuditSummaryText = EmployeeAuditEvents.Count == 0
                ? $"Sin eventos auditados para {scopeLabel}."
                : $"{EmployeeAuditSummaries.Count} cuenta(s) con GUID · {EmployeeAuditEvents.Count} evento(s) para {scopeLabel}.";
        }
        catch (InvalidOperationException ex)
        {
            EmployeeAuditSummaries.Clear();
            EmployeeAuditEvents.Clear();
            SelectedEmployeeAuditSummary = null;
            EmployeeAuditSummaryText = string.Empty;
            SetErrorStatus(ex.Message);
        }

        OnPropertyChanged(nameof(HasNoEmployeeAuditEvents));
    }

    private void RefreshEmployeeFilters()
    {
        if (_userService == null)
            return;

        _isUpdatingAuditFilters = true;
        try
        {
            var prevModGuid = SelectedModificationEmployeeFilter?.UserGuid;
            var prevAuditGuid = SelectedEmployeeAuditFilter?.UserGuid;

            EmployeeAuditFilters.Clear();
            EmployeeAuditFilters.Add(new EmployeeFilterOption(null, "Empleado: Todos"));

            foreach (var user in _userService.GetUsers())
            {
                EmployeeAuditFilters.Add(new EmployeeFilterOption(user.UserGuid, $"{user.DisplayName} ({user.ShortGuid})"));
            }

            SelectedModificationEmployeeFilter = prevModGuid.HasValue
                ? EmployeeAuditFilters.FirstOrDefault(f => f.UserGuid == prevModGuid.Value) ?? EmployeeAuditFilters[0]
                : EmployeeAuditFilters[0];

            SelectedEmployeeAuditFilter = prevAuditGuid.HasValue
                ? EmployeeAuditFilters.FirstOrDefault(f => f.UserGuid == prevAuditGuid.Value) ?? EmployeeAuditFilters[0]
                : EmployeeAuditFilters[0];
        }
        catch (InvalidOperationException)
        {
            // Non-admin session: keep empty filter list.
        }
        finally
        {
            _isUpdatingAuditFilters = false;
        }
    }
}
