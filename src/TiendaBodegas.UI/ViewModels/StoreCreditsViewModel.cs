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
/// Filter option pairing an optional <see cref="StoreCreditStatus"/> (or active/overdue/partial bucket) with its Spanish label.
/// </summary>
public sealed record StoreCreditStatusFilterOption(
    StoreCreditStatus? Status,
    string Label,
    bool OverdueOnly = false,
    bool ActiveOnly = false,
    bool PartiallyPaidOnly = false);

/// <summary>
/// Display option for selecting how an overpayment beyond the remaining credit balance should be handled.
/// </summary>
public sealed record OverpaymentHandlingOption(OverpaymentHandlingMode Mode, string Label);

/// <summary>
/// Summary of the most recently recorded installment or settlement for immediate visual confirmation.
/// </summary>
public sealed record RecentPaymentConfirmationDto(
    int CreditId,
    string CreditFolio,
    string CustomerName,
    string AmountFormatted,
    string PaymentMethodLabel,
    string NewBalanceFormatted,
    string TimestampShort,
    bool IsSettlement,
    string ReceiptCode);

/// <summary>
/// ViewModel for the dedicated Cartera (Crédito propio) section separating active receivables
/// from liquidated/cancelled history, settlement receipts, customer credit balances, compensating reversals, and financial audit logs.
/// </summary>
public partial class StoreCreditsViewModel : ObservableObject
{
    private readonly IStoreCreditService _storeCreditService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService? _settingsService;
    private readonly IAuthService? _authService;
    private readonly IPrinterService? _printerService;
    private readonly ICatalogService? _catalogService;
    private readonly IInventoryService? _inventoryService;
    private readonly List<StoreCreditAccountDto> _allAccounts = new();
    private bool _isUpdatingFilters;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActivePortfolioFilter))]
    [NotifyPropertyChangedFor(nameof(IsPartiallyPaidFilter))]
    [NotifyPropertyChangedFor(nameof(IsOverdueFilter))]
    [NotifyPropertyChangedFor(nameof(IsSettledHistoryFilter))]
    [NotifyPropertyChangedFor(nameof(IsCancelledFilter))]
    [NotifyPropertyChangedFor(nameof(IsFullHistoryFilter))]
    [NotifyPropertyChangedFor(nameof(EmptyListTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyListSubtitle))]
    private StoreCreditStatusFilterOption? _selectedStatusFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAccount))]
    [NotifyPropertyChangedFor(nameof(HasNoSelectedAccount))]
    [NotifyPropertyChangedFor(nameof(CanReceivePayment))]
    [NotifyPropertyChangedFor(nameof(CanCancelSelected))]
    [NotifyPropertyChangedFor(nameof(IsSelectedSettled))]
    [NotifyPropertyChangedFor(nameof(CanPrintSelectedReceipt))]
    [NotifyPropertyChangedFor(nameof(SelectedOriginalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedPaidFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedRemainingFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedCustomerCreditBalanceFormatted))]
    [NotifyPropertyChangedFor(nameof(HasSelectedCustomerCreditBalance))]
    private StoreCreditAccountDto? _selectedAccount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPrintSelectedReceipt))]
    private StoreCreditSettlementReceiptDto? _selectedSettlementReceipt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastSettlementReceipt))]
    [NotifyPropertyChangedFor(nameof(LastSettlementBannerText))]
    private StoreCreditSettlementReceiptDto? _lastSettlementReceipt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentPaymentConfirmation))]
    private RecentPaymentConfirmationDto? _recentPaymentConfirmation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalReceivableFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalCollectedFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalHistoricalGrantedFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalHistoricalRecoveredFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalCustomerCreditBalanceFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedOriginalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedPaidFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedRemainingFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedCustomerCreditBalanceFormatted))]
    [NotifyPropertyChangedFor(nameof(ManualInstallmentPreviewText))]
    [NotifyPropertyChangedFor(nameof(ManualAmountPlaceholder))]
    private string _currencyCode = "USD";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveCreditsSubtitle))]
    private int _openAccountsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverdueAccounts))]
    [NotifyPropertyChangedFor(nameof(OverdueBadgeText))]
    private int _overdueAccountsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveCreditsSubtitle))]
    private int _partiallyPaidAccountsCount;

    [ObservableProperty]
    private int _paidAccountsCount;

    [ObservableProperty]
    private int _cancelledAccountsCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalReceivableFormatted))]
    private decimal _totalReceivableBalance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalCollectedFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalHistoricalRecoveredFormatted))]
    private decimal _totalCollectedAmount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHistoricalGrantedFormatted))]
    private decimal _totalHistoricalGrantedAmount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalCustomerCreditBalanceFormatted))]
    [NotifyPropertyChangedFor(nameof(HasTotalCustomerCreditBalance))]
    private decimal _totalCustomerCreditBalance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancelSelected))]
    [NotifyPropertyChangedFor(nameof(CanReversePayments))]
    private bool _canCancelCredits = true;

    [ObservableProperty]
    private string _paymentAmountText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPaymentReference))]
    [NotifyPropertyChangedFor(nameof(PaymentReferenceLabel))]
    [NotifyPropertyChangedFor(nameof(PaymentReferencePlaceholder))]
    private PaymentMethodType _selectedInstallmentMethod = PaymentMethodType.Cash;

    [ObservableProperty]
    private OverpaymentHandlingMode _selectedOverpaymentMode = OverpaymentHandlingMode.Reject;

    [ObservableProperty]
    private string _paymentReferenceText = string.Empty;

    [ObservableProperty]
    private string _paymentNotesText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCreditBalanceRefundReference))]
    [NotifyPropertyChangedFor(nameof(CreditBalanceRefundReferencePlaceholder))]
    private PaymentMethodType _selectedCreditBalanceRefundMethod = PaymentMethodType.Cash;

    [ObservableProperty]
    private string _creditBalanceRefundReferenceText = string.Empty;

    [ObservableProperty]
    private StoreCreditAccountDto? _selectedTargetCreditForBalance;

    [ObservableProperty]
    private string _reversalReasonText = string.Empty;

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

    /// <summary>Raised whenever a payment or settlement confirmation card appears so the view can animate feedback.</summary>
    public event Action? PaymentConfirmedVisualRequested;

    /// <summary>Gets the filtered collection of store credit accounts.</summary>
    public ObservableCollection<StoreCreditAccountDto> Accounts { get; } = new();

    /// <summary>Gets the chronological installment and compensating history for the currently selected account.</summary>
    public ObservableCollection<StoreCreditPaymentDto> SelectedPayments { get; } = new();

    /// <summary>Gets the persisted financial audit entries for the currently selected account.</summary>
    public ObservableCollection<StoreCreditAuditEntryDto> SelectedAuditEntries { get; } = new();

    /// <summary>Gets active open accounts eligible to receive a customer's credit balance transfer.</summary>
    public ObservableCollection<StoreCreditAccountDto> AvailableTargetCreditsForBalance { get; } = new();

    /// <summary>Gets selectable portfolio and history filter options (defaults to Cartera activa).</summary>
    public IReadOnlyList<StoreCreditStatusFilterOption> StatusFilters { get; } =
    [
        new StoreCreditStatusFilterOption(null, "Cartera activa", ActiveOnly: true),
        new StoreCreditStatusFilterOption(null, "Parciales", PartiallyPaidOnly: true),
        new StoreCreditStatusFilterOption(null, "Vencidos", OverdueOnly: true),
        new StoreCreditStatusFilterOption(StoreCreditStatus.Paid, "Liquidados"),
        new StoreCreditStatusFilterOption(StoreCreditStatus.Cancelled, "Anulados"),
        new StoreCreditStatusFilterOption(null, "Historial completo")
    ];

    /// <summary>Gets enabled payment methods valid for collecting an installment (never StoreCredit).</summary>
    public ObservableCollection<PaymentMethodOption> InstallmentPaymentMethods { get; } = new();

    /// <summary>Gets explicit policies for handling payments exceeding the remaining balance.</summary>
    public IReadOnlyList<OverpaymentHandlingOption> OverpaymentOptions { get; } =
    [
        new OverpaymentHandlingOption(OverpaymentHandlingMode.Reject, "Rechazar excedente (estricto)"),
        new OverpaymentHandlingOption(OverpaymentHandlingMode.ReturnChange, "Devolver excedente como cambio"),
        new OverpaymentHandlingOption(OverpaymentHandlingMode.CreditBalance, "Dejar excedente como saldo a favor")
    ];

    /// <summary>Gets selectable customer identity document types (CC and PPT).</summary>
    public IReadOnlyList<CustomerDocumentTypeOption> DocumentTypes { get; } =
        CustomerDocumentPickerHelper.CreateOptions();

    public int ManualDocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedManualDocumentType);
    public string ManualDocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedManualDocumentType);

    public IReadOnlyList<InstallmentFrequencyOption> InstallmentFrequencies { get; } =
        InstallmentPickerHelper.CreateFrequencyOptions();

    public ObservableCollection<InstallmentCountOption> ManualInstallmentCountOptions { get; } = new();

    public string ManualAmountPlaceholder => string.Equals(CurrencyCode, "COP", StringComparison.OrdinalIgnoreCase)
        ? "Mín. 300.000"
        : "Ej. 300.000";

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

    // Reference input is shown only for non-cash methods (Transfer / Card), never for Cash.
    public bool ShowPaymentReference => SelectedInstallmentMethod != PaymentMethodType.Cash;

    public string PaymentReferenceLabel => SelectedInstallmentMethod == PaymentMethodType.Transfer
        ? "Comprobante / Referencia (Nequi, Bancolombia, Daviplata)"
        : "Nro. de voucher / aprobación (opcional)";

    public string PaymentReferencePlaceholder => SelectedInstallmentMethod == PaymentMethodType.Transfer
        ? "Ej. Nequi #8841 · Bre-B · Daviplata"
        : "Ej. Voucher datáfono #4520";

    public bool ShowCreditBalanceRefundReference => SelectedCreditBalanceRefundMethod != PaymentMethodType.Cash;

    public string CreditBalanceRefundReferencePlaceholder => SelectedCreditBalanceRefundMethod == PaymentMethodType.Transfer
        ? "Ej. Nequi #8841 · Cuenta destino"
        : "Ej. Voucher reverso #4520";

    public bool IsActivePortfolioFilter => SelectedStatusFilter?.ActiveOnly == true;
    public bool IsPartiallyPaidFilter => SelectedStatusFilter?.PartiallyPaidOnly == true;
    public bool IsOverdueFilter => SelectedStatusFilter?.OverdueOnly == true;
    public bool IsSettledHistoryFilter => SelectedStatusFilter?.Status == StoreCreditStatus.Paid;
    public bool IsCancelledFilter => SelectedStatusFilter?.Status == StoreCreditStatus.Cancelled;
    public bool IsFullHistoryFilter => SelectedStatusFilter is { Status: null, ActiveOnly: false, OverdueOnly: false, PartiallyPaidOnly: false };

    public bool HasNoAccounts => Accounts.Count == 0;
    public bool HasSelectedAccount => SelectedAccount != null;
    public bool HasNoSelectedAccount => SelectedAccount == null;
    public bool HasNoSelectedPayments => SelectedPayments.Count == 0;
    public bool HasSelectedAuditEntries => SelectedAuditEntries.Count > 0;
    public bool HasAvailableTargetCreditsForBalance => AvailableTargetCreditsForBalance.Count > 0;
    public bool CanReceivePayment => SelectedAccount is { IsOpen: true };
    public bool IsSelectedSettled => SelectedAccount is { IsSettled: true };
    public bool CanCancelSelected => CanCancelCredits && SelectedAccount is { IsOpen: true };
    public bool CanReversePayments => CanCancelCredits;
    public bool CanPrintSelectedReceipt => SelectedSettlementReceipt != null;
    public bool HasLastSettlementReceipt => LastSettlementReceipt != null;
    public bool HasRecentPaymentConfirmation => RecentPaymentConfirmation != null;
    public bool HasOverdueAccounts => OverdueAccountsCount > 0;
    public bool HasTotalCustomerCreditBalance => TotalCustomerCreditBalance > 0m;
    public bool HasSelectedCustomerCreditBalance => SelectedAccount is { HasCustomerCreditBalance: true };

    public string LastSettlementBannerText => LastSettlementReceipt == null
        ? string.Empty
        : $"Crédito {LastSettlementReceipt.CreditFolio} ({LastSettlementReceipt.CustomerName}) liquidado el {LastSettlementReceipt.SettledAtShort}. Comprobante {LastSettlementReceipt.ReceiptCode} listo para imprimir.";

    public string EmptyListTitle => IsActivePortfolioFilter
        ? "No hay créditos activos con saldo pendiente."
        : "No hay cuentas de crédito propio con estos filtros.";

    public string EmptyListSubtitle => IsActivePortfolioFilter
        ? "Los créditos liquidados pasan automáticamente a Liquidados e Historial completo."
        : "Cuando registres una venta, envío o saldo manual a Crédito propio, aparecerá aquí.";

    public string ActiveCreditsSubtitle => PartiallyPaidAccountsCount > 0
        ? $"{PartiallyPaidAccountsCount} con abono parcial"
        : "Cuentas abiertas por cobrar";

    public string OverdueBadgeText => OverdueAccountsCount == 1
        ? "1 vencido"
        : $"{OverdueAccountsCount} vencidos";

    public string ToggleManualFormButtonText => IsManualCreditFormOpen ? "Ocultar formulario" : "+ Registrar crédito manual";

    public string TotalReceivableFormatted => CurrencyFormatter.Format(TotalReceivableBalance, CurrencyCode);
    public string TotalCollectedFormatted => CurrencyFormatter.Format(TotalCollectedAmount, CurrencyCode);
    public string TotalHistoricalGrantedFormatted => CurrencyFormatter.Format(TotalHistoricalGrantedAmount, CurrencyCode);
    public string TotalHistoricalRecoveredFormatted => CurrencyFormatter.Format(TotalCollectedAmount, CurrencyCode);
    public string TotalCustomerCreditBalanceFormatted => CurrencyFormatter.Format(TotalCustomerCreditBalance, CurrencyCode);

    public string SelectedOriginalFormatted => SelectedAccount == null
        ? "-"
        : CurrencyFormatter.Format(SelectedAccount.OriginalAmount, CurrencyCode);

    public string SelectedPaidFormatted => SelectedAccount == null
        ? "-"
        : CurrencyFormatter.Format(SelectedAccount.PaidAmount, CurrencyCode);

    public string SelectedRemainingFormatted => SelectedAccount == null
        ? "-"
        : CurrencyFormatter.Format(SelectedAccount.RemainingBalance, CurrencyCode);

    public string SelectedCustomerCreditBalanceFormatted => SelectedAccount == null
        ? "-"
        : CurrencyFormatter.Format(SelectedAccount.CustomerCreditBalance, CurrencyCode);

    /// <summary>Initializes a new instance of <see cref="StoreCreditsViewModel"/>.</summary>
    public StoreCreditsViewModel(
        IStoreCreditService storeCreditService,
        IDialogService dialogService,
        ISettingsService? settingsService = null,
        IAuthService? authService = null,
        IPrinterService? printerService = null,
        ICatalogService? catalogService = null,
        IInventoryService? inventoryService = null)
    {
        _storeCreditService = storeCreditService;
        _dialogService = dialogService;
        _settingsService = settingsService;
        _authService = authService;
        _printerService = printerService;
        _catalogService = catalogService;
        _inventoryService = inventoryService;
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
                RefreshInstallmentPaymentMethods(s);
                if (changed)
                    LoadData();
            };
        }

        RefreshInstallmentPaymentMethods();
        LoadData();
    }

    /// <summary>Reloads store credit accounts, separated active/historical KPI totals, and selected account history.</summary>
    public void LoadData()
    {
        if (_settingsService != null)
        {
            var settings = _settingsService.GetSettings();
            CurrencyCode = settings.CurrencyCode;
            RefreshInstallmentPaymentMethods(settings);
        }
        else
        {
            RefreshInstallmentPaymentMethods();
        }

        CanCancelCredits = RolePermissions.IsAuthorized(_authService, RolePermissions.CanCancelStoreCredit);

        var all = _storeCreditService.GetAccounts();
        _allAccounts.Clear();
        _allAccounts.AddRange(all);

        var openAccounts = _allAccounts.Where(a => a.Status == StoreCreditStatus.Open).ToList();
        var nonCancelledAccounts = _allAccounts.Where(a => a.Status != StoreCreditStatus.Cancelled).ToList();

        OpenAccountsCount = openAccounts.Count;
        OverdueAccountsCount = openAccounts.Count(a => a.IsOverdue);
        PartiallyPaidAccountsCount = openAccounts.Count(a => a.PaidAmount > 0m && a.RemainingBalance > 0m);
        PaidAccountsCount = _allAccounts.Count(a => a.Status == StoreCreditStatus.Paid);
        CancelledAccountsCount = _allAccounts.Count(a => a.Status == StoreCreditStatus.Cancelled);
        TotalReceivableBalance = openAccounts.Sum(a => a.RemainingBalance);
        TotalCollectedAmount = nonCancelledAccounts.Sum(a => a.PaidAmount);
        TotalHistoricalGrantedAmount = nonCancelledAccounts.Sum(a => a.OriginalAmount);
        TotalCustomerCreditBalance = nonCancelledAccounts.Sum(a => a.CustomerCreditBalance);

        ApplyFilters();
    }

    private void ApplyFilters()
    {
        IEnumerable<StoreCreditAccountDto> query = _allAccounts;

        if (SelectedStatusFilter?.OverdueOnly == true)
            query = query.Where(a => a.IsOverdue);
        else if (SelectedStatusFilter?.PartiallyPaidOnly == true)
            query = query.Where(a => a.Status == StoreCreditStatus.Open && a.PaidAmount > 0m && a.RemainingBalance > 0m);
        else if (SelectedStatusFilter?.ActiveOnly == true)
            query = query.Where(a => a.Status == StoreCreditStatus.Open);
        else if (SelectedStatusFilter?.Status.HasValue == true)
            query = query.Where(a => a.Status == SelectedStatusFilter.Status.Value);

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var term = SearchText.Trim();
            query = query.Where(a =>
                a.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.CustomerDocument.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.CustomerPhone.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.ProductSummary.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.Notes.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.FolioCode.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        var previousId = SelectedAccount?.Id;
        Accounts.Clear();
        foreach (var account in query)
            Accounts.Add(account);

        SelectedAccount = previousId.HasValue
            ? Accounts.FirstOrDefault(a => a.Id == previousId.Value) ?? Accounts.FirstOrDefault()
            : Accounts.FirstOrDefault();

        LoadSelectedAccountDetails();
        OnPropertyChanged(nameof(HasNoAccounts));
    }

    [RelayCommand]
    public void ShowActivePortfolio() => SelectedStatusFilter = StatusFilters[0];

    [RelayCommand]
    public void ShowPartiallyPaid() => SelectedStatusFilter = StatusFilters[1];

    [RelayCommand]
    public void ShowOverdueCredits() => SelectedStatusFilter = StatusFilters[2];

    [RelayCommand]
    public void ShowSettledHistory() => SelectedStatusFilter = StatusFilters[3];

    [RelayCommand]
    public void ShowCancelledHistory() => SelectedStatusFilter = StatusFilters[4];

    [RelayCommand]
    public void ShowFullHistory() => SelectedStatusFilter = StatusFilters[5];

    /// <summary>Opens the dedicated modal window for registering a standalone manual store credit.</summary>
    [RelayCommand]
    public void OpenManualCreditWindow()
    {
        ClearStatus();
        var catalogProducts = _catalogService?.GetAllProducts();
        var stockByProductId = _inventoryService?
            .GetProductStockSummary()
            .ToDictionary(s => s.ProductId, s => s.TotalStock);
        var formVm = new ManualStoreCreditFormViewModel(_storeCreditService, CurrencyCode, catalogProducts, stockByProductId);
        if (!_dialogService.ShowManualStoreCreditForm(formVm) || formVm.CreatedAccount == null)
            return;

        var created = formVm.CreatedAccount;
        LoadData();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == created.Id) ?? SelectedAccount;
        CreditsChanged?.Invoke();
        SetSuccessStatus($"Crédito {created.FolioCode} registrado para {created.CustomerName} ({created.InstallmentPlanLabel}).");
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
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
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

    /// <summary>Records an installment or final settlement against the currently selected store credit account.</summary>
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
            var targetFolio = SelectedAccount.FolioCode;
            var customerName = SelectedAccount.CustomerName;
            var resolvedReference = ShowPaymentReference ? PaymentReferenceText : string.Empty;

            var payment = _storeCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                StoreCreditAccountId: targetId,
                Amount: amount,
                PaymentMethod: SelectedInstallmentMethod,
                ReferenceCode: resolvedReference,
                Notes: PaymentNotesText,
                OverpaymentHandling: SelectedOverpaymentMode));

            PaymentAmountText = string.Empty;
            PaymentReferenceText = string.Empty;
            PaymentNotesText = string.Empty;
            SelectedOverpaymentMode = OverpaymentHandlingMode.Reject;

            if (payment.IsSettlement)
                LastSettlementReceipt = _storeCreditService.GetSettlementReceipt(targetId);

            LoadData();
            if (!payment.IsSettlement)
                SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;

            var updatedAccount = _storeCreditService.GetAccounts().FirstOrDefault(a => a.Id == targetId);
            var formattedAmount = CurrencyFormatter.Format(payment.Amount, CurrencyCode);
            var formattedNewBalance = CurrencyFormatter.Format(updatedAccount?.RemainingBalance ?? 0m, CurrencyCode);

            RecentPaymentConfirmation = new RecentPaymentConfirmationDto(
                CreditId: targetId,
                CreditFolio: targetFolio,
                CustomerName: customerName,
                AmountFormatted: formattedAmount,
                PaymentMethodLabel: PaymentMethodCatalog.GetLabel(payment.PaymentMethod),
                NewBalanceFormatted: formattedNewBalance,
                TimestampShort: payment.DateShort,
                IsSettlement: payment.IsSettlement,
                ReceiptCode: payment.ReceiptCode);

            CreditsChanged?.Invoke();
            PaymentConfirmedVisualRequested?.Invoke();

            if (payment.IsSettlement)
            {
                SetSuccessStatus($"Crédito {targetFolio} liquidado con pago final de {formattedAmount} ({customerName}). Pasó al historial de Liquidados.");
            }
            else
            {
                SetSuccessStatus($"Pago de {formattedAmount} registrado en {targetFolio}. Nuevo saldo pendiente: {formattedNewBalance}.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Refunds the full authorized customer credit balance (saldo a favor) on the selected account.</summary>
    [RelayCommand]
    public void RefundSelectedCreditBalance()
    {
        if (SelectedAccount is not { HasCustomerCreditBalance: true })
            return;

        ClearStatus();
        var targetId = SelectedAccount.Id;
        var amount = SelectedAccount.CustomerCreditBalance;
        var formatted = CurrencyFormatter.Format(amount, CurrencyCode);
        var methodLabel = PaymentMethodCatalog.GetLabel(SelectedCreditBalanceRefundMethod);

        if (!_dialogService.Confirm(
            $"Se devolverá el saldo a favor de {formatted} a {SelectedAccount.CustomerName} por {methodLabel} y quedará registrado en auditoría.",
            "¿Devolver saldo a favor?"))
        {
            return;
        }

        try
        {
            var reference = ShowCreditBalanceRefundReference ? CreditBalanceRefundReferenceText : string.Empty;
            _storeCreditService.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
                StoreCreditAccountId: targetId,
                Amount: amount,
                PaymentMethod: SelectedCreditBalanceRefundMethod,
                ReferenceCode: reference));

            CreditBalanceRefundReferenceText = string.Empty;
            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Saldo a favor de {formatted} devuelto al cliente por {methodLabel}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Applies the selected account's customer credit balance atomically toward another open credit.</summary>
    [RelayCommand]
    public void ApplySelectedCreditBalanceToTarget()
    {
        if (SelectedAccount is not { HasCustomerCreditBalance: true } || SelectedTargetCreditForBalance == null)
            return;

        ClearStatus();
        var sourceId = SelectedAccount.Id;
        var target = SelectedTargetCreditForBalance;
        var amountToApply = Math.Min(SelectedAccount.CustomerCreditBalance, target.RemainingBalance);
        var formatted = CurrencyFormatter.Format(amountToApply, CurrencyCode);

        if (!_dialogService.Confirm(
            $"Se aplicarán {formatted} del saldo a favor de {SelectedAccount.FolioCode} al crédito activo {target.FolioCode} ({target.CustomerName}).",
            "¿Aplicar saldo a favor?"))
        {
            return;
        }

        try
        {
            var payment = _storeCreditService.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
                SourceAccountId: sourceId,
                TargetAccountId: target.Id,
                Amount: amountToApply));

            if (payment.IsSettlement)
                LastSettlementReceipt = _storeCreditService.GetSettlementReceipt(target.Id);

            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == sourceId) ?? SelectedAccount;
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Se aplicaron {formatted} de saldo a favor al crédito {target.FolioCode}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Reverses a prior installment via a compensating entry, recalculating balances and reactivating if needed.</summary>
    [RelayCommand]
    public void ReversePayment(StoreCreditPaymentDto? payment)
    {
        if (payment == null || !payment.CanReverse || SelectedAccount == null || !CanReversePayments)
            return;

        ClearStatus();
        var reason = ReversalReasonText.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            SetErrorStatus("Indique el motivo de reversión antes de revertir un abono.");
            return;
        }

        var formattedAmount = CurrencyFormatter.Format(payment.Amount, CurrencyCode);
        if (!_dialogService.Confirm(
            $"Se generará un movimiento compensatorio por -{formattedAmount} sobre {SelectedAccount.FolioCode}. Si el crédito estaba liquidado, se reactivará en cartera activa.",
            "¿Revertir abono registrado?"))
        {
            return;
        }

        try
        {
            var targetId = SelectedAccount.Id;
            var wasSettled = SelectedAccount.IsSettled;
            _storeCreditService.ReversePayment(new ReverseStoreCreditPaymentRequest(
                targetId,
                payment.Id,
                reason));

            ReversalReasonText = string.Empty;
            if (LastSettlementReceipt?.CreditId == targetId)
                LastSettlementReceipt = null;
            if (RecentPaymentConfirmation?.CreditId == targetId)
                RecentPaymentConfirmation = null;

            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
            CreditsChanged?.Invoke();

            SetSuccessStatus(wasSettled
                ? $"Abono #{payment.Id:0000} revertido. El crédito fue reactivado en Cartera activa con el saldo recalculado."
                : $"Abono #{payment.Id:0000} revertido mediante movimiento compensatorio.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    [RelayCommand]
    public void PrintSelectedSettlementReceipt() => PrintReceiptInternal(SelectedSettlementReceipt);

    [RelayCommand]
    public void PrintLastSettlementReceipt() => PrintReceiptInternal(LastSettlementReceipt);

    [RelayCommand]
    public void InspectLastSettledCredit()
    {
        if (LastSettlementReceipt == null)
            return;

        var targetId = LastSettlementReceipt.CreditId;
        ShowSettledHistory();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == targetId) ?? SelectedAccount;
    }

    [RelayCommand]
    public void DismissLastSettlementBanner() => LastSettlementReceipt = null;

    [RelayCommand]
    public void DismissRecentPaymentConfirmation() => RecentPaymentConfirmation = null;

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
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Clears cached credit accounts, active forms, filters, and banners between user sessions.</summary>
    public void ResetSessionState()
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

        _allAccounts.Clear();
        Accounts.Clear();
        SelectedAccount = null;
        SelectedPayments.Clear();
        SelectedAuditEntries.Clear();
        AvailableTargetCreditsForBalance.Clear();
        SelectedTargetCreditForBalance = null;
        SelectedSettlementReceipt = null;
        LastSettlementReceipt = null;
        RecentPaymentConfirmation = null;
        PaymentAmountText = string.Empty;
        PaymentReferenceText = string.Empty;
        PaymentNotesText = string.Empty;
        CreditBalanceRefundReferenceText = string.Empty;
        ReversalReasonText = string.Empty;
        CancelReasonText = string.Empty;
        IsManualCreditFormOpen = false;
        ManualCustomerName = string.Empty;
        ManualCustomerDocument = string.Empty;
        ManualCustomerPhone = string.Empty;
        ManualAmountText = string.Empty;
        ManualProductSummary = string.Empty;
        ManualNotes = string.Empty;
        OnPropertyChanged(nameof(HasNoAccounts));
    }

    /// <summary>Resets search text and returns to the active portfolio view.</summary>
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

        ApplyFilters();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedStatusFilterChanged(StoreCreditStatusFilterOption? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedInstallmentMethodChanged(PaymentMethodType value)
    {
        if (value == PaymentMethodType.Cash)
            PaymentReferenceText = string.Empty;
    }

    partial void OnSelectedCreditBalanceRefundMethodChanged(PaymentMethodType value)
    {
        if (value == PaymentMethodType.Cash)
            CreditBalanceRefundReferenceText = string.Empty;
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
        SelectedOverpaymentMode = OverpaymentHandlingMode.Reject;
        SelectedCreditBalanceRefundMethod = InstallmentPaymentMethods.Count > 0
            ? InstallmentPaymentMethods[0].Method
            : PaymentMethodType.Cash;
        CreditBalanceRefundReferenceText = string.Empty;
        ReversalReasonText = string.Empty;
        CancelReasonText = string.Empty;
        LoadSelectedAccountDetails();
    }

    private void PrintReceiptInternal(StoreCreditSettlementReceiptDto? receipt)
    {
        if (receipt == null)
            return;

        ClearStatus();
        if (_printerService == null)
        {
            SetErrorStatus("El servicio de impresión 80 mm no está disponible en esta sesión.");
            return;
        }

        try
        {
            var printed = _printerService.PrintStoreCreditSettlementReceipt(receipt, currencyCode: CurrencyCode);
            if (printed)
                SetSuccessStatus($"Comprobante de liquidación {receipt.ReceiptCode} enviado a impresión 80 mm.");
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir el comprobante de liquidación: {ex.Message}");
        }
    }

    private void LoadSelectedAccountDetails()
    {
        SelectedPayments.Clear();
        SelectedAuditEntries.Clear();
        AvailableTargetCreditsForBalance.Clear();
        SelectedTargetCreditForBalance = null;
        SelectedSettlementReceipt = null;

        if (SelectedAccount != null)
        {
            foreach (var item in _storeCreditService.GetPayments(SelectedAccount.Id))
                SelectedPayments.Add(item);

            foreach (var audit in _storeCreditService.GetAuditHistory(SelectedAccount.Id))
                SelectedAuditEntries.Add(audit);

            if (SelectedAccount.IsSettled)
                SelectedSettlementReceipt = _storeCreditService.GetSettlementReceipt(SelectedAccount.Id);

            if (SelectedAccount.HasCustomerCreditBalance)
            {
                var openCandidates = _allAccounts
                    .Where(a => a.Status == StoreCreditStatus.Open && a.Id != SelectedAccount.Id)
                    .OrderByDescending(a => string.Equals(a.CustomerDocument, SelectedAccount.CustomerDocument, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(a => string.Equals(a.CustomerName, SelectedAccount.CustomerName, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                foreach (var candidate in openCandidates)
                    AvailableTargetCreditsForBalance.Add(candidate);

                SelectedTargetCreditForBalance = AvailableTargetCreditsForBalance.FirstOrDefault();
            }
        }

        OnPropertyChanged(nameof(HasNoSelectedPayments));
        OnPropertyChanged(nameof(HasSelectedAuditEntries));
        OnPropertyChanged(nameof(HasAvailableTargetCreditsForBalance));
    }

    private void RefreshInstallmentPaymentMethods(AppSettings? settings = null)
    {
        var activeSettings = settings ?? _settingsService?.GetSettings();
        var allowedMethods = PaymentMethodCatalog.InstallmentMethods
            .Where(m => activeSettings == null || activeSettings.IsPaymentMethodEnabled(m))
            .ToList();

        var unchanged = InstallmentPaymentMethods.Count == allowedMethods.Count
            && InstallmentPaymentMethods.Select(o => o.Method).SequenceEqual(allowedMethods);

        if (!unchanged)
        {
            InstallmentPaymentMethods.Clear();
            foreach (var method in allowedMethods)
                InstallmentPaymentMethods.Add(new PaymentMethodOption(method, PaymentMethodCatalog.GetLabel(method)));
        }

        if (allowedMethods.Count > 0)
        {
            if (!allowedMethods.Contains(SelectedInstallmentMethod))
                SelectedInstallmentMethod = allowedMethods[0];

            if (!allowedMethods.Contains(SelectedCreditBalanceRefundMethod))
                SelectedCreditBalanceRefundMethod = allowedMethods[0];
        }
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
