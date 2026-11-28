using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Converters;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Filter option pairing an optional <see cref="DispatchStatus"/> with its Spanish label.
/// </summary>
public sealed record DispatchStatusFilterOption(DispatchStatus? Status, string Label);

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
    private bool _isUpdatingFilters;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private DispatchStatusFilterOption? _selectedStatusFilter;

    [ObservableProperty]
    private DispatchPaymentFilterOption? _selectedPaymentFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedDispatch))]
    [NotifyPropertyChangedFor(nameof(CanApproveSelected))]
    [NotifyPropertyChangedFor(nameof(CanPrintSelected))]
    [NotifyPropertyChangedFor(nameof(CanMarkDispatchedSelected))]
    [NotifyPropertyChangedFor(nameof(CanStopSelected))]
    [NotifyPropertyChangedFor(nameof(CanReturnSelected))]
    [NotifyPropertyChangedFor(nameof(CanOpenSelectedProof))]
    [NotifyPropertyChangedFor(nameof(SelectedSubtotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedShippingFeeFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedTotalFormatted))]
    private DispatchOrderDto? _selectedDispatch;

    [ObservableProperty]
    private string _reviewReasonText = string.Empty;

    [ObservableProperty]
    private int _pendingCount;

    [ObservableProperty]
    private int _approvedCount;

    [ObservableProperty]
    private int _dispatchedCount;

    [ObservableProperty]
    private int _stoppedOrReturnedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSubtotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedShippingFeeFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedTotalFormatted))]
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
        new DispatchStatusFilterOption(DispatchStatus.Returned, "Devuelto")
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

    /// <summary>Gets whether an order is currently selected for rectification details.</summary>
    public bool HasSelectedDispatch => SelectedDispatch != null;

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

    /// <summary>Gets whether the selected dispatch includes an attached payment proof file.</summary>
    public bool CanOpenSelectedProof => SelectedDispatch is { HasProofFile: true };

    /// <summary>Gets the formatted product subtotal of the selected dispatch.</summary>
    public string SelectedSubtotalFormatted => SelectedDispatch == null
        ? "-"
        : CurrencyAmountConverter.Format(SelectedDispatch.SubtotalAmount, CurrencyCode);

    /// <summary>Gets the formatted shipping fee of the selected dispatch.</summary>
    public string SelectedShippingFeeFormatted => SelectedDispatch == null
        ? "-"
        : CurrencyAmountConverter.Format(SelectedDispatch.ShippingFee, CurrencyCode);

    /// <summary>Gets the formatted grand total of the selected dispatch.</summary>
    public string SelectedTotalFormatted => SelectedDispatch == null
        ? "-"
        : CurrencyAmountConverter.Format(SelectedDispatch.TotalAmount, CurrencyCode);

    /// <summary>
    /// Initializes a new instance of <see cref="DispatchesViewModel"/>.
    /// </summary>
    public DispatchesViewModel(
        IDispatchService dispatchService,
        IInventoryService inventoryService,
        IDialogService dialogService,
        IPrinterService? printerService = null,
        ISettingsService? settingsService = null,
        IAuthService? authService = null)
    {
        _dispatchService = dispatchService;
        _inventoryService = inventoryService;
        _dialogService = dialogService;
        _printerService = printerService;
        _settingsService = settingsService;
        _authService = authService;
        _selectedStatusFilter = StatusFilters[0];
        _selectedPaymentFilter = PaymentFilters[0];

        if (_settingsService != null)
        {
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;
            _settingsService.SettingsChanged += s => CurrencyCode = s.CurrencyCode;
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

        var currentUser = _authService?.CurrentUser;
        CanManageDispatches = currentUser == null || RolePermissions.CanApproveDispatches(currentUser.Role);

        var all = _dispatchService.GetDispatches().ToList();
        PendingCount = all.Count(d => d.Status == DispatchStatus.PendingReview);
        ApprovedCount = all.Count(d => d.Status == DispatchStatus.Approved);
        DispatchedCount = all.Count(d => d.Status == DispatchStatus.Dispatched);
        StoppedOrReturnedCount = all.Count(d => d.Status is DispatchStatus.Stopped or DispatchStatus.Returned);

        var previousId = SelectedDispatch?.Id;
        var filtered = _dispatchService.GetDispatches(new DispatchFilter(
            Status: SelectedStatusFilter?.Status,
            PaymentMethod: SelectedPaymentFilter?.Method,
            SearchTerm: SearchText)).ToList();

        Dispatches.Clear();
        foreach (var item in filtered)
        {
            Dispatches.Add(item);
        }

        SelectedDispatch = previousId.HasValue
            ? Dispatches.FirstOrDefault(d => d.Id == previousId.Value) ?? Dispatches.FirstOrDefault()
            : Dispatches.FirstOrDefault();

        OnPropertyChanged(nameof(HasNoDispatches));
        NotifyActionAvailability();
    }

    /// <summary>Filters the list to show only pending dispatches awaiting owner review.</summary>
    [RelayCommand]
    public void FilterPending() => ApplyQuickStatusFilter(DispatchStatus.PendingReview);

    /// <summary>Filters the list to show approved dispatches ready for ticket printing.</summary>
    [RelayCommand]
    public void FilterApproved() => ApplyQuickStatusFilter(DispatchStatus.Approved);

    /// <summary>Filters the list to show already dispatched orders.</summary>
    [RelayCommand]
    public void FilterDispatched() => ApplyQuickStatusFilter(DispatchStatus.Dispatched);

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

        LoadData();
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
            _inventoryService,
            availableProducts[0],
            _printerService,
            _settingsService,
            CurrencyCode,
            _dispatchService,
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

    /// <summary>Opens the attached transfer proof screenshot or PDF in the system viewer.</summary>
    [RelayCommand]
    public void OpenSelectedProof()
    {
        if (SelectedDispatch == null || !SelectedDispatch.HasProofFile)
            return;

        ClearStatus();
        if (!File.Exists(SelectedDispatch.ProofFilePath))
        {
            SetErrorStatus($"No se encontró el archivo adjunto \"{SelectedDispatch.ProofFileName}\" en la ruta original.");
            return;
        }

        _dialogService.OpenLocalFile(SelectedDispatch.ProofFilePath);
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
            SetErrorStatus("Indique el motivo en el campo de rectificación para detener el envío (ej. comprobante falso).");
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
            SetErrorStatus("Indique el motivo de la devolución en el campo de rectificación.");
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
            LoadData();
    }

    partial void OnSelectedStatusFilterChanged(DispatchStatusFilterOption? value)
    {
        if (!_isUpdatingFilters)
            LoadData();
    }

    partial void OnSelectedPaymentFilterChanged(DispatchPaymentFilterOption? value)
    {
        if (!_isUpdatingFilters)
            LoadData();
    }

    partial void OnSelectedDispatchChanged(DispatchOrderDto? value) => NotifyActionAvailability();

    private void ApplyQuickStatusFilter(DispatchStatus status)
    {
        ClearStatus();
        _isUpdatingFilters = true;
        try
        {
            SelectedStatusFilter = StatusFilters.First(f => f.Status == status);
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        LoadData();
    }

    private void NotifyActionAvailability()
    {
        OnPropertyChanged(nameof(HasSelectedDispatch));
        OnPropertyChanged(nameof(CanApproveSelected));
        OnPropertyChanged(nameof(CanPrintSelected));
        OnPropertyChanged(nameof(CanMarkDispatchedSelected));
        OnPropertyChanged(nameof(CanStopSelected));
        OnPropertyChanged(nameof(CanReturnSelected));
        OnPropertyChanged(nameof(CanOpenSelectedProof));
        OnPropertyChanged(nameof(SelectedSubtotalFormatted));
        OnPropertyChanged(nameof(SelectedShippingFeeFormatted));
        OnPropertyChanged(nameof(SelectedTotalFormatted));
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
