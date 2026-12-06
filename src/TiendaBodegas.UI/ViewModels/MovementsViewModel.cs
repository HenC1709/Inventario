using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel managing the filterable inventory movement history, per-employee GUID scoping/filtering,
/// and entry/exit registration actions.
/// </summary>
public partial class MovementsViewModel : ObservableObject
{
    private const string InvalidDateRangeMessage = "La fecha 'Desde' no puede ser posterior a la fecha 'Hasta'.";

    private readonly IInventoryService _inventoryService;
    private readonly ICatalogService _catalogService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService? _settingsService;
    private readonly IPrinterService? _printerService;
    private readonly IAuthService? _authService;
    private readonly IUserService? _userService;
    private readonly IQrCodeService? _qrCodeService;
    private readonly IQrScannerService? _qrScannerService;
    private readonly IQrImageReader? _qrImageReader;
    private readonly IBarcodeScannerService? _barcodeScannerService;
    private readonly IBarcodeImageReader? _barcodeImageReader;
    private bool _isUpdatingFilters;
    private Guid? _activeEmployeeScopeGuid;
    private string _activeEmployeeShortGuid = string.Empty;

    [ObservableProperty]
    private string _currencyCode = "USD";

    [ObservableProperty]
    private string _currencySymbol = "$";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    private DateTime? _fromDate;

    [ObservableProperty]
    private DateTime? _toDate;

    [ObservableProperty]
    private MovementTypeFilterOption _selectedMovementTypeFilter;

    [ObservableProperty]
    private PaymentMethodFilterOption _selectedPaymentMethodFilter;

    [ObservableProperty]
    private EmployeeFilterOption? _selectedEmployeeFilter;

    /// <summary>Raised whenever a sale or entry is recorded so sidebar badges (such as Cartera) refresh.</summary>
    public event Action? MovementRecorded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageSubtitle))]
    private bool _canFilterByEmployee;

    /// <summary>Gets the contextual subtitle clarifying shared inventory vs. personal employee GUID history.</summary>
    public string PageSubtitle => _activeEmployeeScopeGuid.HasValue
        ? $"Tus ventas y movimientos registrados sobre el inventario compartido (ID: {_activeEmployeeShortGuid})"
        : "Historial reciente de movimientos de inventario";

    /// <summary>
    /// Gets the selectable movement type filter options including "Todos".
    /// </summary>
    public IReadOnlyList<MovementTypeFilterOption> MovementTypeFilters { get; } = new[]
    {
        new MovementTypeFilterOption(null, "Todos"),
        new MovementTypeFilterOption(MovementType.Entry, "Entrada"),
        new MovementTypeFilterOption(MovementType.Exit, "Salida")
    };

    /// <summary>
    /// Gets the selectable POS payment method filter options including "Todos".
    /// </summary>
    public IReadOnlyList<PaymentMethodFilterOption> PaymentMethodFilters { get; } = new[]
    {
        new PaymentMethodFilterOption(null, "Pago: Todos"),
        new PaymentMethodFilterOption(PaymentMethodType.Cash, "Efectivo"),
        new PaymentMethodFilterOption(PaymentMethodType.Transfer, "Transferencia"),
        new PaymentMethodFilterOption(PaymentMethodType.Card, "Tarjeta"),
        new PaymentMethodFilterOption(PaymentMethodType.Addi, "Addi"),
        new PaymentMethodFilterOption(PaymentMethodType.Sistecredito, "Sistecrédito"),
        new PaymentMethodFilterOption(PaymentMethodType.StoreCredit, "Crédito propio")
    };

    /// <summary>
    /// Gets the selectable employee (GUID) filter options available to the employer.
    /// </summary>
    public ObservableCollection<EmployeeFilterOption> EmployeeFilters { get; } = new();

    /// <summary>
    /// Gets the observable collection of enriched stock movements bound to the UI.
    /// </summary>
    public ObservableCollection<StockMovementDisplayDto> Movements { get; } = new();

    /// <summary>
    /// Initializes a new instance of <see cref="MovementsViewModel"/> and loads initial data.
    /// </summary>
    public MovementsViewModel(
        IInventoryService inventoryService,
        ICatalogService catalogService,
        IDialogService dialogService,
        ISettingsService? settingsService = null,
        IPrinterService? printerService = null,
        IAuthService? authService = null,
        IUserService? userService = null,
        IQrCodeService? qrCodeService = null,
        IQrScannerService? qrScannerService = null,
        IQrImageReader? qrImageReader = null,
        IBarcodeScannerService? barcodeScannerService = null,
        IBarcodeImageReader? barcodeImageReader = null)
    {
        _inventoryService = inventoryService;
        _catalogService = catalogService;
        _dialogService = dialogService;
        _settingsService = settingsService;
        _printerService = printerService;
        _authService = authService;
        _userService = userService;
        _qrCodeService = qrCodeService;
        _qrScannerService = qrScannerService;
        _qrImageReader = qrImageReader;
        _barcodeScannerService = barcodeScannerService;
        _barcodeImageReader = barcodeImageReader;
        _selectedMovementTypeFilter = MovementTypeFilters[0];
        _selectedPaymentMethodFilter = PaymentMethodFilters[0];

        if (_settingsService != null)
        {
            var settings = _settingsService.GetSettings();
            CurrencyCode = settings.CurrencyCode;
            CurrencySymbol = settings.CurrencySymbol;
            _settingsService.SettingsChanged += OnSettingsChanged;
        }

        LoadData();
    }

    /// <summary>
    /// Reloads movement history using the active role scope and filter criteria.
    /// </summary>
    public void LoadData()
    {
        if (_settingsService != null)
        {
            var settings = _settingsService.GetSettings();
            CurrencyCode = settings.CurrencyCode;
            CurrencySymbol = settings.CurrencySymbol;
        }

        RefreshEmployeeScope();
        ApplyFilters();
    }

    /// <summary>
    /// Clears all active history filters and reloads movements within the active role scope.
    /// </summary>
    [RelayCommand]
    public void ClearFilters()
    {
        _isUpdatingFilters = true;
        try
        {
            FromDate = null;
            ToDate = null;
            SelectedMovementTypeFilter = MovementTypeFilters[0];
            SelectedPaymentMethodFilter = PaymentMethodFilters[0];
            if (EmployeeFilters.Count > 0)
                SelectedEmployeeFilter = EmployeeFilters[0];
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    /// <summary>
    /// Opens the modal form preconfigured for a stock entry.
    /// </summary>
    [RelayCommand]
    public void RegisterEntry()
    {
        OpenMovementForm(MovementType.Entry, "Entrada de inventario registrada correctamente.");
    }

    /// <summary>
    /// Opens the modal form preconfigured for a stock exit.
    /// </summary>
    [RelayCommand]
    public void RegisterExit()
    {
        OpenMovementForm(MovementType.Exit, "Salida de inventario registrada correctamente.");
    }

    /// <summary>Gets whether QR receipt generation is available.</summary>
    public bool HasQrService => _qrCodeService != null;

    /// <summary>Gets whether QR receipt verification is available.</summary>
    public bool HasQrScannerService => _qrScannerService != null;

    /// <summary>
    /// Opens the QR scanner modal to verify a printed sales/movement receipt QR or 6-character code.
    /// </summary>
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
            dispatchService: null,
            authService: _authService,
            windowTitle: "Verificar QR de comprobante");
        _dialogService.ShowQrScanner(vm);
    }

    /// <summary>
    /// Opens the QR preview modal displaying the receipt-verification QR code for a stock movement.
    /// </summary>
    [RelayCommand]
    public void ShowMovementQr(StockMovementDisplayDto? movement)
    {
        if (movement == null || _qrCodeService == null)
            return;

        ClearStatus();
        var artifact = _qrCodeService.CreateMovementTicketQr(movement);
        var vm = new QrCodePreviewViewModel(
            _qrCodeService,
            _dialogService,
            artifact,
            _printerService,
            _settingsService,
            "QR de Comprobante");
        _dialogService.ShowQrCodePreview(vm);
    }

    /// <summary>
    /// Opens the print dialog to print an 80 mm thermal receipt for the selected stock movement.
    /// </summary>
    [RelayCommand]
    public void PrintMovementTicket(StockMovementDisplayDto? movement)
    {
        if (movement == null)
            return;

        ClearStatus();
        if (_printerService == null)
        {
            SetErrorStatus("El servicio de impresión no está disponible.");
            return;
        }

        try
        {
            var businessName = _settingsService?.GetSettings().BusinessName;
            if (_printerService.PrintMovementTicket(movement, businessName, CurrencyCode))
            {
                SetSuccessStatus("Ticket 80 mm enviado a impresión correctamente.");
            }
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir el ticket: {ex.Message}");
        }
    }

    /// <summary>Gets whether E6.4 barcode reading is configured for rapid sales registration.</summary>
    public bool HasBarcodeScannerService => _barcodeScannerService != null;

    /// <summary>
    /// Opens the E6.4 barcode scanner modal to scan a product and register a quick sale/exit or stock adjustment.
    /// </summary>
    [RelayCommand]
    public void OpenBarcodeScanner()
    {
        ClearStatus();
        if (_barcodeScannerService == null)
        {
            SetErrorStatus("El servicio de lectura de códigos de barras no está disponible.");
            return;
        }

        var vm = new BarcodeScannerViewModel(
            _barcodeScannerService,
            _inventoryService,
            _dialogService,
            _barcodeImageReader,
            _settingsService,
            allowLocateProduct: false,
            windowTitle: "Venta rápida por código de barras");
        _dialogService.ShowBarcodeScanner(vm);

        if (vm.DidModifyInventory)
        {
            LoadData();
            MovementRecorded?.Invoke();
            SetSuccessStatus("Movimientos actualizados tras la operación con código de barras.");
        }
    }

    /// <summary>
    /// Reapplies history filters when the start date changes.
    /// </summary>
    partial void OnFromDateChanged(DateTime? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    /// <summary>
    /// Reapplies history filters when the end date changes.
    /// </summary>
    partial void OnToDateChanged(DateTime? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    /// <summary>
    /// Reapplies history filters when the movement type filter changes.
    /// </summary>
    partial void OnSelectedMovementTypeFilterChanged(MovementTypeFilterOption value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedPaymentMethodFilterChanged(PaymentMethodFilterOption value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedEmployeeFilterChanged(EmployeeFilterOption? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    /// <summary>
    /// Validates date range and loads filtered movement details from <see cref="IInventoryService"/>.
    /// </summary>
    private void ApplyFilters()
    {
        if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            Movements.Clear();
            OnPropertyChanged(nameof(HasNoMovements));
            SetErrorStatus(InvalidDateRangeMessage);
            return;
        }

        if (IsErrorMessage && StatusMessage == InvalidDateRangeMessage)
        {
            ClearStatus();
        }

        var actorFilterGuid = _activeEmployeeScopeGuid
            ?? (CanFilterByEmployee ? SelectedEmployeeFilter?.UserGuid : null);

        var filter = new StockMovementFilter(
            FromDate,
            ToDate,
            SelectedMovementTypeFilter?.Type,
            PerformedByGuid: actorFilterGuid,
            PaymentMethod: SelectedPaymentMethodFilter?.Method);

        Movements.Clear();
        if (!RolePermissions.IsAuthenticatedOrUnconfigured(_authService))
        {
            OnPropertyChanged(nameof(HasNoMovements));
            return;
        }

        foreach (var movement in _inventoryService.GetMovementDetails(filter))
        {
            Movements.Add(movement);
        }

        OnPropertyChanged(nameof(HasNoMovements));
    }

    private void RefreshEmployeeScope()
    {
        var currentUser = _authService?.CurrentUser;
        if (currentUser != null && !RolePermissions.CanViewAllEmployeeActivity(currentUser.Role))
        {
            _activeEmployeeScopeGuid = currentUser.UserGuid;
            _activeEmployeeShortGuid = currentUser.ShortGuid;
            CanFilterByEmployee = false;
            OnPropertyChanged(nameof(PageSubtitle));
            return;
        }

        _activeEmployeeScopeGuid = null;
        _activeEmployeeShortGuid = string.Empty;
        OnPropertyChanged(nameof(PageSubtitle));

        if (currentUser == null || _userService == null)
        {
            CanFilterByEmployee = false;
            return;
        }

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
                ? EmployeeFilters.FirstOrDefault(e => e.UserGuid == previousGuid.Value) ?? EmployeeFilters[0]
                : EmployeeFilters[0];
            CanFilterByEmployee = EmployeeFilters.Count > 1;
        }
        catch (InvalidOperationException)
        {
            CanFilterByEmployee = false;
        }
        finally
        {
            _isUpdatingFilters = false;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the current filters yielded no movements.
    /// </summary>
    public bool HasNoMovements => Movements.Count == 0;

    /// <summary>
    /// Validates catalog prerequisites, opens the movement registration modal, and updates status feedback on completion.
    /// </summary>
    private void OpenMovementForm(MovementType movementType, string successMessage)
    {
        ClearStatus();

        if (!_catalogService.GetAllProducts().Any())
        {
            SetErrorStatus("Debe registrar al menos un producto antes de crear movimientos.");
            return;
        }

        var formViewModel = new MovementFormViewModel(_inventoryService, _catalogService, movementType, _settingsService);
        if (_dialogService.ShowMovementForm(formViewModel))
        {
            LoadData();
            MovementRecorded?.Invoke();
            SetSuccessStatus(successMessage);
        }
    }

    /// <summary>
    /// Clears the visible status banner.
    /// </summary>
    private void ClearStatus()
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;
    }

    /// <summary>
    /// Sets a success status banner message.
    /// </summary>
    private void SetSuccessStatus(string message)
    {
        IsErrorMessage = false;
        StatusMessage = message;
    }

    /// <summary>
    /// Sets an error status banner message.
    /// </summary>
    private void SetErrorStatus(string message)
    {
        IsErrorMessage = true;
        StatusMessage = message;
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        CurrencyCode = settings.CurrencyCode;
        CurrencySymbol = settings.CurrencySymbol;
        LoadData();
    }
}
