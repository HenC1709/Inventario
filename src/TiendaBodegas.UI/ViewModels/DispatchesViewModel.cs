using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Filter option pairing an optional <see cref="DispatchStatus"/> (or combined Stopped/Returned bucket) with its Spanish label.
/// </summary>
public sealed record DispatchStatusFilterOption(
    DispatchStatus? Status,
    string Label,
    bool StoppedOrReturnedOnly = false);

/// <summary>
/// Filter option pairing an optional <see cref="DispatchPaymentMethod"/> with its Spanish label.
/// </summary>
public sealed record DispatchPaymentFilterOption(DispatchPaymentMethod? Method, string Label);

/// <summary>
/// ViewModel for the dedicated Envíos tab supporting shipment creation, owner verification/approval,
/// gated 80 mm ticket printing, halts (fake payment proof), and customer returns with automatic stock restoration.
/// </summary>
public partial class DispatchesViewModel : ObservableObject
{
    private readonly IDispatchService _dispatchService;
    private readonly IInventoryService _inventoryService;
    private readonly IDialogService _dialogService;
    private readonly IPrinterService? _printerService;
    private readonly ISettingsService? _settingsService;
    private readonly IAuthService? _authService;
    private readonly IQrCodeService? _qrCodeService;
    private readonly IQrScannerService? _qrScannerService;
    private readonly IQrImageReader? _qrImageReader;
    private readonly List<DispatchOrderDto> _allDispatches = new();
    private bool _isUpdatingFilters;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPendingFilterActive))]
    [NotifyPropertyChangedFor(nameof(IsApprovedFilterActive))]
    [NotifyPropertyChangedFor(nameof(IsDispatchedFilterActive))]
    [NotifyPropertyChangedFor(nameof(IsStoppedOrReturnedFilterActive))]
    private DispatchStatusFilterOption? _selectedStatusFilter;

    [ObservableProperty]
    private DispatchPaymentFilterOption? _selectedPaymentFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedDispatch))]
    [NotifyPropertyChangedFor(nameof(HasNoSelectedDispatch))]
    [NotifyPropertyChangedFor(nameof(CanApproveSelected))]
    [NotifyPropertyChangedFor(nameof(CanPrintSelected))]
    [NotifyPropertyChangedFor(nameof(CanMarkDispatchedSelected))]
    [NotifyPropertyChangedFor(nameof(CanStopSelected))]
    [NotifyPropertyChangedFor(nameof(CanReturnSelected))]
    [NotifyPropertyChangedFor(nameof(CanCollectSelected))]
    [NotifyPropertyChangedFor(nameof(CanRefundSelected))]
    [NotifyPropertyChangedFor(nameof(ShowReturnAction))]
    [NotifyPropertyChangedFor(nameof(CanTakeRectificationAction))]
    [NotifyPropertyChangedFor(nameof(ShowPrepaidVerificationNotes))]
    [NotifyPropertyChangedFor(nameof(ShowCodIncidentReasonBox))]
    [NotifyPropertyChangedFor(nameof(CanOpenSelectedProof))]
    [NotifyPropertyChangedFor(nameof(CanShowSelectedQr))]
    [NotifyPropertyChangedFor(nameof(SelectedSubtotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedShippingFeeFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedTotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedFinalTotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedCollectableNetFormatted))]
    private DispatchOrderDto? _selectedDispatch;

    [ObservableProperty]
    private string _reviewReasonText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCodIncidentReasonBox))]
    private bool _isCodIncidentReasonVisible;

    [ObservableProperty]
    private int _pendingCount;

    [ObservableProperty]
    private int _approvedCount;

    [ObservableProperty]
    private int _dispatchedCount;

    [ObservableProperty]
    private int _stoppedOrReturnedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilteredSummaryText))]
    private int _totalDispatchesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSubtotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedShippingFeeFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedTotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedFinalTotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedCollectableNetFormatted))]
    private string _currencyCode = "USD";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApproveSelected))]
    [NotifyPropertyChangedFor(nameof(CanPrintSelected))]
    [NotifyPropertyChangedFor(nameof(CanMarkDispatchedSelected))]
    [NotifyPropertyChangedFor(nameof(CanStopSelected))]
    [NotifyPropertyChangedFor(nameof(CanReturnSelected))]
    [NotifyPropertyChangedFor(nameof(IsEmployeeReadOnlyMode))]
    private bool _canManageDispatches = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCollectSelected))]
    private bool _canCollectDispatches = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefundSelected))]
    private bool _canRefundDispatches = true;

    /// <summary>Raised whenever dispatch creation, approval, halt, or return changes counts or stock.</summary>
    public event Action? DispatchesChanged;

    /// <summary>Gets the filtered collection of shipment orders displayed in the grid.</summary>
    public ObservableCollection<DispatchOrderDto> Dispatches { get; } = new();

    /// <summary>Gets selectable lifecycle status filter options.</summary>
    public IReadOnlyList<DispatchStatusFilterOption> StatusFilters { get; } = new[]
    {
        new DispatchStatusFilterOption(null, "Estado: Todos"),
        new DispatchStatusFilterOption(DispatchStatus.PendingReview, "Pendiente revisión"),
        new DispatchStatusFilterOption(DispatchStatus.Approved, "Aceptado"),
        new DispatchStatusFilterOption(DispatchStatus.Dispatched, "Enviado"),
        new DispatchStatusFilterOption(DispatchStatus.Stopped, "Detenido"),
        new DispatchStatusFilterOption(DispatchStatus.Returned, "Devuelto"),
        new DispatchStatusFilterOption(null, "Detenidos / Devueltos", StoppedOrReturnedOnly: true)
    };

    /// <summary>Gets selectable payment modality filter options.</summary>
    public IReadOnlyList<DispatchPaymentFilterOption> PaymentFilters { get; } = new[]
    {
        new DispatchPaymentFilterOption(null, "Pago: Todos"),
        new DispatchPaymentFilterOption(DispatchPaymentMethod.CashOnDelivery, "Contra entrega"),
        new DispatchPaymentFilterOption(DispatchPaymentMethod.Prepaid, "Pago previo")
    };

    /// <summary>Gets whether the current filter returned zero dispatches.</summary>
    public bool HasNoDispatches => Dispatches.Count == 0;

    /// <summary>Gets whether the Pending Review KPI filter tab is currently active.</summary>
    public bool IsPendingFilterActive => SelectedStatusFilter?.Status == DispatchStatus.PendingReview;

    /// <summary>Gets whether the Approved KPI filter tab is currently active.</summary>
    public bool IsApprovedFilterActive => SelectedStatusFilter?.Status == DispatchStatus.Approved;

    /// <summary>Gets whether the Dispatched KPI filter tab is currently active.</summary>
    public bool IsDispatchedFilterActive => SelectedStatusFilter?.Status == DispatchStatus.Dispatched;

    /// <summary>Gets whether the Stopped/Returned KPI filter tab is currently active.</summary>
    public bool IsStoppedOrReturnedFilterActive => SelectedStatusFilter?.StoppedOrReturnedOnly == true
        || SelectedStatusFilter?.Status is DispatchStatus.Stopped or DispatchStatus.Returned;

    /// <summary>Gets a compact footer label showing visible vs. total dispatches.</summary>
    public string FilteredSummaryText => $"Mostrando {Dispatches.Count} de {TotalDispatchesCount} envíos";

    /// <summary>Gets whether an order is currently selected for rectification details.</summary>
    public bool HasSelectedDispatch => SelectedDispatch != null;

    /// <summary>Gets whether no order is currently selected in the inspection panel.</summary>
    public bool HasNoSelectedDispatch => SelectedDispatch == null;

    /// <summary>Gets whether the current user is an employee who can create pending dispatches but not approve them.</summary>
    public bool IsEmployeeReadOnlyMode => !CanManageDispatches;

    /// <summary>Gets whether the selected dispatch can be approved by the current user.</summary>
    public bool CanApproveSelected => CanManageDispatches && SelectedDispatch is { IsPending: true };

    /// <summary>Gets whether the 80 mm shipping ticket can be printed (only when Approved or Dispatched).</summary>
    public bool CanPrintSelected => CanManageDispatches && _printerService != null && SelectedDispatch is { CanPrintTicket: true };

    /// <summary>Gets whether the selected approved dispatch can be marked as sent out.</summary>
    public bool CanMarkDispatchedSelected => CanManageDispatches && SelectedDispatch is { IsApproved: true };

    /// <summary>Gets whether the selected dispatch can be stopped (reintegrating stock).</summary>
    public bool CanStopSelected => CanManageDispatches && SelectedDispatch is { CanStop: true };

    /// <summary>Gets whether a customer return can be registered on the selected dispatch.</summary>
    public bool CanReturnSelected => CanManageDispatches && SelectedDispatch is { CanReturn: true };

    /// <summary>Gets whether the authenticated user can confirm monetary collection on the selected dispatch.</summary>
    public bool CanCollectSelected => CanCollectDispatches && SelectedDispatch is { CanRegisterCollection: true };

    /// <summary>Gets whether the authenticated administrator can confirm an effective monetary refund on the selected dispatch.</summary>
    public bool CanRefundSelected => CanRefundDispatches && SelectedDispatch is { CanRegisterRefund: true };

    /// <summary>Gets whether the secondary danger button should display customer return (once dispatched).</summary>
    public bool ShowReturnAction => CanReturnSelected && !CanStopSelected;

    /// <summary>Gets whether rectification controls should be visible for an active order.</summary>
    public bool CanTakeRectificationAction => CanManageDispatches && SelectedDispatch is { IsClosed: false };

    /// <summary>Gets whether the transfer-receipt verification notes field should be shown (Prepaid orders only).</summary>
    public bool ShowPrepaidVerificationNotes => CanTakeRectificationAction && SelectedDispatch is { IsPrepaid: true };

    /// <summary>Gets whether the inline incident reason input is visible when stopping or returning a COD order.</summary>
    public bool ShowCodIncidentReasonBox => CanTakeRectificationAction && SelectedDispatch is { IsCashOnDelivery: true } && IsCodIncidentReasonVisible;

    /// <summary>Gets whether the selected dispatch includes an attached payment proof file.</summary>
    public bool CanOpenSelectedProof => SelectedDispatch is { HasProofFile: true };

    /// <summary>Gets whether the confirmation QR modal can be opened for the selected dispatch.</summary>
    public bool CanShowSelectedQr => _qrCodeService != null && SelectedDispatch != null;

    /// <summary>Gets whether QR reading and ticket verification is configured.</summary>
    public bool HasQrScannerService => _qrScannerService != null;

    /// <summary>Gets the formatted product subtotal of the selected dispatch.</summary>
    public string SelectedSubtotalFormatted => SelectedDispatch == null
        ? "-"
        : CurrencyFormatter.Format(SelectedDispatch.SubtotalAmount, CurrencyCode);

    /// <summary>Gets the formatted shipping fee of the selected dispatch.</summary>
    public string SelectedShippingFeeFormatted => SelectedDispatch == null
        ? "-"
        : CurrencyFormatter.Format(SelectedDispatch.ShippingFee, CurrencyCode);

    /// <summary>Gets the formatted grand total of the selected dispatch.</summary>
    public string SelectedTotalFormatted => SelectedDispatch == null
        ? "-"
        : CurrencyFormatter.Format(SelectedDispatch.TotalAmount, CurrencyCode);

    /// <summary>Gets the formatted collectable/final total adapting to COD shipping collection mode.</summary>
    public string SelectedFinalTotalFormatted => SelectedDispatch == null
        ? "-"
        : CurrencyFormatter.Format(SelectedDispatch.StoreCollectableAmount, CurrencyCode);

    /// <summary>Gets the formatted effective net amount to confirm or already confirmed for this dispatch.</summary>
    public string SelectedCollectableNetFormatted => SelectedDispatch == null
        ? "-"
        : CurrencyFormatter.Format(SelectedDispatch.CollectedAmount ?? SelectedDispatch.NetAmount, CurrencyCode);

    /// <summary>
    /// Initializes a new instance of <see cref="DispatchesViewModel"/>.
    /// </summary>
    public DispatchesViewModel(
        IDispatchService dispatchService,
        IInventoryService inventoryService,
        IDialogService dialogService,
        IPrinterService? printerService = null,
        ISettingsService? settingsService = null,
        IAuthService? authService = null,
        IQrCodeService? qrCodeService = null,
        IQrScannerService? qrScannerService = null,
        IQrImageReader? qrImageReader = null)
    {
        _dispatchService = dispatchService;
        _inventoryService = inventoryService;
        _dialogService = dialogService;
        _printerService = printerService;
        _settingsService = settingsService;
        _authService = authService;
        _qrCodeService = qrCodeService;
        _qrScannerService = qrScannerService;
        _qrImageReader = qrImageReader;
        _selectedStatusFilter = StatusFilters[0];
        _selectedPaymentFilter = PaymentFilters[0];

        if (_settingsService != null)
        {
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;
            _settingsService.SettingsChanged += s =>
            {
                var changed = !string.Equals(CurrencyCode, s.CurrencyCode, StringComparison.OrdinalIgnoreCase);
                CurrencyCode = s.CurrencyCode;
                if (changed)
                    LoadData();
            };
        }

        LoadData();
    }

    /// <summary>
    /// Reloads dispatch orders, updates KPI counters, refreshes permissions, and preserves selection when possible.
    /// </summary>
    public void LoadData()
    {
        if (_settingsService != null)
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;

        CanManageDispatches = RolePermissions.IsAuthorized(_authService, RolePermissions.CanApproveDispatches);
        CanCollectDispatches = RolePermissions.IsAuthorized(_authService, RolePermissions.CanCollectDispatchPayment);
        CanRefundDispatches = RolePermissions.IsAuthorized(_authService, RolePermissions.CanRefundDispatchPayment);

        var all = _dispatchService.GetDispatches().ToList();
        _allDispatches.Clear();
        _allDispatches.AddRange(all);

        TotalDispatchesCount = _allDispatches.Count;
        PendingCount = _allDispatches.Count(d => d.Status == DispatchStatus.PendingReview);
        ApprovedCount = _allDispatches.Count(d => d.Status == DispatchStatus.Approved);
        DispatchedCount = _allDispatches.Count(d => d.Status == DispatchStatus.Dispatched);
        StoppedOrReturnedCount = _allDispatches.Count(d => d.Status is DispatchStatus.Stopped or DispatchStatus.Returned);

        ApplyFilters();
    }

    private void ApplyFilters()
    {
        IEnumerable<DispatchOrderDto> query = _allDispatches;

        if (SelectedStatusFilter?.StoppedOrReturnedOnly == true)
            query = query.Where(d => d.Status is DispatchStatus.Stopped or DispatchStatus.Returned);
        else if (SelectedStatusFilter?.Status.HasValue == true)
            query = query.Where(d => d.Status == SelectedStatusFilter.Status.Value);

        if (SelectedPaymentFilter?.Method.HasValue == true)
            query = query.Where(d => d.PaymentMethod == SelectedPaymentFilter.Method.Value);

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var term = SearchText.Trim();
            query = query.Where(d =>
                d.RecipientName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.DestinationAddress.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.ProductName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.ProductSku.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.ReferenceCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.OriginChannel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.PaymentPlatform.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.CourierName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.CreatedBy.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.FolioCode.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        var previousId = SelectedDispatch?.Id;
        Dispatches.Clear();
        foreach (var item in query)
        {
            Dispatches.Add(item);
        }

        SelectedDispatch = previousId.HasValue
            ? Dispatches.FirstOrDefault(d => d.Id == previousId.Value) ?? Dispatches.FirstOrDefault()
            : Dispatches.FirstOrDefault();

        OnPropertyChanged(nameof(HasNoDispatches));
        OnPropertyChanged(nameof(FilteredSummaryText));
        NotifyActionAvailability();
    }

    /// <summary>Toggles filtering by pending dispatches awaiting owner review.</summary>
    [RelayCommand]
    public void FilterPending() => ToggleQuickStatusFilter(StatusFilters.First(f => f.Status == DispatchStatus.PendingReview));

    /// <summary>Toggles filtering by approved dispatches ready for ticket printing.</summary>
    [RelayCommand]
    public void FilterApproved() => ToggleQuickStatusFilter(StatusFilters.First(f => f.Status == DispatchStatus.Approved));

    /// <summary>Toggles filtering by already dispatched orders.</summary>
    [RelayCommand]
    public void FilterDispatched() => ToggleQuickStatusFilter(StatusFilters.First(f => f.Status == DispatchStatus.Dispatched));

    /// <summary>Toggles filtering by stopped or returned dispatches.</summary>
    [RelayCommand]
    public void FilterStoppedOrReturned() => ToggleQuickStatusFilter(StatusFilters.First(f => f.StoppedOrReturnedOnly));

    /// <summary>Clears cached dispatches, filters, and review draft state between user sessions.</summary>
    public void ResetSessionState()
    {
        ClearStatus();
        _isUpdatingFilters = true;
        try
        {
            SearchText = string.Empty;
            SelectedStatusFilter = StatusFilters[0];
            SelectedPaymentFilter = PaymentFilters[0];
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        _allDispatches.Clear();
        Dispatches.Clear();
        SelectedDispatch = null;
        ReviewReasonText = string.Empty;
        CanRefundDispatches = false;
    }

    /// <summary>Clears filters and displays all dispatch orders.</summary>
    [RelayCommand]
    public void ResetFilters()
    {
        ClearStatus();
        _isUpdatingFilters = true;
        try
        {
            SearchText = string.Empty;
            SelectedStatusFilter = StatusFilters[0];
            SelectedPaymentFilter = PaymentFilters[0];
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    /// <summary>
    /// Opens the dispatch creation modal allowing selection of any product with available stock.
    /// </summary>
    [RelayCommand]
    public void CreateDispatch()
    {
        ClearStatus();
        var availableProducts = _inventoryService.GetProductStockSummary()
            .Where(p => p.TotalStock > 0)
            .ToList();

        if (availableProducts.Count == 0)
        {
            SetErrorStatus("No hay productos con stock disponible para crear un envío.");
            return;
        }

        var formViewModel = new DispatchTicketFormViewModel(
            _dispatchService,
            availableProducts[0],
            _settingsService,
            CurrencyCode,
            availableProducts,
            _dialogService);

        if (_dialogService.ShowDispatchTicketForm(formViewModel) && formViewModel.CreatedOrder != null)
        {
            LoadData();
            SelectedDispatch = Dispatches.FirstOrDefault(d => d.Id == formViewModel.CreatedOrder.Id) ?? SelectedDispatch;
            DispatchesChanged?.Invoke();
            SetSuccessStatus($"Envío {formViewModel.CreatedOrder.FolioCode} creado en Pendiente de revisión (stock reservado).");
        }
    }

    /// <summary>Clears the currently selected dispatch in the side inspection panel.</summary>
    [RelayCommand]
    public void ClearSelection() => SelectedDispatch = null;

    /// <summary>Opens the attached transfer proof image in the internal viewer or PDF in the system viewer.</summary>
    [RelayCommand]
    public void OpenSelectedProof()
    {
        if (SelectedDispatch == null || !SelectedDispatch.HasProofFile)
            return;

        ClearStatus();
        if (!ProofFileValidator.TryValidateSafeLocalViewerFile(SelectedDispatch.ProofFilePath, out var safePath, out var error))
        {
            SetErrorStatus(error);
            return;
        }

        try
        {
            _dialogService.OpenLocalFile(safePath);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Opens the confirmation QR modal for the selected dispatch with its 6-character verification code.</summary>
    [RelayCommand]
    public void ShowSelectedQr()
    {
        if (SelectedDispatch == null || _qrCodeService == null)
            return;

        ClearStatus();
        var artifact = _qrCodeService.CreateDispatchConfirmationQr(SelectedDispatch);
        var vm = new QrCodePreviewViewModel(
            _qrCodeService,
            _dialogService,
            artifact,
            _printerService,
            _settingsService,
            $"QR de confirmación {SelectedDispatch.FolioCode}");
        _dialogService.ShowQrCodePreview(vm);
    }

    /// <summary>Opens the QR scanner modal to verify a dispatch ticket QR or 6-character confirmation code.</summary>
    [RelayCommand]
    public void OpenQrScanner()
    {
        ClearStatus();
        if (_qrScannerService == null)
        {
            SetErrorStatus("El servicio de lectura de QR no está disponible.");
            return;
        }

        var vm = new QrScannerViewModel(
            _qrScannerService,
            _dialogService,
            _qrImageReader,
            _dispatchService,
            _authService,
            allowLocateProduct: false,
            allowLocateDispatch: true,
            windowTitle: "Verificar QR de envío");
        _dialogService.ShowQrScanner(vm);

        if (vm.DidModifyDispatches)
        {
            LoadData();
            DispatchesChanged?.Invoke();
        }

        if (vm.LocatedDispatchId is int dispatchId)
        {
            _isUpdatingFilters = true;
            try
            {
                SearchText = string.Empty;
                SelectedStatusFilter = StatusFilters[0];
                SelectedPaymentFilter = PaymentFilters[0];
            }
            finally
            {
                _isUpdatingFilters = false;
            }

            LoadData();
            var matched = Dispatches.FirstOrDefault(d => d.Id == dispatchId);
            if (matched != null)
            {
                SelectedDispatch = matched;
                SetSuccessStatus($"Envío {matched.FolioCode} ubicado mediante lectura de código QR.");
            }
        }
    }

    /// <summary>Confirms effective monetary receipt for the selected dispatch under the authenticated employee.</summary>
    [RelayCommand]
    public void CollectSelected()
    {
        if (SelectedDispatch == null || !SelectedDispatch.CanRegisterCollection)
            return;

        ClearStatus();
        var dispatch = SelectedDispatch;
        var referenceLine = dispatch.HasReferenceCode
            ? $"Envío: {dispatch.FolioCode} (Ref: {dispatch.ReferenceCode})"
            : $"Envío: {dispatch.FolioCode}";
        var confirmMessage = string.Join("\n",
            referenceLine,
            $"Importe pendiente: {SelectedCollectableNetFormatted}",
            $"Medio de pago: {dispatch.EffectiveCollectedPaymentMethodLabel}",
            "Se registrará con tu usuario autenticado y la fecha actual.");

        if (!_dialogService.Confirm(confirmMessage, "Confirmar cobro de envío"))
            return;

        try
        {
            var updated = _dispatchService.RegisterDispatchCollection(dispatch.Id);
            LoadData();
            SelectedDispatch = Dispatches.FirstOrDefault(d => d.Id == updated.Id) ?? SelectedDispatch;
            DispatchesChanged?.Invoke();
            SetSuccessStatus($"Cobro de {updated.FolioCode} confirmado ({updated.EffectiveCollectedPaymentMethodLabel}).");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Opens the refund confirmation dialog and records an effective monetary refund for the selected dispatch.</summary>
    [RelayCommand]
    public void RefundSelected()
    {
        if (SelectedDispatch == null || !CanRefundSelected)
            return;

        ClearStatus();
        var dispatch = SelectedDispatch;
        var activeSettings = _settingsService?.GetSettings();
        var allowedMethods = PaymentMethodCatalog.InstallmentMethods
            .Where(m => activeSettings == null || activeSettings.IsPaymentMethodEnabled(m))
            .ToList();
        if (allowedMethods.Count == 0)
            allowedMethods.Add(PaymentMethodType.Cash);

        var refundOptions = allowedMethods
            .Select(m => new PaymentMethodOption(m, PaymentMethodCatalog.GetLabel(m)))
            .ToList();

        var defaultMethod = dispatch.CollectedPaymentMethod.HasValue && allowedMethods.Contains(dispatch.CollectedPaymentMethod.Value)
            ? dispatch.CollectedPaymentMethod.Value
            : allowedMethods[0];

        var reference = dispatch.HasReferenceCode
            ? $"{dispatch.FolioCode} · Ref: {dispatch.ReferenceCode}"
            : dispatch.FolioCode;

        var selectedMethod = _dialogService.ShowDispatchRefundDialog(
            reference,
            SelectedCollectableNetFormatted,
            refundOptions,
            defaultMethod);
        if (!selectedMethod.HasValue)
            return;

        try
        {
            var updated = _dispatchService.RegisterDispatchRefund(dispatch.Id, selectedMethod.Value);
            LoadData();
            SelectedDispatch = Dispatches.FirstOrDefault(d => d.Id == updated.Id) ?? SelectedDispatch;
            DispatchesChanged?.Invoke();
            SetSuccessStatus($"Reembolso de {updated.FolioCode} confirmado ({updated.RefundedPaymentMethodLabel}).");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Approves the selected pending dispatch so its 80 mm shipping ticket can be printed.</summary>
    [RelayCommand]
    public void ApproveSelected()
    {
        if (SelectedDispatch == null)
            return;

        ClearStatus();
        try
        {
            var updated = _dispatchService.ApproveDispatch(SelectedDispatch.Id, ReviewReasonText);
            ReviewReasonText = string.Empty;
            LoadData();
            SelectedDispatch = Dispatches.FirstOrDefault(d => d.Id == updated.Id) ?? SelectedDispatch;
            DispatchesChanged?.Invoke();
            SetSuccessStatus($"Envío {updated.FolioCode} aceptado. Ya puede imprimir el ticket de envío 80 mm.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Prints the 80 mm shipping ticket for an approved or dispatched order.</summary>
    [RelayCommand]
    public void PrintSelectedTicket()
    {
        if (SelectedDispatch == null)
            return;

        ClearStatus();
        if (_printerService == null)
        {
            SetErrorStatus("El servicio de impresión no está disponible.");
            return;
        }

        try
        {
            var ticket = _dispatchService.BuildTicketDto(SelectedDispatch.Id);
            var settings = _settingsService?.GetSettings();
            if (_printerService.PrintDispatchTicket(ticket, settings?.BusinessName, CurrencyCode))
            {
                SetSuccessStatus($"Ticket de envío {SelectedDispatch.FolioCode} enviado a impresión 80 mm.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir el ticket de envío: {ex.Message}");
        }
    }

    /// <summary>Marks an approved dispatch as sent out for delivery.</summary>
    [RelayCommand]
    public void MarkDispatchedSelected()
    {
        if (SelectedDispatch == null)
            return;

        ClearStatus();
        try
        {
            var updated = _dispatchService.MarkDispatched(SelectedDispatch.Id, ReviewReasonText);
            ReviewReasonText = string.Empty;
            LoadData();
            SelectedDispatch = Dispatches.FirstOrDefault(d => d.Id == updated.Id) ?? SelectedDispatch;
            DispatchesChanged?.Invoke();
            SetSuccessStatus($"Envío {updated.FolioCode} marcado como enviado.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Stops the selected dispatch (for example, fake payment proof) and restores reserved stock.</summary>
    [RelayCommand]
    public void StopSelected()
    {
        if (SelectedDispatch == null)
            return;

        ClearStatus();
        var reason = ReviewReasonText.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            if (SelectedDispatch.IsCashOnDelivery)
            {
                IsCodIncidentReasonVisible = true;
                SetErrorStatus("Indique el motivo de detención (ej. cliente canceló o dirección incorrecta) y vuelva a pulsar Detener envío.");
            }
            else
            {
                SetErrorStatus("Indique el motivo en la observación de comprobante para detener el envío (ej. comprobante falso).");
            }

            return;
        }

        if (!_dialogService.Confirm(
            $"Se detendrá el envío {SelectedDispatch.FolioCode} y se reintegrarán {SelectedDispatch.Quantity} u. de \"{SelectedDispatch.ProductName}\" al inventario.",
            "¿Detener envío y reintegrar stock?"))
        {
            return;
        }

        try
        {
            var updated = _dispatchService.StopDispatch(SelectedDispatch.Id, reason);
            ReviewReasonText = string.Empty;
            IsCodIncidentReasonVisible = false;
            LoadData();
            SelectedDispatch = Dispatches.FirstOrDefault(d => d.Id == updated.Id) ?? SelectedDispatch;
            DispatchesChanged?.Invoke();
            SetSuccessStatus($"Envío {updated.FolioCode} detenido. Se reintegraron {updated.Quantity} u. al stock.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Registers a customer return for the selected dispatch and restores stock automatically.</summary>
    [RelayCommand]
    public void ReturnSelected()
    {
        if (SelectedDispatch == null)
            return;

        ClearStatus();
        var reason = ReviewReasonText.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            if (SelectedDispatch.IsCashOnDelivery)
            {
                IsCodIncidentReasonVisible = true;
                SetErrorStatus("Indique el motivo de la devolución (ej. cliente rechazó o empaque dañado) y vuelva a pulsar Devolución.");
            }
            else
            {
                SetErrorStatus("Indique el motivo de la devolución en la observación.");
            }

            return;
        }

        if (!_dialogService.Confirm(
            $"Se registrará la devolución del envío {SelectedDispatch.FolioCode} y reingresarán {SelectedDispatch.Quantity} u. de \"{SelectedDispatch.ProductName}\" al inventario.",
            "¿Registrar devolución de envío?"))
        {
            return;
        }

        try
        {
            var updated = _dispatchService.ReturnDispatch(SelectedDispatch.Id, reason);
            ReviewReasonText = string.Empty;
            IsCodIncidentReasonVisible = false;
            LoadData();
            SelectedDispatch = Dispatches.FirstOrDefault(d => d.Id == updated.Id) ?? SelectedDispatch;
            DispatchesChanged?.Invoke();
            SetSuccessStatus($"Devolución de {updated.FolioCode} registrada. Se reintegraron {updated.Quantity} u. al stock.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedStatusFilterChanged(DispatchStatusFilterOption? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedPaymentFilterChanged(DispatchPaymentFilterOption? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedDispatchChanged(DispatchOrderDto? value)
    {
        IsCodIncidentReasonVisible = false;
        NotifyActionAvailability();
    }

    private void ToggleQuickStatusFilter(DispatchStatusFilterOption targetFilter)
    {
        ClearStatus();
        var isAlreadySelected = ReferenceEquals(SelectedStatusFilter, targetFilter)
            || (targetFilter.StoppedOrReturnedOnly && IsStoppedOrReturnedFilterActive);

        _isUpdatingFilters = true;
        try
        {
            SelectedStatusFilter = isAlreadySelected ? StatusFilters[0] : targetFilter;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    private void NotifyActionAvailability()
    {
        OnPropertyChanged(nameof(HasSelectedDispatch));
        OnPropertyChanged(nameof(HasNoSelectedDispatch));
        OnPropertyChanged(nameof(CanApproveSelected));
        OnPropertyChanged(nameof(CanPrintSelected));
        OnPropertyChanged(nameof(CanMarkDispatchedSelected));
        OnPropertyChanged(nameof(CanStopSelected));
        OnPropertyChanged(nameof(CanReturnSelected));
        OnPropertyChanged(nameof(CanCollectSelected));
        OnPropertyChanged(nameof(CanRefundSelected));
        OnPropertyChanged(nameof(ShowReturnAction));
        OnPropertyChanged(nameof(CanTakeRectificationAction));
        OnPropertyChanged(nameof(ShowPrepaidVerificationNotes));
        OnPropertyChanged(nameof(ShowCodIncidentReasonBox));
        OnPropertyChanged(nameof(CanOpenSelectedProof));
        OnPropertyChanged(nameof(CanShowSelectedQr));
        OnPropertyChanged(nameof(SelectedSubtotalFormatted));
        OnPropertyChanged(nameof(SelectedShippingFeeFormatted));
        OnPropertyChanged(nameof(SelectedTotalFormatted));
        OnPropertyChanged(nameof(SelectedFinalTotalFormatted));
        OnPropertyChanged(nameof(SelectedCollectableNetFormatted));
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
