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
/// Preset date filter option for the Movements toolbar dropdown.
/// </summary>
public sealed record MovementDatePresetOption(string Key, string Label);

/// <summary>
/// ViewModel managing the filterable inventory movement history, per-employee GUID scoping/filtering,
/// daily KPIs, pagination, and entry/exit registration actions.
/// </summary>
public partial class MovementsViewModel : ObservableObject
{
    private const string InvalidDateRangeMessage = "La fecha 'Desde' no puede ser posterior a la fecha 'Hasta'.";
    private const int DefaultPageSize = 10;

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
    private readonly ICashClosureService? _cashClosureService;
    private bool _isUpdatingFilters;
    private Guid? _activeEmployeeScopeGuid;
    private string _activeEmployeeShortGuid = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TodaySalesAmountFormatted))]
    private string _currencyCode = "USD";

    [ObservableProperty]
    private string _currencySymbol = "$";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomDateRangeSelected))]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    private MovementDatePresetOption _selectedDatePreset;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    private DateTime? _fromDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    private DateTime? _toDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    private MovementTypeFilterOption _selectedMovementTypeFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    private PaymentMethodFilterOption _selectedPaymentMethodFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    private EmployeeFilterOption? _selectedEmployeeFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TodaySalesAmountFormatted))]
    private decimal _todaySalesAmount;

    [ObservableProperty]
    private int _entriesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExitsUnitsLabel))]
    private int _exitsUnitsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageIndicatorText))]
    [NotifyPropertyChangedFor(nameof(PaginationInfoText))]
    [NotifyPropertyChangedFor(nameof(CanGoPreviousPage))]
    [NotifyPropertyChangedFor(nameof(CanGoNextPage))]
    private int _currentPage = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageIndicatorText))]
    [NotifyPropertyChangedFor(nameof(CanGoPreviousPage))]
    [NotifyPropertyChangedFor(nameof(CanGoNextPage))]
    private int _totalPages = 1;

    /// <summary>Raised whenever a sale or entry is recorded so sidebar badges (such as Cartera) refresh.</summary>
    public event Action? MovementRecorded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageSubtitle))]
    private bool _canFilterByEmployee;

    /// <summary>Gets the contextual subtitle clarifying shared inventory vs. personal employee GUID history.</summary>
    public string PageSubtitle => _activeEmployeeScopeGuid.HasValue
        ? $"Tus operaciones registradas sobre el inventario compartido (ID: {_activeEmployeeShortGuid})"
        : "Gestiona las operaciones del negocio";

    /// <summary>Gets the formatted daily sales total shown in the primary KPI card.</summary>
    public string TodaySalesAmountFormatted => CurrencyFormatter.Format(TodaySalesAmount, CurrencyCode);

    /// <summary>Gets the formatted exited units label shown in the Salidas KPI card.</summary>
    public string ExitsUnitsLabel => ExitsUnitsCount == 1 ? "1 ud." : $"{ExitsUnitsCount} uds.";

    /// <summary>Gets whether the search input contains text.</summary>
    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>Gets whether the custom date range row should be displayed.</summary>
    public bool IsCustomDateRangeSelected => SelectedDatePreset?.Key == "Custom";

    /// <summary>Gets whether any toolbar filter is actively narrowing results.</summary>
    public bool HasActiveFilters =>
        HasSearchText
        || SelectedDatePreset?.Key != "All"
        || FromDate.HasValue
        || ToDate.HasValue
        || SelectedMovementTypeFilter?.Type != null
        || SelectedPaymentMethodFilter?.Method != null
        || (CanFilterByEmployee && SelectedEmployeeFilter?.UserGuid != null);

    /// <summary>Gets the footer counter text (e.g. "Mostrando 5 de 140 movimientos").</summary>
    public string PaginationInfoText => Movements.Count == 0
        ? "Mostrando 0 movimientos"
        : $"Mostrando {PagedMovements.Count} de {Movements.Count} movimientos";

    /// <summary>Gets the compact page indicator text (e.g. "1 / 28").</summary>
    public string PageIndicatorText => $"{CurrentPage} / {TotalPages}";

    /// <summary>Gets whether navigating to a previous page is possible.</summary>
    public bool CanGoPreviousPage => CurrentPage > 1;

    /// <summary>Gets whether navigating to a next page is possible.</summary>
    public bool CanGoNextPage => CurrentPage < TotalPages;

    /// <summary>Gets the quick date presets available in the Fecha dropdown.</summary>
    public IReadOnlyList<MovementDatePresetOption> DateFilterPresets { get; } = new[]
    {
        new MovementDatePresetOption("All", "Fecha"),
        new MovementDatePresetOption("Today", "Hoy"),
        new MovementDatePresetOption("Last7Days", "Últimos 7 días"),
        new MovementDatePresetOption("Last30Days", "Últimos 30 días"),
        new MovementDatePresetOption("ThisMonth", "Este mes"),
        new MovementDatePresetOption("Custom", "Rango personalizado")
    };

    /// <summary>
    /// Gets the selectable movement type filter options including "Tipo".
    /// </summary>
    public IReadOnlyList<MovementTypeFilterOption> MovementTypeFilters { get; } = new[]
    {
        new MovementTypeFilterOption(null, "Tipo"),
        new MovementTypeFilterOption(MovementType.Entry, "Entrada"),
        new MovementTypeFilterOption(MovementType.Exit, "Salida")
    };

    /// <summary>
    /// Gets the selectable POS payment method filter options including "Método de pago".
    /// </summary>
    public IReadOnlyList<PaymentMethodFilterOption> PaymentMethodFilters { get; } = new[]
    {
        new PaymentMethodFilterOption(null, "Método de pago"),
        new PaymentMethodFilterOption(PaymentMethodType.Cash, "Efectivo"),
        new PaymentMethodFilterOption(PaymentMethodType.Transfer, "Transferencia"),
        new PaymentMethodFilterOption(PaymentMethodType.Card, "Tarjeta"),
        new PaymentMethodFilterOption(PaymentMethodType.Addi, "Addi"),
        new PaymentMethodFilterOption(PaymentMethodType.Sistecredito, "Sistecrédito")
    };

    /// <summary>
    /// Gets the selectable employee (GUID) filter options available to the employer.
    /// </summary>
    public ObservableCollection<EmployeeFilterOption> EmployeeFilters { get; } = new();

    /// <summary>
    /// Gets the full filtered collection of enriched stock movements.
    /// </summary>
    public ObservableCollection<StockMovementDisplayDto> Movements { get; } = new();

    /// <summary>
    /// Gets the current page slice of filtered movements displayed in the table.
    /// </summary>
    public ObservableCollection<StockMovementDisplayDto> PagedMovements { get; } = new();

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
        IBarcodeImageReader? barcodeImageReader = null,
        ICashClosureService? cashClosureService = null)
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
        _cashClosureService = cashClosureService;
        _selectedDatePreset = DateFilterPresets[0];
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

    /// <summary>Clears movement lists, active filters, and KPIs when a session ends or switches user.</summary>
    public void ResetSessionState()
    {
        _isUpdatingFilters = true;
        try
        {
            SearchText = string.Empty;
            SelectedDatePreset = DateFilterPresets[0];
            FromDate = null;
            ToDate = null;
            SelectedMovementTypeFilter = MovementTypeFilters[0];
            SelectedPaymentMethodFilter = PaymentMethodFilters[0];
            EmployeeFilters.Clear();
            SelectedEmployeeFilter = null;
            CurrentPage = 1;
            TotalPages = 1;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        Movements.Clear();
        PagedMovements.Clear();
        TodaySalesAmount = 0m;
        EntriesCount = 0;
        ExitsUnitsCount = 0;
        ClearStatus();
        OnPropertyChanged(nameof(HasNoMovements));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(PaginationInfoText));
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
            SearchText = string.Empty;
            SelectedDatePreset = DateFilterPresets[0];
            FromDate = null;
            ToDate = null;
            SelectedMovementTypeFilter = MovementTypeFilters[0];
            SelectedPaymentMethodFilter = PaymentMethodFilters[0];
            if (EmployeeFilters.Count > 0)
                SelectedEmployeeFilter = EmployeeFilters[0];
            CurrentPage = 1;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    /// <summary>Clears only the free-text search query.</summary>
    [RelayCommand]
    public void ClearSearch() => SearchText = string.Empty;

    /// <summary>Moves to the previous page of movements.</summary>
    [RelayCommand]
    public void PreviousPage()
    {
        if (CurrentPage <= 1)
            return;

        CurrentPage--;
        RebuildPagedMovements();
    }

    /// <summary>Moves to the next page of movements.</summary>
    [RelayCommand]
    public void NextPage()
    {
        if (CurrentPage >= TotalPages)
            return;

        CurrentPage++;
        RebuildPagedMovements();
    }

    /// <summary>Copies a concise movement summary to the system clipboard.</summary>
    [RelayCommand]
    public void CopyMovementSummary(StockMovementDisplayDto? movement)
    {
        if (movement == null)
            return;

        ClearStatus();
        var formattedAmount = CurrencyFormatter.Format(movement.TotalAmount, CurrencyCode);
        var summary = $"{movement.FolioCode} · {movement.OperationKindLabel} · {movement.ProductName} ×{movement.Quantity} · {formattedAmount} · {movement.PerformedByName} · {movement.Date:dd/MM/yyyy HH:mm}";
        try
        {
            _dialogService.CopyTextToClipboard(summary);
            SetSuccessStatus($"Resumen de {movement.FolioCode} copiado al portapapeles.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            SetErrorStatus(ex.Message);
        }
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

    partial void OnSearchTextChanged(string value)
    {
        if (_isUpdatingFilters)
            return;

        CurrentPage = 1;
        ApplyFilters();
    }

    partial void OnSelectedDatePresetChanged(MovementDatePresetOption value)
    {
        if (_isUpdatingFilters || value == null)
            return;

        _isUpdatingFilters = true;
        try
        {
            var today = DateTime.Today;
            switch (value.Key)
            {
                case "All":
                    FromDate = null;
                    ToDate = null;
                    break;
                case "Today":
                    FromDate = today;
                    ToDate = today;
                    break;
                case "Last7Days":
                    FromDate = today.AddDays(-6);
                    ToDate = today;
                    break;
                case "Last30Days":
                    FromDate = today.AddDays(-29);
                    ToDate = today;
                    break;
                case "ThisMonth":
                    FromDate = new DateTime(today.Year, today.Month, 1);
                    ToDate = today;
                    break;
                case "Custom":
                    FromDate ??= today.AddDays(-6);
                    ToDate ??= today;
                    break;
            }
            CurrentPage = 1;
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    /// <summary>
    /// Reapplies history filters when the start date changes.
    /// </summary>
    partial void OnFromDateChanged(DateTime? value)
    {
        if (!_isUpdatingFilters)
        {
            CurrentPage = 1;
            ApplyFilters();
        }
    }

    /// <summary>
    /// Reapplies history filters when the end date changes.
    /// </summary>
    partial void OnToDateChanged(DateTime? value)
    {
        if (!_isUpdatingFilters)
        {
            CurrentPage = 1;
            ApplyFilters();
        }
    }

    /// <summary>
    /// Reapplies history filters when the movement type filter changes.
    /// </summary>
    partial void OnSelectedMovementTypeFilterChanged(MovementTypeFilterOption value)
    {
        if (!_isUpdatingFilters)
        {
            CurrentPage = 1;
            ApplyFilters();
        }
    }

    partial void OnSelectedPaymentMethodFilterChanged(PaymentMethodFilterOption value)
    {
        if (!_isUpdatingFilters)
        {
            CurrentPage = 1;
            ApplyFilters();
        }
    }

    partial void OnSelectedEmployeeFilterChanged(EmployeeFilterOption? value)
    {
        if (!_isUpdatingFilters)
        {
            CurrentPage = 1;
            ApplyFilters();
        }
    }

    /// <summary>
    /// Validates date range and loads filtered movement details from <see cref="IInventoryService"/>.
    /// </summary>
    private void ApplyFilters()
    {
        if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            Movements.Clear();
            PagedMovements.Clear();
            UpdateKpis(Array.Empty<StockMovementDisplayDto>());
            RebuildPagedMovements();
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
            PagedMovements.Clear();
            UpdateKpis(Array.Empty<StockMovementDisplayDto>());
            RebuildPagedMovements();
            OnPropertyChanged(nameof(HasNoMovements));
            return;
        }

        var query = _inventoryService.GetMovementDetails(filter);
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var term = SearchText.Trim();
            query = query.Where(m =>
                m.FolioCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                || m.ProductName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || m.ProductSku.Contains(term, StringComparison.OrdinalIgnoreCase)
                || m.PerformedByName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || m.OperationKindLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || m.PaymentMethodLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || m.PaymentReference.Contains(term, StringComparison.OrdinalIgnoreCase)
                || m.Notes.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        var items = query.ToList();
        foreach (var movement in items)
            Movements.Add(movement);

        UpdateKpis(items);
        RebuildPagedMovements();
        OnPropertyChanged(nameof(HasNoMovements));
        OnPropertyChanged(nameof(HasActiveFilters));
    }

    private void UpdateKpis(IReadOnlyList<StockMovementDisplayDto> visibleItems)
    {
        var today = DateTime.Today;
        var todayActorGuid = _activeEmployeeScopeGuid
            ?? (CanFilterByEmployee ? SelectedEmployeeFilter?.UserGuid : null);

        if (RolePermissions.IsAuthenticatedOrUnconfigured(_authService))
        {
            var todaySales = _inventoryService.GetMovementDetails(new StockMovementFilter(
                FromDate: today,
                ToDate: today,
                MovementType: MovementType.Exit,
                PerformedByGuid: todayActorGuid))
                .Where(m => m.OriginType != MovementOriginType.QuickAdjustment);
            TodaySalesAmount = todaySales.Sum(m => m.TotalAmount);
        }
        else
        {
            TodaySalesAmount = 0m;
        }

        EntriesCount = visibleItems.Count(m => m.MovementType == MovementType.Entry);
        ExitsUnitsCount = visibleItems
            .Where(m => m.MovementType == MovementType.Exit)
            .Sum(m => m.Quantity);
    }

    private void RebuildPagedMovements()
    {
        TotalPages = Math.Max(1, (int)Math.Ceiling(Movements.Count / (double)DefaultPageSize));
        if (CurrentPage > TotalPages)
            CurrentPage = TotalPages;
        if (CurrentPage < 1)
            CurrentPage = 1;

        PagedMovements.Clear();
        var skip = (CurrentPage - 1) * DefaultPageSize;
        foreach (var item in Movements.Skip(skip).Take(DefaultPageSize))
            PagedMovements.Add(item);

        OnPropertyChanged(nameof(PaginationInfoText));
        OnPropertyChanged(nameof(PageIndicatorText));
        OnPropertyChanged(nameof(CanGoPreviousPage));
        OnPropertyChanged(nameof(CanGoNextPage));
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
            EmployeeFilters.Add(new EmployeeFilterOption(null, "Empleado"));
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

    /// <summary>Gets whether the shift cash closure service is available.</summary>
    public bool HasCashClosureService => _cashClosureService != null;

    /// <summary>Opens the per-employee shift cash closure modal for the active user (or chosen employee for admin).</summary>
    [RelayCommand]
    public void OpenCashClosure()
    {
        ClearStatus();
        if (_cashClosureService == null)
            return;

        try
        {
            var initialEmployee = CanFilterByEmployee ? SelectedEmployeeFilter?.UserGuid : null;
            var vm = new CashClosureFormViewModel(
                _cashClosureService,
                _authService,
                _userService,
                _settingsService,
                _printerService,
                initialEmployee);

            if (_dialogService.ShowCashClosureForm(vm) && vm.SavedClosure is { } saved)
            {
                SetSuccessStatus($"Cierre de caja {saved.FolioCode} registrado ({saved.DifferenceStatusLabel}: {saved.CashDifferenceFormatted}).");
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            SetErrorStatus(ex.Message);
        }
    }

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
        OnPropertyChanged(nameof(TodaySalesAmountFormatted));
        LoadData();
    }
}
