using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Converters;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Filter option pairing an optional <see cref="StoreCreditStatus"/> (or overdue bucket) with its Spanish label.
/// </summary>
public sealed record StoreCreditStatusFilterOption(
    StoreCreditStatus? Status,
    string Label,
    bool OverdueOnly = false);

/// <summary>
/// ViewModel for the dedicated Cartera (Crédito propio) section tracking customer balances,
/// manual credit openings, partial/full installments, and role-gated cancellations.
/// </summary>
public partial class StoreCreditsViewModel : ObservableObject
{
    private readonly IStoreCreditService _storeCreditService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService? _settingsService;
    private readonly IAuthService? _authService;
    private bool _isUpdatingFilters;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private StoreCreditStatusFilterOption? _selectedStatusFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAccount))]
    [NotifyPropertyChangedFor(nameof(HasNoSelectedAccount))]
    [NotifyPropertyChangedFor(nameof(CanReceivePayment))]
    [NotifyPropertyChangedFor(nameof(CanCancelSelected))]
    [NotifyPropertyChangedFor(nameof(SelectedOriginalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedPaidFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedRemainingFormatted))]
    private StoreCreditAccountDto? _selectedAccount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalReceivableFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalCollectedFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedOriginalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedPaidFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedRemainingFormatted))]
    [NotifyPropertyChangedFor(nameof(ManualInstallmentPreviewText))]
    [NotifyPropertyChangedFor(nameof(ManualAmountPlaceholder))]
    private string _currencyCode = "USD";

    [ObservableProperty]
    private int _openAccountsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverdueAccounts))]
    [NotifyPropertyChangedFor(nameof(OverdueBadgeText))]
    private int _overdueAccountsCount;

    [ObservableProperty]
    private int _paidAccountsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalReceivableFormatted))]
    private decimal _totalReceivableBalance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalCollectedFormatted))]
    private decimal _totalCollectedAmount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancelSelected))]
    private bool _canCancelCredits = true;

    [ObservableProperty]
    private string _paymentAmountText = string.Empty;

    [ObservableProperty]
    private PaymentMethodType _selectedInstallmentMethod = PaymentMethodType.Cash;

    [ObservableProperty]
    private string _paymentReferenceText = string.Empty;

    [ObservableProperty]
    private string _paymentNotesText = string.Empty;

    [ObservableProperty]
    private string _cancelReasonText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleManualFormButtonText))]
    private bool _isManualCreditFormOpen;

    [ObservableProperty]
    private string _manualCustomerName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManualDocumentMaxLength))]
    [NotifyPropertyChangedFor(nameof(ManualDocumentPlaceholder))]
    private CustomerDocumentType _selectedManualDocumentType = CustomerDocumentType.Cc;

    [ObservableProperty]
    private string _manualCustomerDocument = string.Empty;

    [ObservableProperty]
    private string _manualCustomerPhone = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManualInstallmentPreviewText))]
    private string _manualAmountText = string.Empty;

    [ObservableProperty]
    private string _manualProductSummary = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManualInstallmentPreviewText))]
    private InstallmentFrequency _selectedManualFrequency = InstallmentFrequency.Monthly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManualInstallmentPreviewText))]
    private int _selectedManualInstallmentCount = 1;

    [ObservableProperty]
    private string _manualNotes = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    /// <summary>Raised whenever credits or installments change so sidebar badges stay synchronized.</summary>
    public event Action? CreditsChanged;

    /// <summary>Gets the filtered collection of store credit accounts.</summary>
    public ObservableCollection<StoreCreditAccountDto> Accounts { get; } = new();

    /// <summary>Gets the chronological installment history for the currently selected account.</summary>
    public ObservableCollection<StoreCreditPaymentDto> SelectedPayments { get; } = new();

    /// <summary>Gets selectable status filter options.</summary>
    public IReadOnlyList<StoreCreditStatusFilterOption> StatusFilters { get; } =
    [
        new StoreCreditStatusFilterOption(null, "Estado: Todos"),
        new StoreCreditStatusFilterOption(StoreCreditStatus.Open, "Pendientes"),
        new StoreCreditStatusFilterOption(null, "Vencidos", OverdueOnly: true),
        new StoreCreditStatusFilterOption(StoreCreditStatus.Paid, "Pagados"),
        new StoreCreditStatusFilterOption(StoreCreditStatus.Cancelled, "Anulados")
    ];

    /// <summary>Gets valid payment methods for collecting an installment (never StoreCredit).</summary>
    public IReadOnlyList<PaymentMethodOption> InstallmentPaymentMethods { get; } = PaymentMethodCatalog.InstallmentMethods
        .Select(m => new PaymentMethodOption(m, PaymentMethodCatalog.GetLabel(m)))
        .ToList();

    /// <summary>Gets selectable customer identity document types (CC and PPT).</summary>
    public IReadOnlyList<CustomerDocumentTypeOption> DocumentTypes { get; } =
        CustomerDocumentPickerHelper.CreateOptions();

    /// <summary>Gets the maximum allowed digit length for <see cref="SelectedManualDocumentType"/>.</summary>
    public int ManualDocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedManualDocumentType);

    /// <summary>Gets the digit range hint matching <see cref="SelectedManualDocumentType"/>.</summary>
    public string ManualDocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedManualDocumentType);

    /// <summary>Gets selectable installment cadences (Mensual up to 12, Quincenal up to 24).</summary>
    public IReadOnlyList<InstallmentFrequencyOption> InstallmentFrequencies { get; } =
        InstallmentPickerHelper.CreateFrequencyOptions();

    /// <summary>Gets selectable installment counts matching <see cref="SelectedManualFrequency"/>.</summary>
    public ObservableCollection<InstallmentCountOption> ManualInstallmentCountOptions { get; } = new();

    /// <summary>Gets the currency-aware placeholder for the manual credit amount input.</summary>
    public string ManualAmountPlaceholder => string.Equals(CurrencyCode, "COP", StringComparison.OrdinalIgnoreCase)
        ? "Mín. 300.000"
        : "Ej. 300.000";

    /// <summary>Gets a live summary of the deferred installment plan and automatic due date.</summary>
    public string ManualInstallmentPreviewText
    {
        get
        {
            var amount = MonetaryInputParser.TryParsePositive(ManualAmountText, CurrencyCode, out var parsed)
                ? parsed
                : 0m;
            return InstallmentPickerHelper.BuildPreviewText(
                amount,
                SelectedManualInstallmentCount,
                SelectedManualFrequency,
                CurrencyCode);
        }
    }

    /// <summary>Gets whether the current filter returned zero credit accounts.</summary>
    public bool HasNoAccounts => Accounts.Count == 0;

    /// <summary>Gets whether an account is currently selected in the inspection panel.</summary>
    public bool HasSelectedAccount => SelectedAccount != null;

    /// <summary>Gets whether no account is currently selected.</summary>
    public bool HasNoSelectedAccount => SelectedAccount == null;

    /// <summary>Gets whether the selected account has no installments recorded yet.</summary>
    public bool HasNoSelectedPayments => SelectedPayments.Count == 0;

    /// <summary>Gets whether an installment can be applied to the selected account.</summary>
    public bool CanReceivePayment => SelectedAccount is { IsOpen: true };

    /// <summary>Gets whether the active user can void the selected open credit account.</summary>
    public bool CanCancelSelected => CanCancelCredits && SelectedAccount is { IsOpen: true };

    /// <summary>Gets whether at least one open credit account is past its due date.</summary>
    public bool HasOverdueAccounts => OverdueAccountsCount > 0;

    /// <summary>Gets a concise overdue indicator badge string.</summary>
    public string OverdueBadgeText => OverdueAccountsCount == 1
        ? "1 crédito vencido"
        : $"{OverdueAccountsCount} créditos vencidos";

    /// <summary>Gets the toggle button label for the manual credit form.</summary>
    public string ToggleManualFormButtonText => IsManualCreditFormOpen ? "Ocultar formulario" : "+ Registrar crédito manual";

    /// <summary>Gets the formatted total open receivable balance.</summary>
    public string TotalReceivableFormatted => CurrencyAmountConverter.Format(TotalReceivableBalance, CurrencyCode);

    /// <summary>Gets the formatted cumulative amount collected across installments.</summary>
    public string TotalCollectedFormatted => CurrencyAmountConverter.Format(TotalCollectedAmount, CurrencyCode);

    /// <summary>Gets the formatted original amount of the selected account.</summary>
    public string SelectedOriginalFormatted => SelectedAccount == null
        ? "-"
        : CurrencyAmountConverter.Format(SelectedAccount.OriginalAmount, CurrencyCode);

    /// <summary>Gets the formatted cumulative paid amount of the selected account.</summary>
    public string SelectedPaidFormatted => SelectedAccount == null
        ? "-"
        : CurrencyAmountConverter.Format(SelectedAccount.PaidAmount, CurrencyCode);

    /// <summary>Gets the formatted remaining balance of the selected account.</summary>
    public string SelectedRemainingFormatted => SelectedAccount == null
        ? "-"
        : CurrencyAmountConverter.Format(SelectedAccount.RemainingBalance, CurrencyCode);

    /// <summary>Initializes a new instance of <see cref="StoreCreditsViewModel"/>.</summary>
    public StoreCreditsViewModel(
        IStoreCreditService storeCreditService,
        IDialogService dialogService,
        ISettingsService? settingsService = null,
        IAuthService? authService = null)
    {
        _storeCreditService = storeCreditService;
        _dialogService = dialogService;
        _settingsService = settingsService;
        _authService = authService;
        _selectedStatusFilter = StatusFilters[0];
        _selectedManualInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            ManualInstallmentCountOptions,
            _selectedManualFrequency,
            _selectedManualInstallmentCount);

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

    /// <summary>Reloads store credit accounts, KPI totals, and selected account installment history.</summary>
    public void LoadData()
    {
        if (_settingsService != null)
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;

        CanCancelCredits = RolePermissions.IsAuthorized(_authService, RolePermissions.CanCancelStoreCredit);

        var summary = _storeCreditService.GetSummary();
        OpenAccountsCount = summary.OpenAccountsCount;
        OverdueAccountsCount = summary.OverdueAccountsCount;
        PaidAccountsCount = summary.PaidAccountsCount;
        TotalReceivableBalance = summary.TotalReceivableBalance;
        TotalCollectedAmount = summary.TotalCollectedAmount;

        var previousId = SelectedAccount?.Id;
        var filtered = _storeCreditService.GetAccounts(new StoreCreditFilter(
            Status: SelectedStatusFilter?.Status,
            OverdueOnly: SelectedStatusFilter?.OverdueOnly == true,
            SearchTerm: SearchText));

        Accounts.Clear();
        foreach (var account in filtered)
            Accounts.Add(account);

        SelectedAccount = previousId.HasValue
            ? Accounts.FirstOrDefault(a => a.Id == previousId.Value) ?? Accounts.FirstOrDefault()
            : Accounts.FirstOrDefault();

        LoadSelectedPayments();
        OnPropertyChanged(nameof(HasNoAccounts));
    }

    /// <summary>Toggles visibility of the manual credit creation panel.</summary>
    [RelayCommand]
    public void ToggleManualCreditForm()
    {
        ClearStatus();
        IsManualCreditFormOpen = !IsManualCreditFormOpen;
    }

    /// <summary>Creates a standalone manual store credit account (for example, migrating existing balances).</summary>
    [RelayCommand]
    public void CreateManualCredit()
    {
        ClearStatus();
        if (string.IsNullOrWhiteSpace(ManualCustomerName))
        {
            SetErrorStatus("Indique el nombre del cliente para abrir el crédito propio.");
            return;
        }

        if (!CustomerDocumentId.TryCreate(SelectedManualDocumentType, ManualCustomerDocument, out var validatedDocument, out var docError))
        {
            SetErrorStatus(docError);
            return;
        }

        if (!MonetaryInputParser.TryParsePositive(ManualAmountText, CurrencyCode, out var amount))
        {
            SetErrorStatus("Ingrese un monto numérico mayor a 0.");
            return;
        }

        if (string.Equals(CurrencyCode, "COP", StringComparison.OrdinalIgnoreCase)
            && amount < StoreCreditAccount.MinimumCopAmount)
        {
            SetErrorStatus("El monto mínimo para crédito propio es de $300.000 COP.");
            return;
        }

        try
        {
            var created = _storeCreditService.CreateManualCredit(new CreateStoreCreditRequest(
                CustomerName: ManualCustomerName,
                OriginalAmount: amount,
                ProductSummary: ManualProductSummary,
                CustomerDocument: validatedDocument.CanonicalValue,
                CustomerPhone: ManualCustomerPhone,
                DueDate: null,
                Notes: ManualNotes,
                InstallmentCount: SelectedManualInstallmentCount,
                InstallmentFrequency: SelectedManualFrequency));

            ManualCustomerName = string.Empty;
            SelectedManualDocumentType = CustomerDocumentType.Cc;
            ManualCustomerDocument = string.Empty;
            ManualCustomerPhone = string.Empty;
            ManualAmountText = string.Empty;
            ManualProductSummary = string.Empty;
            SelectedManualFrequency = InstallmentFrequency.Monthly;
            SelectedManualInstallmentCount = 1;
            ManualNotes = string.Empty;
            IsManualCreditFormOpen = false;

            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == created.Id) ?? SelectedAccount;
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Crédito {created.FolioCode} registrado para {created.CustomerName} ({created.InstallmentPlanLabel}).");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Fills the installment amount box with the selected account's exact remaining balance.</summary>
    [RelayCommand]
    public void FillFullRemainingBalance()
    {
        if (SelectedAccount is not { IsOpen: true })
            return;

        PaymentAmountText = MonetaryInputParser.FormatEditableAmount(SelectedAccount.RemainingBalance, CurrencyCode);
    }

    /// <summary>Records an installment against the currently selected store credit account.</summary>
    [RelayCommand]
    public void RegisterPayment()
    {
        if (SelectedAccount is not { IsOpen: true })
            return;

        ClearStatus();
        if (!MonetaryInputParser.TryParsePositive(PaymentAmountText, CurrencyCode, out var amount))
        {
            SetErrorStatus("Ingrese un monto de abono válido mayor a 0.");
            return;
        }

        try
        {
            var targetId = SelectedAccount.Id;
            var customerName = SelectedAccount.CustomerName;
            var payment = _storeCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                targetId,
                amount,
                SelectedInstallmentMethod,
                PaymentReferenceText,
                PaymentNotesText));

            PaymentAmountText = string.Empty;
            PaymentReferenceText = string.Empty;
            PaymentNotesText = string.Empty;

            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
            CreditsChanged?.Invoke();

            var formatted = CurrencyAmountConverter.Format(payment.Amount, CurrencyCode);
            SetSuccessStatus($"Abono de {formatted} registrado para {customerName} ({payment.PaymentMethodLabel}).");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Voids the currently selected open credit account after administrator confirmation.</summary>
    [RelayCommand]
    public void CancelSelectedCredit()
    {
        if (SelectedAccount is not { IsOpen: true })
            return;

        ClearStatus();
        var reason = CancelReasonText.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            SetErrorStatus("Indique el motivo antes de anular el crédito propio.");
            return;
        }

        if (!_dialogService.Confirm(
            $"Se anulará el crédito {SelectedAccount.FolioCode} de {SelectedAccount.CustomerName} con saldo pendiente de {SelectedRemainingFormatted}.",
            "¿Anular crédito propio?"))
        {
            return;
        }

        try
        {
            var targetId = SelectedAccount.Id;
            var updated = _storeCreditService.CancelCredit(targetId, reason);
            CancelReasonText = string.Empty;
            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Crédito {updated.FolioCode} anulado correctamente.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Resets search text and status filter.</summary>
    [RelayCommand]
    public void ResetFilters()
    {
        ClearStatus();
        _isUpdatingFilters = true;
        try
        {
            SearchText = string.Empty;
            SelectedStatusFilter = StatusFilters[0];
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        LoadData();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_isUpdatingFilters)
            LoadData();
    }

    partial void OnSelectedStatusFilterChanged(StoreCreditStatusFilterOption? value)
    {
        if (!_isUpdatingFilters)
            LoadData();
    }

    partial void OnSelectedManualFrequencyChanged(InstallmentFrequency value)
    {
        SelectedManualInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            ManualInstallmentCountOptions,
            value,
            SelectedManualInstallmentCount);
        OnPropertyChanged(nameof(ManualInstallmentPreviewText));
    }

    partial void OnSelectedAccountChanged(StoreCreditAccountDto? value)
    {
        PaymentAmountText = string.Empty;
        PaymentReferenceText = string.Empty;
        PaymentNotesText = string.Empty;
        CancelReasonText = string.Empty;
        LoadSelectedPayments();
    }

    private void LoadSelectedPayments()
    {
        SelectedPayments.Clear();
        if (SelectedAccount != null)
        {
            foreach (var item in _storeCreditService.GetPayments(SelectedAccount.Id))
                SelectedPayments.Add(item);
        }

        OnPropertyChanged(nameof(HasNoSelectedPayments));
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
