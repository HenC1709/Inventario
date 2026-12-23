using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

public partial class StoreCreditsViewModel
{
    private readonly List<CustomerCreditProfileDto> _allCustomerProfiles = new();
    private readonly List<CreditAuthorizationRequestDto> _allAuthorizationRequests = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAccountsSection))]
    [NotifyPropertyChangedFor(nameof(ShowCustomersSection))]
    [NotifyPropertyChangedFor(nameof(ShowRequestsSection))]
    private int _selectedSectionIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotOwner))]
    [NotifyPropertyChangedFor(nameof(ShowOwnerFinancialKpis))]
    [NotifyPropertyChangedFor(nameof(ShowOperationalKpis))]
    [NotifyPropertyChangedFor(nameof(CanSubmitCustomerRequest))]
    [NotifyPropertyChangedFor(nameof(CanOwnerApproveSelectedRequest))]
    [NotifyPropertyChangedFor(nameof(CanOwnerSuspendSelectedCustomer))]
    [NotifyPropertyChangedFor(nameof(CanOwnerReactivateSelectedCustomer))]
    private bool _isOwner;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveCustomerFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyCustomersTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyCustomersSubtitle))]
    private string _customerSearchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomerFilterAll))]
    [NotifyPropertyChangedFor(nameof(IsCustomerFilterNotAuthorized))]
    [NotifyPropertyChangedFor(nameof(IsCustomerFilterPending))]
    [NotifyPropertyChangedFor(nameof(IsCustomerFilterAuthorized))]
    [NotifyPropertyChangedFor(nameof(IsCustomerFilterDelinquent))]
    [NotifyPropertyChangedFor(nameof(IsCustomerFilterSuspended))]
    [NotifyPropertyChangedFor(nameof(IsCustomerFilterRejected))]
    [NotifyPropertyChangedFor(nameof(HasActiveCustomerFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyCustomersTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyCustomersSubtitle))]
    private string _selectedCustomerStatusFilter = "All";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCustomerProfile))]
    [NotifyPropertyChangedFor(nameof(HasNoSelectedCustomerProfile))]
    [NotifyPropertyChangedFor(nameof(CanSubmitCustomerRequest))]
    [NotifyPropertyChangedFor(nameof(CustomerRequestActionLabel))]
    [NotifyPropertyChangedFor(nameof(CanOwnerSuspendSelectedCustomer))]
    [NotifyPropertyChangedFor(nameof(CanOwnerReactivateSelectedCustomer))]
    private CustomerCreditProfileDto? _selectedCustomerProfile;

    [ObservableProperty]
    private bool _isNewCustomerPanelOpen;

    [ObservableProperty]
    private string _newCustomerFullName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewCustomerDocumentMaxLength))]
    [NotifyPropertyChangedFor(nameof(NewCustomerDocumentPlaceholder))]
    private CustomerDocumentType _selectedNewCustomerDocType = CustomerDocumentType.Cc;

    [ObservableProperty]
    private string _newCustomerDocNumber = string.Empty;

    [ObservableProperty]
    private string _newCustomerPhone = string.Empty;

    [ObservableProperty]
    private string _customerRequestLimitText = string.Empty;

    [ObservableProperty]
    private string _customerRequestJustification = string.Empty;

    [ObservableProperty]
    private string _ownerLimitAmountText = string.Empty;

    [ObservableProperty]
    private string _ownerLimitNotes = string.Empty;

    [ObservableProperty]
    private string _ownerSuspensionReason = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequestsTabLabel))]
    [NotifyPropertyChangedFor(nameof(HasPendingRequests))]
    [NotifyPropertyChangedFor(nameof(PendingRequestsKpiSubtitle))]
    [NotifyPropertyChangedFor(nameof(OwnerPendingRequestsChipText))]
    private int _pendingRequestsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveRequestFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyRequestsTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyRequestsSubtitle))]
    private string _requestSearchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRequestFilterPending))]
    [NotifyPropertyChangedFor(nameof(IsRequestFilterApproved))]
    [NotifyPropertyChangedFor(nameof(IsRequestFilterRejected))]
    [NotifyPropertyChangedFor(nameof(IsRequestFilterAll))]
    [NotifyPropertyChangedFor(nameof(HasActiveRequestFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyRequestsTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyRequestsSubtitle))]
    private string _selectedRequestStatusFilter = "Pending";

    [ObservableProperty]
    private bool _showAllRequests;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAuthorizationRequest))]
    [NotifyPropertyChangedFor(nameof(HasNoSelectedAuthorizationRequest))]
    [NotifyPropertyChangedFor(nameof(CanOwnerApproveSelectedRequest))]
    [NotifyPropertyChangedFor(nameof(SelectedRequestCustomerProfile))]
    [NotifyPropertyChangedFor(nameof(HasSelectedRequestCustomerProfile))]
    [NotifyPropertyChangedFor(nameof(ShowApprovalCurrentLimit))]
    [NotifyPropertyChangedFor(nameof(ApprovalPreviewCurrentLimitFormatted))]
    [NotifyPropertyChangedFor(nameof(ApprovalPreviewNewLimitFormatted))]
    [NotifyPropertyChangedFor(nameof(ApprovalPreviewEffectiveDateLabel))]
    [NotifyPropertyChangedFor(nameof(ResolvedEffectiveDateSummary))]
    [NotifyPropertyChangedFor(nameof(HasResolvedEffectiveDateSummary))]
    private CreditAuthorizationRequestDto? _selectedAuthorizationRequest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApprovalPreviewNewLimitFormatted))]
    private string _ownerApprovalLimitText = string.Empty;

    [ObservableProperty]
    private string _ownerReviewNotes = string.Empty;

    /// <summary>Gets all customer credit profiles matching <see cref="CustomerSearchText"/>.</summary>
    public ObservableCollection<CustomerCreditProfileDto> CustomerProfiles { get; } = new();

    /// <summary>Gets pending or historical credit authorization requests.</summary>
    public ObservableCollection<CreditAuthorizationRequestDto> AuthorizationRequests { get; } = new();

    public bool ShowAccountsSection => SelectedSectionIndex == 0;
    public bool ShowCustomersSection => SelectedSectionIndex == 1;
    public bool ShowRequestsSection => SelectedSectionIndex == 2;
    public bool IsNotOwner => !IsOwner;
    public bool ShowOwnerFinancialKpis => IsOwner;
    public bool ShowOperationalKpis => !IsOwner;
    public bool HasPendingRequests => PendingRequestsCount > 0;

    public string OverdueKpiSubtitle => OverdueAccountsCount > 0
        ? "Requieren seguimiento de cobro"
        : "Sin cuentas vencidas";

    public string PendingRequestsKpiSubtitle => PendingRequestsCount == 1
        ? "1 solicitud pendiente de revisión"
        : (PendingRequestsCount > 0
            ? $"{PendingRequestsCount} solicitudes pendientes"
            : "Sin solicitudes pendientes");

    public string OwnerPendingRequestsChipText => PendingRequestsCount == 1
        ? "1 solicitud"
        : $"{PendingRequestsCount} solicitudes";

    public bool HasNoCustomerProfiles => CustomerProfiles.Count == 0;
    public bool HasSelectedCustomerProfile => SelectedCustomerProfile != null;
    public bool HasNoSelectedCustomerProfile => SelectedCustomerProfile == null;
    public bool HasNoAuthorizationRequests => AuthorizationRequests.Count == 0;
    public bool HasSelectedAuthorizationRequest => SelectedAuthorizationRequest != null;
    public bool HasNoSelectedAuthorizationRequest => SelectedAuthorizationRequest == null;

    public bool IsCustomerFilterAll => string.Equals(SelectedCustomerStatusFilter, "All", StringComparison.Ordinal);
    public bool IsCustomerFilterNotAuthorized => string.Equals(SelectedCustomerStatusFilter, "NotAuthorized", StringComparison.Ordinal);
    public bool IsCustomerFilterPending => string.Equals(SelectedCustomerStatusFilter, "Pending", StringComparison.Ordinal);
    public bool IsCustomerFilterAuthorized => string.Equals(SelectedCustomerStatusFilter, "Authorized", StringComparison.Ordinal);
    public bool IsCustomerFilterDelinquent => string.Equals(SelectedCustomerStatusFilter, "Delinquent", StringComparison.Ordinal);
    public bool IsCustomerFilterSuspended => string.Equals(SelectedCustomerStatusFilter, "Suspended", StringComparison.Ordinal);
    public bool IsCustomerFilterRejected => string.Equals(SelectedCustomerStatusFilter, "Rejected", StringComparison.Ordinal);

    public bool HasActiveCustomerFilters => !string.IsNullOrWhiteSpace(CustomerSearchText) || !IsCustomerFilterAll;

    public string EmptyCustomersTitle => _allCustomerProfiles.Count == 0
        ? "Aún no hay clientes registrados"
        : "No hay clientes con el filtro actual";

    public string EmptyCustomersSubtitle => _allCustomerProfiles.Count == 0
        ? "Use «+ Registrar cliente» para crear la ficha de un cliente con cédula o PPT."
        : "Pruebe con otro término de búsqueda o vuelva al filtro «Todos».";

    public string CurrentActorRoleDisplayLabel => RolePermissions.GetDisplayLabel(_authService?.CurrentUser);

    public bool IsRequestFilterPending => string.Equals(SelectedRequestStatusFilter, "Pending", StringComparison.Ordinal);
    public bool IsRequestFilterApproved => string.Equals(SelectedRequestStatusFilter, "Approved", StringComparison.Ordinal);
    public bool IsRequestFilterRejected => string.Equals(SelectedRequestStatusFilter, "Rejected", StringComparison.Ordinal);
    public bool IsRequestFilterAll => string.Equals(SelectedRequestStatusFilter, "All", StringComparison.Ordinal);
    public bool HasActiveRequestFilters => !string.IsNullOrWhiteSpace(RequestSearchText) || !IsRequestFilterAll;

    public string EmptyRequestsTitle => _allAuthorizationRequests.Count == 0
        ? "Aún no hay solicitudes registradas"
        : (IsRequestFilterPending && string.IsNullOrWhiteSpace(RequestSearchText)
            ? "No hay solicitudes pendientes"
            : "No hay solicitudes con el filtro actual");

    public string EmptyRequestsSubtitle => _allAuthorizationRequests.Count == 0
        ? "Las solicitudes de autorización inicial o aumento de cupo aparecerán aquí."
        : (IsRequestFilterPending && string.IsNullOrWhiteSpace(RequestSearchText)
            ? "Todas las solicitudes han sido gestionadas. Puede consultar el historial en «Aprobadas», «Rechazadas» o «Todos»."
            : "Pruebe otro criterio de búsqueda o consulte todas las solicitudes.");

    public CustomerCreditProfileDto? SelectedRequestCustomerProfile => SelectedAuthorizationRequest == null
        ? null
        : _allCustomerProfiles.FirstOrDefault(p => p.CustomerId == SelectedAuthorizationRequest.CustomerId);

    public bool HasSelectedRequestCustomerProfile => SelectedRequestCustomerProfile != null;

    public bool ShowApprovalCurrentLimit => SelectedAuthorizationRequest != null
        && (SelectedAuthorizationRequest.IsLimitIncrease || SelectedRequestCustomerProfile?.HasActiveLine == true);

    public string ApprovalPreviewCurrentLimitFormatted => SelectedRequestCustomerProfile != null
        ? SelectedRequestCustomerProfile.ApprovedLimitFormatted
        : CurrencyFormatter.Format(0m, CurrencyCode);

    public string ApprovalPreviewNewLimitFormatted
    {
        get
        {
            var currency = SelectedAuthorizationRequest?.CurrencyCode ?? CurrencyCode;
            if (MonetaryInputParser.TryParsePositive(OwnerApprovalLimitText, currency, out var parsed))
                return CurrencyFormatter.Format(parsed, currency);

            return SelectedAuthorizationRequest != null
                ? SelectedAuthorizationRequest.RequestedLimitFormatted
                : CurrencyFormatter.Format(0m, currency);
        }
    }

    public string ApprovalPreviewEffectiveDateLabel
    {
        get
        {
            if (SelectedAuthorizationRequest == null)
                return string.Empty;

            var isIncreaseOnActive = SelectedRequestCustomerProfile?.HasActiveLine == true
                || SelectedAuthorizationRequest.IsLimitIncrease;
            if (!isIncreaseOnActive)
                return "Inmediata (al confirmar)";

            var tzId = _settingsService?.GetSettings().BusinessTimeZoneId ?? AppSettings.DefaultBusinessTimeZoneId;
            var nextDay = CreditPricingCalculator.ResolveBusinessDate(tzId, DateTime.UtcNow).AddDays(1);
            return $"Día calendario siguiente ({nextDay.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)})";
        }
    }

    public bool HasResolvedEffectiveDateSummary => !string.IsNullOrEmpty(ResolvedEffectiveDateSummary);

    public string ResolvedEffectiveDateSummary
    {
        get
        {
            if (SelectedAuthorizationRequest == null || SelectedAuthorizationRequest.Status != CreditRequestStatus.Approved)
                return string.Empty;

            var profile = SelectedRequestCustomerProfile;
            if (profile?.HasScheduledIncrease == true && SelectedAuthorizationRequest.IsLimitIncrease)
                return $"Vigente desde {profile.ScheduledEffectiveDateLabel} (aumento programado)";

            if (SelectedAuthorizationRequest.IsLimitIncrease && SelectedAuthorizationRequest.ReviewedAtUtc.HasValue)
            {
                var tzId = _settingsService?.GetSettings().BusinessTimeZoneId ?? AppSettings.DefaultBusinessTimeZoneId;
                var effective = CreditPricingCalculator.ResolveBusinessDate(tzId, SelectedAuthorizationRequest.ReviewedAtUtc.Value).AddDays(1);
                return $"Entrada en vigor: {effective.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
            }

            return "Entrada en vigor: Inmediata";
        }
    }

    // Owner manages credit lines directly and never sees redundant self-request forms.
    public bool CanSubmitCustomerRequest => !IsOwner
        && SelectedCustomerProfile != null
        && !SelectedCustomerProfile.HasPendingRequest
        && !SelectedCustomerProfile.IsDelinquent;

    public string CustomerRequestActionLabel => SelectedCustomerProfile?.HasActiveLine == true
        ? "Solicitar aumento de cupo"
        : "Solicitar autorización inicial";

    public bool CanOwnerSuspendSelectedCustomer => IsOwner
        && SelectedCustomerProfile?.LineStatus == CreditLineStatus.Active;

    public bool CanOwnerReactivateSelectedCustomer => IsOwner
        && SelectedCustomerProfile?.LineStatus == CreditLineStatus.Suspended;

    public bool CanOwnerApproveSelectedRequest => IsOwner
        && SelectedAuthorizationRequest?.Status == CreditRequestStatus.Pending;

    public string RequestsTabLabel => PendingRequestsCount > 0
        ? $"Solicitudes ({PendingRequestsCount})"
        : "Solicitudes";

    public int NewCustomerDocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedNewCustomerDocType);
    public string NewCustomerDocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedNewCustomerDocType);

    public string SelectedSubtotalFormatted => SelectedAccount?.SubtotalAmount.HasValue == true
        ? CurrencyFormatter.Format(SelectedAccount.SubtotalAmount.Value, CurrencyCode)
        : SelectedOriginalFormatted;

    public string SelectedFinancingLabel => SelectedAccount != null && SelectedAccount.FinancingPercent > 0m
        ? $"Financiación ({SelectedAccount.FinancingPercent:0.##}%)"
        : "Financiación (0%)";

    public string SelectedFinancingAmountFormatted => SelectedAccount != null
        ? CurrencyFormatter.Format(SelectedAccount.FinancingAmount, CurrencyCode)
        : CurrencyFormatter.Format(0m, CurrencyCode);

    /// <summary>Switches between Cuentas por cobrar (0), Clientes y líneas (1), and Solicitudes (2).</summary>
    [RelayCommand]
    public void SelectSection(string? indexText)
    {
        if (int.TryParse(indexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) && idx is >= 0 and <= 2)
        {
            SelectedSectionIndex = idx;
            ClearStatus();
            if (idx > 0)
                LoadGovernanceData();
        }
    }

    /// <summary>Opens the catalog-backed authorized credit sale modal window.</summary>
    [RelayCommand]
    public void OpenCreditSaleWindow()
    {
        ClearStatus();
        if (_customerCreditService == null || _catalogService == null || _inventoryService == null)
        {
            SetErrorStatus("El servicio de ventas a crédito autorizadas no está disponible.");
            return;
        }

        var comboIds = _customerCreditService.GetComboProductIds();
        var formVm = new CreditSaleFormViewModel(
            _customerCreditService,
            _catalogService,
            _inventoryService,
            CurrencyCode,
            comboIds,
            isOwner: IsOwner);

        if (!_dialogService.ShowCreditSaleForm(formVm) || formVm.CreatedAccount == null)
        {
            // Refresh governance data in case the user registered a customer or sent a request inside the modal.
            LoadGovernanceData();
            return;
        }

        var created = formVm.CreatedAccount;
        SelectedSectionIndex = 0;
        LoadData();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == created.Id) ?? SelectedAccount;
        CreditsChanged?.Invoke();
        SetSuccessStatus($"Venta a crédito {created.FolioCode} registrada para {created.CustomerName} ({created.InstallmentPlanLabel}).");
    }

    /// <summary>Opens the standalone modal window to register a new customer without automatically granting credit.</summary>
    [RelayCommand]
    public void OpenCustomerRegistrationWindow()
    {
        ClearStatus();
        if (_customerCreditService == null)
            return;

        var formVm = new CustomerFormViewModel(_customerCreditService);
        if (!_dialogService.ShowCustomerForm(formVm) || formVm.CreatedCustomer == null)
            return;

        var created = formVm.CreatedCustomer;
        CustomerSearchText = string.Empty;
        SelectedCustomerStatusFilter = "All";
        LoadGovernanceData(selectCustomerId: created.CustomerId);
        SetSuccessStatus($"Cliente {created.FullName} ({created.CanonicalDocument}) registrado sin línea de crédito activa.");
    }

    /// <summary>Selects the active credit-status filter pill for the Clientes y líneas table.</summary>
    [RelayCommand]
    public void SelectCustomerStatusFilter(string? filterKey)
    {
        if (string.IsNullOrWhiteSpace(filterKey))
            return;

        SelectedCustomerStatusFilter = filterKey.Trim();
        ApplyCustomerFilters();
    }

    /// <summary>Clears customer search text and resets the credit-status filter to Todos.</summary>
    [RelayCommand]
    public void ClearCustomerFilters()
    {
        CustomerSearchText = string.Empty;
        SelectedCustomerStatusFilter = "All";
        ApplyCustomerFilters();
    }

    /// <summary>Selects the active status filter pill for the Solicitudes de crédito table.</summary>
    [RelayCommand]
    public void SelectRequestStatusFilter(string? filterKey)
    {
        if (string.IsNullOrWhiteSpace(filterKey))
            return;

        SelectedRequestStatusFilter = filterKey.Trim();
        ApplyRequestFilters();
    }

    /// <summary>Clears request search text and switches to Todos so all requests can be inspected.</summary>
    [RelayCommand]
    public void ClearRequestFilters()
    {
        RequestSearchText = string.Empty;
        SelectedRequestStatusFilter = "All";
        ApplyRequestFilters();
    }

    /// <summary>Toggles visibility of the inline customer registration panel inside Clientes y líneas.</summary>
    [RelayCommand]
    public void ToggleNewCustomerPanel()
    {
        ClearStatus();
        IsNewCustomerPanelOpen = !IsNewCustomerPanelOpen;
    }

    /// <summary>Registers a new customer with CC or PPT (available to both employees and owner).</summary>
    [RelayCommand]
    public void RegisterCustomer()
    {
        ClearStatus();
        if (_customerCreditService == null)
            return;

        if (string.IsNullOrWhiteSpace(NewCustomerFullName))
        {
            SetErrorStatus("Ingrese el nombre completo del cliente.");
            return;
        }

        if (!CustomerDocumentId.TryCreate(SelectedNewCustomerDocType, NewCustomerDocNumber, out var parsed, out var docError))
        {
            SetErrorStatus(docError);
            return;
        }

        try
        {
            var created = _customerCreditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
                NewCustomerFullName,
                parsed.Type,
                parsed.Number,
                NewCustomerPhone));

            NewCustomerFullName = string.Empty;
            NewCustomerDocNumber = string.Empty;
            NewCustomerPhone = string.Empty;
            IsNewCustomerPanelOpen = false;
            LoadGovernanceData(selectCustomerId: created.CustomerId);
            SetSuccessStatus($"Cliente {created.FullName} ({created.CanonicalDocument}) guardado correctamente.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Submits a pending credit authorization or limit-increase request for the selected customer.</summary>
    [RelayCommand]
    public void SubmitCustomerRequest()
    {
        ClearStatus();
        if (_customerCreditService == null || SelectedCustomerProfile == null)
            return;

        if (!MonetaryInputParser.TryParsePositive(CustomerRequestLimitText, CurrencyCode, out var requestedLimit))
        {
            SetErrorStatus("Ingrese un cupo solicitado numérico mayor a cero.");
            return;
        }

        try
        {
            var req = _customerCreditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(
                SelectedCustomerProfile.CustomerId,
                requestedLimit,
                CustomerRequestJustification));

            CustomerRequestLimitText = string.Empty;
            CustomerRequestJustification = string.Empty;
            LoadGovernanceData(selectCustomerId: SelectedCustomerProfile.CustomerId);
            SetSuccessStatus($"Solicitud {req.FolioCode} enviada al propietario por {req.RequestedLimitFormatted}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Owner-only: authorizes a new credit line, schedules a next-day increase, or immediately reduces a limit.</summary>
    [RelayCommand]
    public void OwnerSetLimit()
    {
        ClearStatus();
        if (_customerCreditService == null || SelectedCustomerProfile == null)
            return;

        if (!MonetaryInputParser.TryParseNonNegative(OwnerLimitAmountText, CurrencyCode, out var newLimit))
        {
            SetErrorStatus("Ingrese un cupo numérico válido (mayor o igual a cero).");
            return;
        }

        try
        {
            var updated = _customerCreditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(
                SelectedCustomerProfile.CustomerId,
                newLimit,
                OwnerLimitNotes));

            OwnerLimitAmountText = string.Empty;
            OwnerLimitNotes = string.Empty;
            LoadGovernanceData(selectCustomerId: updated.CustomerId);

            if (updated.HasScheduledIncrease)
                SetSuccessStatus($"Aumento programado para {updated.FullName}: {updated.ScheduledIncreaseSummary}.");
            else
                SetSuccessStatus($"Cupo de {updated.FullName} actualizado a {updated.ApprovedLimitFormatted}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Owner-only: immediately suspends the selected customer's active credit line.</summary>
    [RelayCommand]
    public void OwnerSuspendLine()
    {
        ClearStatus();
        if (_customerCreditService == null || SelectedCustomerProfile == null)
            return;

        if (string.IsNullOrWhiteSpace(OwnerSuspensionReason))
        {
            SetErrorStatus("Indique el motivo de la suspensión.");
            return;
        }

        try
        {
            var updated = _customerCreditService.SuspendCreditLine(new SuspendCreditLineCommand(
                SelectedCustomerProfile.CustomerId,
                OwnerSuspensionReason));

            OwnerSuspensionReason = string.Empty;
            LoadGovernanceData(selectCustomerId: updated.CustomerId);
            SetSuccessStatus($"Línea de crédito de {updated.FullName} suspendida de inmediato.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Owner-only: reactivates the selected customer's suspended credit line.</summary>
    [RelayCommand]
    public void OwnerReactivateLine()
    {
        ClearStatus();
        if (_customerCreditService == null || SelectedCustomerProfile == null)
            return;

        try
        {
            var updated = _customerCreditService.ReactivateCreditLine(new ReactivateCreditLineCommand(
                SelectedCustomerProfile.CustomerId,
                OwnerLimitNotes));

            OwnerLimitNotes = string.Empty;
            LoadGovernanceData(selectCustomerId: updated.CustomerId);
            SetSuccessStatus($"Línea de crédito de {updated.FullName} reactivada.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Owner-only: approves the selected pending credit authorization or limit-increase request.</summary>
    [RelayCommand]
    public void OwnerApproveRequest()
    {
        ClearStatus();
        if (_customerCreditService == null || SelectedAuthorizationRequest == null)
            return;

        if (!MonetaryInputParser.TryParsePositive(OwnerApprovalLimitText, CurrencyCode, out var approvedLimit))
        {
            SetErrorStatus("Ingrese un cupo aprobado mayor a cero.");
            return;
        }

        var req = SelectedAuthorizationRequest;
        var formattedApproved = CurrencyFormatter.Format(approvedLimit, req.CurrencyCode);
        var confirmLines = new List<string>
        {
            $"Cliente: {req.CustomerName} ({req.CanonicalDocument})",
            $"Tipo: {req.RequestKindLabel}"
        };
        if (ShowApprovalCurrentLimit)
            confirmLines.Add($"Cupo vigente: {ApprovalPreviewCurrentLimitFormatted}");
        confirmLines.Add($"Nuevo cupo autorizado: {formattedApproved}");
        confirmLines.Add($"Entrada en vigor: {ApprovalPreviewEffectiveDateLabel}");

        if (!_dialogService.Confirm(string.Join("\n", confirmLines), "Confirmar aprobación de crédito"))
            return;

        try
        {
            var reqFolio = req.FolioCode;
            var updated = _customerCreditService.ApproveRequest(new ApproveCreditRequestCommand(
                req.Id,
                approvedLimit,
                OwnerReviewNotes));

            OwnerApprovalLimitText = string.Empty;
            OwnerReviewNotes = string.Empty;
            LoadGovernanceData(selectCustomerId: updated.CustomerId);
            CreditsChanged?.Invoke();

            if (updated.HasScheduledIncrease)
                SetSuccessStatus($"Solicitud {reqFolio} aprobada. {updated.ScheduledIncreaseSummary}.");
            else
                SetSuccessStatus($"Solicitud {reqFolio} aprobada. Cupo activo de {updated.FullName}: {updated.ApprovedLimitFormatted}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Owner-only: rejects the selected pending credit authorization or limit-increase request.</summary>
    [RelayCommand]
    public void OwnerRejectRequest()
    {
        ClearStatus();
        if (_customerCreditService == null || SelectedAuthorizationRequest == null)
            return;

        if (string.IsNullOrWhiteSpace(OwnerReviewNotes))
        {
            SetErrorStatus("Indique el motivo del rechazo antes de rechazar la solicitud.");
            return;
        }

        try
        {
            var rejected = _customerCreditService.RejectRequest(new RejectCreditRequestCommand(
                SelectedAuthorizationRequest.Id,
                OwnerReviewNotes));

            OwnerApprovalLimitText = string.Empty;
            OwnerReviewNotes = string.Empty;
            LoadGovernanceData(selectCustomerId: rejected.CustomerId);
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Solicitud {rejected.FolioCode} rechazada.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    partial void OnCustomerSearchTextChanged(string value)
    {
        if (_hasLoadedSessionData)
            ApplyCustomerFilters();
    }

    partial void OnRequestSearchTextChanged(string value)
    {
        if (_hasLoadedSessionData)
            ApplyRequestFilters();
    }

    partial void OnShowAllRequestsChanged(bool value)
    {
        SelectedRequestStatusFilter = value ? "All" : "Pending";
        if (_hasLoadedSessionData)
            ApplyRequestFilters();
    }

    partial void OnSelectedAuthorizationRequestChanged(CreditAuthorizationRequestDto? value)
    {
        OwnerApprovalLimitText = value != null
            ? MonetaryInputParser.FormatEditableAmount(value.RequestedLimit, CurrencyCode)
            : string.Empty;
        OwnerReviewNotes = string.Empty;
    }

    partial void OnSelectedCustomerProfileChanged(CustomerCreditProfileDto? value)
    {
        OwnerLimitAmountText = value != null && value.ApprovedLimit > 0m
            ? MonetaryInputParser.FormatEditableAmount(value.ApprovedLimit, CurrencyCode)
            : string.Empty;
        OwnerLimitNotes = string.Empty;
        OwnerSuspensionReason = string.Empty;
    }

    private void LoadGovernanceData(int? selectCustomerId = null)
    {
        IsOwner = RolePermissions.IsOwnerAuthorized(_authService);
        OnPropertyChanged(nameof(CurrentActorRoleDisplayLabel));
        if (_customerCreditService == null || !IsSessionAuthorized())
        {
            ClearGovernanceCollections();
            return;
        }

        LoadCustomerProfiles(selectCustomerId);
        LoadAuthorizationRequests();
    }

    private void LoadCustomerProfiles(int? selectCustomerId = null)
    {
        if (_customerCreditService == null)
            return;

        var profiles = _customerCreditService.GetAllCustomerProfiles(search: null);
        _allCustomerProfiles.Clear();
        _allCustomerProfiles.AddRange(profiles);

        ApplyCustomerFilters(selectCustomerId);
    }

    private void ApplyCustomerFilters(int? selectCustomerId = null)
    {
        var selectedId = selectCustomerId ?? SelectedCustomerProfile?.CustomerId;
        var query = CustomerSearchText?.Trim() ?? string.Empty;

        IEnumerable<CustomerCreditProfileDto> filtered = _allCustomerProfiles;

        filtered = SelectedCustomerStatusFilter switch
        {
            "NotAuthorized" => filtered.Where(p => p.LineStatus == CreditLineStatus.NotAuthorized && !p.HasPendingRequest),
            "Pending" => filtered.Where(p => p.HasPendingRequest),
            "Authorized" => filtered.Where(p => p.LineStatus == CreditLineStatus.Active && !p.IsDelinquent),
            "Delinquent" => filtered.Where(p => p.IsDelinquent),
            "Suspended" => filtered.Where(p => p.LineStatus == CreditLineStatus.Suspended),
            "Rejected" => filtered.Where(p => p.LineStatus == CreditLineStatus.Rejected && !p.HasPendingRequest),
            _ => filtered
        };

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(p =>
                p.FullName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.CanonicalDocument.Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.DocumentNumber.Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.Phone.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        CustomerProfiles.Clear();
        foreach (var profile in filtered)
            CustomerProfiles.Add(profile);

        SelectedCustomerProfile = selectedId.HasValue
            ? CustomerProfiles.FirstOrDefault(p => p.CustomerId == selectedId.Value) ?? CustomerProfiles.FirstOrDefault()
            : CustomerProfiles.FirstOrDefault();

        OnPropertyChanged(nameof(HasNoCustomerProfiles));
        OnPropertyChanged(nameof(EmptyCustomersTitle));
        OnPropertyChanged(nameof(EmptyCustomersSubtitle));
    }

    private void LoadAuthorizationRequests()
    {
        if (_customerCreditService == null)
            return;

        var all = _customerCreditService.GetAuthorizationRequests(status: null);
        _allAuthorizationRequests.Clear();
        _allAuthorizationRequests.AddRange(all);
        PendingRequestsCount = _allAuthorizationRequests.Count(r => r.Status == CreditRequestStatus.Pending);

        ApplyRequestFilters();
    }

    private void ApplyRequestFilters()
    {
        var selectedReqId = SelectedAuthorizationRequest?.Id;
        var query = RequestSearchText?.Trim() ?? string.Empty;

        IEnumerable<CreditAuthorizationRequestDto> filtered = _allAuthorizationRequests;
        filtered = SelectedRequestStatusFilter switch
        {
            "Pending" => filtered.Where(r => r.Status == CreditRequestStatus.Pending),
            "Approved" => filtered.Where(r => r.Status == CreditRequestStatus.Approved),
            "Rejected" => filtered.Where(r => r.Status == CreditRequestStatus.Rejected),
            _ => filtered
        };

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(r =>
                r.FolioCode.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.CustomerName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.CanonicalDocument.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.RequestedByName.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        AuthorizationRequests.Clear();
        foreach (var req in filtered)
            AuthorizationRequests.Add(req);

        SelectedAuthorizationRequest = selectedReqId.HasValue
            ? AuthorizationRequests.FirstOrDefault(r => r.Id == selectedReqId.Value) ?? AuthorizationRequests.FirstOrDefault()
            : AuthorizationRequests.FirstOrDefault();

        OnPropertyChanged(nameof(HasNoAuthorizationRequests));
        OnPropertyChanged(nameof(EmptyRequestsTitle));
        OnPropertyChanged(nameof(EmptyRequestsSubtitle));
        OnPropertyChanged(nameof(SelectedRequestCustomerProfile));
        OnPropertyChanged(nameof(HasSelectedRequestCustomerProfile));
        OnPropertyChanged(nameof(ResolvedEffectiveDateSummary));
        OnPropertyChanged(nameof(HasResolvedEffectiveDateSummary));
    }

    private void ClearGovernanceCollections()
    {
        _allCustomerProfiles.Clear();
        _allAuthorizationRequests.Clear();
        CustomerProfiles.Clear();
        AuthorizationRequests.Clear();
        SelectedCustomerProfile = null;
        SelectedAuthorizationRequest = null;
        PendingRequestsCount = 0;
        OnPropertyChanged(nameof(HasNoCustomerProfiles));
        OnPropertyChanged(nameof(HasNoAuthorizationRequests));
        OnPropertyChanged(nameof(EmptyCustomersTitle));
        OnPropertyChanged(nameof(EmptyCustomersSubtitle));
        OnPropertyChanged(nameof(EmptyRequestsTitle));
        OnPropertyChanged(nameof(EmptyRequestsSubtitle));
    }

    private void ResetGovernanceState()
    {
        SelectedSectionIndex = 0;
        IsOwner = false;
        CustomerSearchText = string.Empty;
        SelectedCustomerStatusFilter = "All";
        RequestSearchText = string.Empty;
        SelectedRequestStatusFilter = "Pending";
        IsNewCustomerPanelOpen = false;
        NewCustomerFullName = string.Empty;
        SelectedNewCustomerDocType = CustomerDocumentType.Cc;
        NewCustomerDocNumber = string.Empty;
        NewCustomerPhone = string.Empty;
        CustomerRequestLimitText = string.Empty;
        CustomerRequestJustification = string.Empty;
        OwnerLimitAmountText = string.Empty;
        OwnerLimitNotes = string.Empty;
        OwnerSuspensionReason = string.Empty;
        ShowAllRequests = false;
        OwnerApprovalLimitText = string.Empty;
        OwnerReviewNotes = string.Empty;
        ClearGovernanceCollections();
    }
}
