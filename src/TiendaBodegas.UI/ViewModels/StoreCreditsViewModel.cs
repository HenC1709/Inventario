using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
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
public partial class StoreCreditsViewModel : ObservableObject, IDisposable
{
    private readonly IStoreCreditService _storeCreditService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService? _settingsService;
    private readonly IAuthService? _authService;
    private readonly IPrinterService? _printerService;
    private readonly ICatalogService? _catalogService;
    private readonly IInventoryService? _inventoryService;
    private readonly ICustomerCreditService? _customerCreditService;
    private readonly List<StoreCreditAccountDto> _allAccounts = new();
    private bool _isUpdatingFilters;
    private bool _hasLoadedSessionData;
    private bool _disposed;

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
    [NotifyPropertyChangedFor(nameof(SelectedSubtotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedFinancingLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedFinancingAmountFormatted))]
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
    [NotifyPropertyChangedFor(nameof(SelectedSubtotalFormatted))]
    [NotifyPropertyChangedFor(nameof(SelectedFinancingLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedFinancingAmountFormatted))]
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
    [NotifyPropertyChangedFor(nameof(OverdueKpiSubtitle))]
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
    private bool _canCancelCredits;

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

    public IReadOnlyList<InstallmentFrequencyOption> InstallmentFrequencies { get; } =
        InstallmentPickerHelper.CreateFrequencyOptions();

    public ObservableCollection<InstallmentCountOption> ManualInstallmentCountOptions { get; } = new();

    public bool HasOverdueAccounts => OverdueAccountsCount > 0;
    public bool HasTotalCustomerCreditBalance => TotalCustomerCreditBalance > 0m;

    public string ActiveCreditsSubtitle => PartiallyPaidAccountsCount > 0
        ? $"{PartiallyPaidAccountsCount} con abono parcial"
        : "Cuentas abiertas por cobrar";

    public string OverdueBadgeText => OverdueAccountsCount == 1
        ? "1 vencido"
        : $"{OverdueAccountsCount} vencidos";

    public string TotalReceivableFormatted => CurrencyFormatter.Format(TotalReceivableBalance, CurrencyCode);
    public string TotalCollectedFormatted => CurrencyFormatter.Format(TotalCollectedAmount, CurrencyCode);
    public string TotalHistoricalGrantedFormatted => CurrencyFormatter.Format(TotalHistoricalGrantedAmount, CurrencyCode);
    public string TotalHistoricalRecoveredFormatted => CurrencyFormatter.Format(TotalCollectedAmount, CurrencyCode);
    public string TotalCustomerCreditBalanceFormatted => CurrencyFormatter.Format(TotalCustomerCreditBalance, CurrencyCode);

    /// <summary>Initializes a new instance of <see cref="StoreCreditsViewModel"/>.</summary>
    public StoreCreditsViewModel(
        IStoreCreditService storeCreditService,
        IDialogService dialogService,
        ISettingsService? settingsService = null,
        IAuthService? authService = null,
        IPrinterService? printerService = null,
        ICatalogService? catalogService = null,
        IInventoryService? inventoryService = null,
        ICustomerCreditService? customerCreditService = null)
    {
        _storeCreditService = storeCreditService;
        _dialogService = dialogService;
        _settingsService = settingsService;
        _authService = authService;
        _printerService = printerService;
        _catalogService = catalogService;
        _inventoryService = inventoryService;
        _customerCreditService = customerCreditService;
        _selectedStatusFilter = StatusFilters[0];
        _selectedManualInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            ManualInstallmentCountOptions,
            _selectedManualFrequency,
            _selectedManualInstallmentCount);

        if (_settingsService != null)
        {
            CurrencyCode = _settingsService.GetSettings().CurrencyCode;
            _settingsService.SettingsChanged += OnSettingsChanged;
        }

        RefreshInstallmentPaymentMethods();
        LoadData();
    }

    /// <summary>Unsubscribes from external settings change notifications.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_settingsService != null)
            _settingsService.SettingsChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        if (_disposed)
            return;

        var changed = !string.Equals(CurrencyCode, settings.CurrencyCode, StringComparison.OrdinalIgnoreCase);
        CurrencyCode = settings.CurrencyCode;
        RefreshInstallmentPaymentMethods(settings);
        if (changed && _hasLoadedSessionData && IsSessionAuthorized())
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

        if (!IsSessionAuthorized())
        {
            _hasLoadedSessionData = false;
            CanCancelCredits = false;
            IsOwner = false;
            ClearLoadedPortfolioData();
            ClearGovernanceCollections();
            return;
        }

        CanCancelCredits = RolePermissions.IsAuthorized(_authService, RolePermissions.CanCancelStoreCredit);
        IsOwner = RolePermissions.CanViewGlobalCreditFinancials(_authService);
        _hasLoadedSessionData = true;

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

        // Enforce owner-exclusive visibility of store-wide financial totals in state, not merely in XAML.
        if (IsOwner)
        {
            TotalReceivableBalance = openAccounts.Sum(a => a.RemainingBalance);
            TotalCollectedAmount = nonCancelledAccounts.Sum(a => a.PaidAmount);
            TotalHistoricalGrantedAmount = nonCancelledAccounts.Sum(a => a.OriginalAmount);
            TotalCustomerCreditBalance = nonCancelledAccounts.Sum(a => a.CustomerCreditBalance);
        }
        else
        {
            TotalReceivableBalance = 0m;
            TotalCollectedAmount = 0m;
            TotalHistoricalGrantedAmount = 0m;
            TotalCustomerCreditBalance = 0m;
        }

        ApplyFilters();
        LoadGovernanceData();
    }

    /// <summary>Clears cached credit accounts, KPIs, active forms, filters, permissions, and banners between user sessions.</summary>
    public void ResetSessionState()
    {
        _hasLoadedSessionData = false;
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

        CanCancelCredits = false;
        ClearLoadedPortfolioData();

        var defaultMethod = InstallmentPaymentMethods.Count > 0
            ? InstallmentPaymentMethods[0].Method
            : PaymentMethodType.Cash;
        SelectedInstallmentMethod = defaultMethod;
        SelectedOverpaymentMode = OverpaymentHandlingMode.Reject;
        PaymentAmountText = string.Empty;
        PaymentReferenceText = string.Empty;
        PaymentNotesText = string.Empty;
        SelectedCreditBalanceRefundMethod = defaultMethod;
        CreditBalanceRefundReferenceText = string.Empty;
        ReversalReasonText = string.Empty;
        CancelReasonText = string.Empty;
        IsManualCreditFormOpen = false;
        ManualCustomerName = string.Empty;
        SelectedManualDocumentType = CustomerDocumentType.Cc;
        ManualCustomerDocument = string.Empty;
        ManualCustomerPhone = string.Empty;
        ManualAmountText = string.Empty;
        ManualProductSummary = string.Empty;
        SelectedManualFrequency = InstallmentFrequency.Monthly;
        SelectedManualInstallmentCount = 1;
        ManualNotes = string.Empty;
        ResetGovernanceState();
    }

    private bool IsSessionAuthorized() =>
        RolePermissions.IsAuthorized(_authService, role => RolePermissions.CanAccess(role, AccessArea.StoreCredits));

    private void ClearLoadedPortfolioData()
    {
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

        OpenAccountsCount = 0;
        OverdueAccountsCount = 0;
        PartiallyPaidAccountsCount = 0;
        PaidAccountsCount = 0;
        CancelledAccountsCount = 0;
        TotalReceivableBalance = 0m;
        TotalCollectedAmount = 0m;
        TotalHistoricalGrantedAmount = 0m;
        TotalCustomerCreditBalance = 0m;

        OnPropertyChanged(nameof(HasNoAccounts));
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
