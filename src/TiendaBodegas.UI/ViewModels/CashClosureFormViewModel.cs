using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel for the shift Cash Closure modal, calculating live physical cash and digital totals
/// per employee GUID and persisting immutable closure snapshots.
/// </summary>
public partial class CashClosureFormViewModel : ObservableObject
{
    private readonly ICashClosureService _cashClosureService;
    private readonly IAuthService? _authService;
    private readonly IUserService? _userService;
    private readonly ISettingsService? _settingsService;
    private readonly IPrinterService? _printerService;

    private bool _isInitializing;
    private decimal _parsedOpeningFloat;
    private decimal? _parsedCountedCash;

    [ObservableProperty]
    private string _currencyCode = "USD";

    [ObservableProperty]
    private bool _canSelectEmployee;

    [ObservableProperty]
    private EmployeeFilterOption? _selectedEmployee;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodRangeDisplay))]
    private DateTime _periodStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodRangeDisplay))]
    private DateTime _periodEnd;

    [ObservableProperty]
    private string _openingFloatText = "0";

    [ObservableProperty]
    private string _countedCashText = string.Empty;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private bool _printTicketAfterSave = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpeningFloatError))]
    private string _openingFloatError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCountedCashError))]
    private string _countedCashError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    [NotifyPropertyChangedFor(nameof(HasNoOperations))]
    [NotifyPropertyChangedFor(nameof(HasPendingDispatches))]
    [NotifyPropertyChangedFor(nameof(PendingDispatchesNoticeText))]
    [NotifyPropertyChangedFor(nameof(HasCashRefunds))]
    [NotifyPropertyChangedFor(nameof(HasStoreCreditSales))]
    [NotifyPropertyChangedFor(nameof(OpeningFloatFormatted))]
    [NotifyPropertyChangedFor(nameof(CashSalesFormatted))]
    [NotifyPropertyChangedFor(nameof(CashCreditPaymentsFormatted))]
    [NotifyPropertyChangedFor(nameof(CashRefundsFormatted))]
    [NotifyPropertyChangedFor(nameof(TransferFormatted))]
    [NotifyPropertyChangedFor(nameof(CardFormatted))]
    [NotifyPropertyChangedFor(nameof(AddiFormatted))]
    [NotifyPropertyChangedFor(nameof(SistecreditoFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalDigitalFormatted))]
    [NotifyPropertyChangedFor(nameof(StoreCreditSalesFormatted))]
    [NotifyPropertyChangedFor(nameof(OperationsSummaryText))]
    [NotifyPropertyChangedFor(nameof(ExpectedCashAmount))]
    [NotifyPropertyChangedFor(nameof(ExpectedCashFormatted))]
    [NotifyPropertyChangedFor(nameof(LiveDifferenceFormatted))]
    [NotifyPropertyChangedFor(nameof(LiveDifferenceLabel))]
    [NotifyPropertyChangedFor(nameof(LiveDifferenceTone))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    private CashClosureSummaryDto? _preview;

    /// <summary>Gets the persisted closure snapshot after a successful confirmation.</summary>
    public CashClosureSummaryDto? SavedClosure { get; private set; }

    /// <summary>Gets selectable employees when an administrator is performing a closure.</summary>
    public ObservableCollection<EmployeeFilterOption> Employees { get; } = new();

    /// <summary>Raised when the modal should close (true = saved, false = cancelled).</summary>
    public event Action<bool>? RequestClose;

    public string Title => "Cierre de caja por turno";

    public string Subtitle => CanSelectEmployee
        ? "Verifica el efectivo contado y los medios digitales del empleado antes de cerrar el turno"
        : $"Cuadre de tu turno actual ({_authService?.CurrentUser?.DisplayName ?? "Empleado"} · {_authService?.CurrentUser?.ShortGuid ?? "-"})";

    public bool HasPrinterService => _printerService != null;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasOpeningFloatError => !string.IsNullOrWhiteSpace(OpeningFloatError);
    public bool HasCountedCashError => !string.IsNullOrWhiteSpace(CountedCashError);
    public bool HasPreview => Preview != null;
    public bool HasNoOperations => Preview != null && !Preview.HasOperations;
    public bool HasPendingDispatches => Preview?.HasPendingDispatches == true;
    public string PendingDispatchesNoticeText => Preview is { PendingDispatchesCount: > 0 } p
        ? (p.PendingDispatchesCount == 1
            ? "Hay 1 envío pendiente de cobro excluido de este cierre; se conciliará cuando se registre el cobro."
            : $"Hay {p.PendingDispatchesCount} envíos pendientes de cobro excluidos de este cierre; se conciliarán cuando se registre el cobro.")
        : string.Empty;
    public bool HasCashRefunds => Preview != null && Preview.CashRefundsAmount > 0m;
    public bool HasStoreCreditSales => Preview != null && Preview.StoreCreditSalesAmount > 0m;

    public string PeriodRangeDisplay => PeriodStart.Date == PeriodEnd.Date
        ? $"{PeriodStart.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} a {PeriodEnd.ToString("HH:mm", CultureInfo.InvariantCulture)}"
        : $"{PeriodStart.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} a {PeriodEnd.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}";

    public decimal ExpectedCashAmount => Preview == null
        ? 0m
        : _parsedOpeningFloat + Preview.CashSalesAmount + Preview.CashCreditPaymentsAmount - Preview.CashRefundsAmount;

    public string OpeningFloatFormatted => CurrencyFormatter.Format(_parsedOpeningFloat, CurrencyCode);
    public string ExpectedCashFormatted => CurrencyFormatter.Format(ExpectedCashAmount, CurrencyCode);
    public string CashSalesFormatted => CurrencyFormatter.Format(Preview?.CashSalesAmount ?? 0m, CurrencyCode);
    public string CashCreditPaymentsFormatted => CurrencyFormatter.Format(Preview?.CashCreditPaymentsAmount ?? 0m, CurrencyCode);
    public string CashRefundsFormatted => Preview != null && Preview.CashRefundsAmount > 0m
        ? $"-{CurrencyFormatter.Format(Preview.CashRefundsAmount, CurrencyCode)}"
        : CurrencyFormatter.Format(0m, CurrencyCode);

    public string TransferFormatted => CurrencyFormatter.Format(Preview?.TransferAmount ?? 0m, CurrencyCode);
    public string CardFormatted => CurrencyFormatter.Format(Preview?.CardAmount ?? 0m, CurrencyCode);
    public string AddiFormatted => CurrencyFormatter.Format(Preview?.AddiAmount ?? 0m, CurrencyCode);
    public string SistecreditoFormatted => CurrencyFormatter.Format(Preview?.SistecreditoAmount ?? 0m, CurrencyCode);
    public string TotalDigitalFormatted => CurrencyFormatter.Format(Preview?.TotalDigitalAmount ?? 0m, CurrencyCode);
    public string StoreCreditSalesFormatted => CurrencyFormatter.Format(Preview?.StoreCreditSalesAmount ?? 0m, CurrencyCode);

    public string OperationsSummaryText => Preview == null
        ? string.Empty
        : $"{Preview.SalesCount} venta(s) confirmada(s) · {Preview.CreditPaymentsCount} abono(s) de cartera";

    public string LiveDifferenceFormatted
    {
        get
        {
            if (!_parsedCountedCash.HasValue || Preview == null)
                return "Pendiente de conteo";

            var diff = _parsedCountedCash.Value - ExpectedCashAmount;
            return diff > 0m
                ? $"+{CurrencyFormatter.Format(diff, CurrencyCode)}"
                : CurrencyFormatter.Format(diff, CurrencyCode);
        }
    }

    public string LiveDifferenceLabel
    {
        get
        {
            if (!_parsedCountedCash.HasValue || Preview == null)
                return "Sin contar";

            var diff = _parsedCountedCash.Value - ExpectedCashAmount;
            return diff == 0m ? "Cuadrado" : (diff > 0m ? "Sobrante" : "Faltante");
        }
    }

    public string LiveDifferenceTone
    {
        get
        {
            if (!_parsedCountedCash.HasValue || Preview == null)
                return "Pending";

            var diff = _parsedCountedCash.Value - ExpectedCashAmount;
            return diff == 0m ? "Balanced" : (diff > 0m ? "Surplus" : "Shortage");
        }
    }

    public bool CanSubmit =>
        !IsLoading
        && Preview != null
        && !HasOpeningFloatError
        && !HasCountedCashError
        && _parsedCountedCash.HasValue;

    /// <summary>Initializes a new instance of <see cref="CashClosureFormViewModel"/> and computes the initial shift preview.</summary>
    public CashClosureFormViewModel(
        ICashClosureService cashClosureService,
        IAuthService? authService = null,
        IUserService? userService = null,
        ISettingsService? settingsService = null,
        IPrinterService? printerService = null,
        Guid? initialEmployeeGuid = null)
    {
        _cashClosureService = cashClosureService ?? throw new ArgumentNullException(nameof(cashClosureService));
        _authService = authService;
        _userService = userService;
        _settingsService = settingsService;
        _printerService = printerService;

        if (_settingsService != null)
            CurrencyCode = CurrencyFormatter.NormalizeCurrencyCode(_settingsService.GetSettings().CurrencyCode);

        PrintTicketAfterSave = _printerService != null;

        _isInitializing = true;
        try
        {
            PopulateEmployees(initialEmployeeGuid);
        }
        finally
        {
            _isInitializing = false;
        }

        RefreshPreview();
    }

    partial void OnSelectedEmployeeChanged(EmployeeFilterOption? value)
    {
        if (!_isInitializing)
            RefreshPreview();
    }

    partial void OnOpeningFloatTextChanged(string value)
    {
        ValidateOpeningFloat();
        NotifyLiveCashChanged();
    }

    partial void OnCountedCashTextChanged(string value)
    {
        ValidateCountedCash();
        NotifyLiveCashChanged();
    }

    /// <summary>Recalculates the shift window and live payment totals up to the current timestamp.</summary>
    [RelayCommand]
    public void RefreshPreview()
    {
        ErrorMessage = string.Empty;
        IsLoading = true;
        try
        {
            ValidateOpeningFloat();
            var employeeGuid = SelectedEmployee?.UserGuid ?? _authService?.CurrentUser?.UserGuid;
            var now = DateTime.Now;
            var suggestedStart = _cashClosureService.GetSuggestedPeriodStart(employeeGuid, now);
            PeriodStart = suggestedStart;
            PeriodEnd = now;

            Preview = _cashClosureService.PreviewClosure(new CashClosurePreviewRequest(
                EmployeeGuid: employeeGuid,
                PeriodStart: PeriodStart,
                PeriodEnd: PeriodEnd,
                OpeningFloat: _parsedOpeningFloat,
                CountedCash: _parsedCountedCash));

            if (!string.IsNullOrWhiteSpace(Preview.CurrencyCode))
                CurrencyCode = Preview.CurrencyCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Preview = null;
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
            NotifyLiveCashChanged();
        }
    }

    /// <summary>Validates inputs, persists the shift cash closure, and optionally opens the 80 mm ticket preview.</summary>
    [RelayCommand]
    public void ConfirmClosure()
    {
        ErrorMessage = string.Empty;
        ValidateOpeningFloat();
        ValidateCountedCash(requireValue: true);
        NotifyLiveCashChanged();

        if (!CanSubmit)
            return;

        IsLoading = true;
        try
        {
            var employeeGuid = SelectedEmployee?.UserGuid ?? _authService?.CurrentUser?.UserGuid;
            SavedClosure = _cashClosureService.RegisterClosure(new RegisterCashClosureRequest(
                EmployeeGuid: employeeGuid,
                PeriodStart: PeriodStart,
                PeriodEnd: PeriodEnd,
                OpeningFloat: _parsedOpeningFloat,
                CountedCash: _parsedCountedCash!.Value,
                Notes: Notes));

            if (PrintTicketAfterSave && _printerService != null)
            {
                try
                {
                    _printerService.PrintCashClosureTicket(SavedClosure);
                }
                catch (Exception)
                {
                    // Printing failure must never roll back an already persisted cash closure.
                }
            }

            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(CanSubmit));
        }
    }

    /// <summary>Closes the modal without saving.</summary>
    [RelayCommand]
    public void Cancel() => RequestClose?.Invoke(false);

    private void PopulateEmployees(Guid? initialEmployeeGuid)
    {
        Employees.Clear();
        var currentUser = _authService?.CurrentUser;
        var isAdmin = currentUser != null && RolePermissions.CanViewAllEmployeeActivity(currentUser.Role);

        if (isAdmin && _userService != null)
        {
            try
            {
                foreach (var user in _userService.GetUsers())
                {
                    Employees.Add(new EmployeeFilterOption(user.UserGuid, $"{user.DisplayName} ({user.ShortGuid})"));
                }
            }
            catch (InvalidOperationException)
            {
                // Fallback to current user below.
            }
        }

        if (Employees.Count == 0 && currentUser != null)
        {
            Employees.Add(new EmployeeFilterOption(currentUser.UserGuid, $"{currentUser.DisplayName} ({currentUser.ShortGuid})"));
        }

        CanSelectEmployee = isAdmin && Employees.Count > 1;
        var preferredGuid = initialEmployeeGuid ?? currentUser?.UserGuid;
        SelectedEmployee = preferredGuid.HasValue
            ? Employees.FirstOrDefault(e => e.UserGuid == preferredGuid.Value) ?? Employees.FirstOrDefault()
            : Employees.FirstOrDefault();
    }

    private void ValidateOpeningFloat()
    {
        var raw = (OpeningFloatText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            _parsedOpeningFloat = 0m;
            OpeningFloatError = string.Empty;
            return;
        }

        if (!MonetaryInputParser.TryParseNonNegative(raw, CurrencyCode, out var amount))
        {
            _parsedOpeningFloat = 0m;
            OpeningFloatError = "Ingresa un monto numérico válido mayor o igual a 0.";
            return;
        }

        _parsedOpeningFloat = amount;
        OpeningFloatError = string.Empty;
    }

    private void ValidateCountedCash(bool requireValue = false)
    {
        var raw = (CountedCashText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            _parsedCountedCash = null;
            CountedCashError = requireValue ? "Ingresa el efectivo físico contado en caja." : string.Empty;
            return;
        }

        if (!MonetaryInputParser.TryParseNonNegative(raw, CurrencyCode, out var amount))
        {
            _parsedCountedCash = null;
            CountedCashError = "Ingresa un monto numérico válido mayor o igual a 0.";
            return;
        }

        _parsedCountedCash = amount;
        CountedCashError = string.Empty;
    }

    private void NotifyLiveCashChanged()
    {
        OnPropertyChanged(nameof(OpeningFloatFormatted));
        OnPropertyChanged(nameof(ExpectedCashAmount));
        OnPropertyChanged(nameof(ExpectedCashFormatted));
        OnPropertyChanged(nameof(LiveDifferenceFormatted));
        OnPropertyChanged(nameof(LiveDifferenceLabel));
        OnPropertyChanged(nameof(LiveDifferenceTone));
        OnPropertyChanged(nameof(CanSubmit));
    }
}
