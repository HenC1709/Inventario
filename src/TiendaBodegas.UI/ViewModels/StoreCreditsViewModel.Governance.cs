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
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAccountsSection))]
    [NotifyPropertyChangedFor(nameof(ShowCustomersSection))]
    [NotifyPropertyChangedFor(nameof(ShowRequestsSection))]
    private int _selectedSectionIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotOwner))]
    [NotifyPropertyChangedFor(nameof(CanOwnerApproveSelectedRequest))]
    [NotifyPropertyChangedFor(nameof(CanOwnerSuspendSelectedCustomer))]
    [NotifyPropertyChangedFor(nameof(CanOwnerReactivateSelectedCustomer))]
    private bool _isOwner;

    [ObservableProperty]
    private string _customerSearchText = string.Empty;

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
    private int _pendingRequestsCount;

    [ObservableProperty]
    private bool _showAllRequests;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAuthorizationRequest))]
    [NotifyPropertyChangedFor(nameof(HasNoSelectedAuthorizationRequest))]
    [NotifyPropertyChangedFor(nameof(CanOwnerApproveSelectedRequest))]
    private CreditAuthorizationRequestDto? _selectedAuthorizationRequest;

    [ObservableProperty]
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

    public bool HasNoCustomerProfiles => CustomerProfiles.Count == 0;
    public bool HasSelectedCustomerProfile => SelectedCustomerProfile != null;
    public bool HasNoSelectedCustomerProfile => SelectedCustomerProfile == null;
    public bool HasNoAuthorizationRequests => AuthorizationRequests.Count == 0;
    public bool HasSelectedAuthorizationRequest => SelectedAuthorizationRequest != null;
    public bool HasNoSelectedAuthorizationRequest => SelectedAuthorizationRequest == null;

    public bool CanSubmitCustomerRequest => SelectedCustomerProfile != null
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
            comboIds);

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

        try
        {
            var reqFolio = SelectedAuthorizationRequest.FolioCode;
            var updated = _customerCreditService.ApproveRequest(new ApproveCreditRequestCommand(
                SelectedAuthorizationRequest.Id,
                approvedLimit,
                OwnerReviewNotes));

            OwnerApprovalLimitText = string.Empty;
            OwnerReviewNotes = string.Empty;
            LoadGovernanceData(selectCustomerId: updated.CustomerId);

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
            LoadGovernanceData();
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
            LoadCustomerProfiles();
    }

    partial void OnShowAllRequestsChanged(bool value)
    {
        if (_hasLoadedSessionData)
            LoadAuthorizationRequests();
    }

    partial void OnSelectedAuthorizationRequestChanged(CreditAuthorizationRequestDto? value)
    {
        OwnerApprovalLimitText = value != null
            ? value.RequestedLimit.ToString("0.##", CultureInfo.InvariantCulture)
            : string.Empty;
        OwnerReviewNotes = string.Empty;
    }

    partial void OnSelectedCustomerProfileChanged(CustomerCreditProfileDto? value)
    {
        OwnerLimitAmountText = value != null && value.ApprovedLimit > 0m
            ? value.ApprovedLimit.ToString("0.##", CultureInfo.InvariantCulture)
            : string.Empty;
        OwnerLimitNotes = string.Empty;
        OwnerSuspensionReason = string.Empty;
    }

    private void LoadGovernanceData(int? selectCustomerId = null)
    {
        IsOwner = RolePermissions.IsOwnerAuthorized(_authService);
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

        var selectedId = selectCustomerId ?? SelectedCustomerProfile?.CustomerId;
        var profiles = _customerCreditService.GetAllCustomerProfiles(CustomerSearchText);
        CustomerProfiles.Clear();
        foreach (var profile in profiles)
            CustomerProfiles.Add(profile);

        SelectedCustomerProfile = selectedId.HasValue
            ? CustomerProfiles.FirstOrDefault(p => p.CustomerId == selectedId.Value) ?? CustomerProfiles.FirstOrDefault()
            : CustomerProfiles.FirstOrDefault();

        OnPropertyChanged(nameof(HasNoCustomerProfiles));
    }

    private void LoadAuthorizationRequests()
    {
        if (_customerCreditService == null)
            return;

        var selectedReqId = SelectedAuthorizationRequest?.Id;
        var pending = _customerCreditService.GetAuthorizationRequests(CreditRequestStatus.Pending);
        PendingRequestsCount = pending.Count;

        var items = ShowAllRequests
            ? _customerCreditService.GetAuthorizationRequests(status: null)
            : pending;

        AuthorizationRequests.Clear();
        foreach (var req in items)
            AuthorizationRequests.Add(req);

        SelectedAuthorizationRequest = selectedReqId.HasValue
            ? AuthorizationRequests.FirstOrDefault(r => r.Id == selectedReqId.Value) ?? AuthorizationRequests.FirstOrDefault()
            : AuthorizationRequests.FirstOrDefault();

        OnPropertyChanged(nameof(HasNoAuthorizationRequests));
    }

    private void ClearGovernanceCollections()
    {
        CustomerProfiles.Clear();
        AuthorizationRequests.Clear();
        SelectedCustomerProfile = null;
        SelectedAuthorizationRequest = null;
        PendingRequestsCount = 0;
        OnPropertyChanged(nameof(HasNoCustomerProfiles));
        OnPropertyChanged(nameof(HasNoAuthorizationRequests));
    }

    private void ResetGovernanceState()
    {
        SelectedSectionIndex = 0;
        IsOwner = false;
        CustomerSearchText = string.Empty;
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
