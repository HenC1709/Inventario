using System.ComponentModel;
using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests for <see cref="StoreCreditsViewModel"/> covering session reset,
/// fail-closed authorization on reload, role switching, currency change handling, and disposal.
/// </summary>
public class StoreCreditsViewModelSessionTests : IDisposable
{
    private readonly string _tempDirectory;

    public StoreCreditsViewModelSessionTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasStoreCreditSessionTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void ResetSessionState_ClearsKpisCachesFiltersSelectionsFormsPermissionsAndEmitsNotifications()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        var openPartial = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Ana Gómez", 200m, "Compra parcial", CustomerDocument: "1010101010"));
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            openPartial.Id, 50m, PaymentMethodType.Cash, OperationId: "OP-RST-PARTIAL"));

        var cancelled = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Luis Castro", 120m, "Compra anulada", CustomerDocument: "1020202020"));
        credits.CancelCredit(cancelled.Id, "Anulación prueba");

        var settledWithCredit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Ana Gómez", 100m, "Compra saldada", CustomerDocument: "1010101010"));

        using var vm = new StoreCreditsViewModel(credits, new ConfirmingDialogStub(), settings, auth);
        Assert.True(vm.CanCancelCredits);

        // Settle one account with overpayment -> populates LastSettlementReceipt, RecentPaymentConfirmation, and CustomerCreditBalance.
        vm.SelectedAccount = vm.Accounts.Single(a => a.Id == settledWithCredit.Id);
        vm.SelectedOverpaymentMode = OverpaymentHandlingMode.CreditBalance;
        vm.PaymentAmountText = "130";
        vm.SelectedInstallmentMethod = PaymentMethodType.Transfer;
        vm.PaymentReferenceText = "NEQ-RST-1";
        vm.RegisterPayment();

        // Select the settled credit so SelectedSettlementReceipt, SelectedPayments, SelectedAuditEntries, and AvailableTargetCreditsForBalance are all populated.
        vm.ShowSettledHistory();
        vm.SelectedAccount = vm.Accounts.Single(a => a.Id == settledWithCredit.Id);

        Assert.NotEmpty(vm.Accounts);
        Assert.NotEmpty(vm.SelectedPayments);
        Assert.NotEmpty(vm.SelectedAuditEntries);
        Assert.NotEmpty(vm.AvailableTargetCreditsForBalance);
        Assert.NotNull(vm.SelectedTargetCreditForBalance);
        Assert.NotNull(vm.SelectedSettlementReceipt);
        Assert.NotNull(vm.LastSettlementReceipt);
        Assert.NotNull(vm.RecentPaymentConfirmation);
        Assert.True(vm.OpenAccountsCount > 0);
        Assert.True(vm.PartiallyPaidAccountsCount > 0);
        Assert.True(vm.PaidAccountsCount > 0);
        Assert.True(vm.CancelledAccountsCount > 0);
        Assert.True(vm.TotalReceivableBalance > 0m);
        Assert.True(vm.TotalCollectedAmount > 0m);
        Assert.True(vm.TotalHistoricalGrantedAmount > 0m);
        Assert.True(vm.TotalCustomerCreditBalance > 0m);

        // Mutate every form control and filter.
        vm.SearchText = "Ana";
        vm.SelectedInstallmentMethod = PaymentMethodType.Transfer;
        vm.SelectedOverpaymentMode = OverpaymentHandlingMode.ReturnChange;
        vm.PaymentAmountText = "45";
        vm.PaymentReferenceText = "REF-123";
        vm.PaymentNotesText = "Nota abono";
        vm.SelectedCreditBalanceRefundMethod = PaymentMethodType.Transfer;
        vm.CreditBalanceRefundReferenceText = "DEV-456";
        vm.ReversalReasonText = "Error digito";
        vm.CancelReasonText = "Duplicado";
        vm.IsManualCreditFormOpen = true;
        vm.ManualCustomerName = "Borrador";
        vm.SelectedManualDocumentType = CustomerDocumentType.Ppt;
        vm.ManualCustomerDocument = "1234567";
        vm.ManualCustomerPhone = "3001112233";
        vm.ManualAmountText = "500";
        vm.ManualProductSummary = "Mercado";
        vm.SelectedManualFrequency = InstallmentFrequency.Biweekly;
        vm.SelectedManualInstallmentCount = 4;
        vm.ManualNotes = "Nota manual";

        var notified = new HashSet<string>(StringComparer.Ordinal);
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!string.IsNullOrEmpty(args.PropertyName))
                notified.Add(args.PropertyName);
        };
        vm.PropertyChanged += handler;

        vm.ResetSessionState();
        vm.PropertyChanged -= handler;

        // Collections, selections, and banners cleared.
        Assert.Empty(vm.Accounts);
        Assert.Empty(vm.SelectedPayments);
        Assert.Empty(vm.SelectedAuditEntries);
        Assert.Empty(vm.AvailableTargetCreditsForBalance);
        Assert.Null(vm.SelectedAccount);
        Assert.Null(vm.SelectedTargetCreditForBalance);
        Assert.Null(vm.SelectedSettlementReceipt);
        Assert.Null(vm.LastSettlementReceipt);
        Assert.Null(vm.RecentPaymentConfirmation);
        Assert.True(vm.HasNoAccounts);
        Assert.True(vm.HasNoSelectedPayments);
        Assert.False(vm.HasSelectedAuditEntries);
        Assert.False(vm.HasAvailableTargetCreditsForBalance);

        // KPIs and fail-closed permissions reset.
        Assert.Equal(0, vm.OpenAccountsCount);
        Assert.Equal(0, vm.OverdueAccountsCount);
        Assert.Equal(0, vm.PartiallyPaidAccountsCount);
        Assert.Equal(0, vm.PaidAccountsCount);
        Assert.Equal(0, vm.CancelledAccountsCount);
        Assert.Equal(0m, vm.TotalReceivableBalance);
        Assert.Equal(0m, vm.TotalCollectedAmount);
        Assert.Equal(0m, vm.TotalHistoricalGrantedAmount);
        Assert.Equal(0m, vm.TotalCustomerCreditBalance);
        Assert.False(vm.CanCancelCredits);
        Assert.False(vm.CanCancelSelected);
        Assert.False(vm.CanReversePayments);

        // Filters and form fields reset.
        Assert.Equal(string.Empty, vm.SearchText);
        Assert.Equal(vm.StatusFilters[0], vm.SelectedStatusFilter);
        Assert.Equal(PaymentMethodType.Cash, vm.SelectedInstallmentMethod);
        Assert.Equal(OverpaymentHandlingMode.Reject, vm.SelectedOverpaymentMode);
        Assert.Equal(string.Empty, vm.PaymentAmountText);
        Assert.Equal(string.Empty, vm.PaymentReferenceText);
        Assert.Equal(string.Empty, vm.PaymentNotesText);
        Assert.Equal(PaymentMethodType.Cash, vm.SelectedCreditBalanceRefundMethod);
        Assert.Equal(string.Empty, vm.CreditBalanceRefundReferenceText);
        Assert.Equal(string.Empty, vm.ReversalReasonText);
        Assert.Equal(string.Empty, vm.CancelReasonText);
        Assert.False(vm.IsManualCreditFormOpen);
        Assert.Equal(string.Empty, vm.ManualCustomerName);
        Assert.Equal(CustomerDocumentType.Cc, vm.SelectedManualDocumentType);
        Assert.Equal(string.Empty, vm.ManualCustomerDocument);
        Assert.Equal(string.Empty, vm.ManualCustomerPhone);
        Assert.Equal(string.Empty, vm.ManualAmountText);
        Assert.Equal(string.Empty, vm.ManualProductSummary);
        Assert.Equal(InstallmentFrequency.Monthly, vm.SelectedManualFrequency);
        Assert.Equal(1, vm.SelectedManualInstallmentCount);
        Assert.Equal(string.Empty, vm.ManualNotes);
        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.False(vm.IsErrorMessage);

        // Key notifications emitted for UI bindings.
        Assert.Contains(nameof(StoreCreditsViewModel.HasNoAccounts), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.HasNoSelectedPayments), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.HasSelectedAuditEntries), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.HasAvailableTargetCreditsForBalance), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.CanCancelCredits), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.CanReversePayments), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.OpenAccountsCount), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.TotalReceivableBalance), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.TotalReceivableFormatted), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.TotalCollectedAmount), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.TotalHistoricalGrantedAmount), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.TotalCustomerCreditBalance), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.HasLastSettlementReceipt), notified);
        Assert.Contains(nameof(StoreCreditsViewModel.HasRecentPaymentConfirmation), notified);

        // Internal cache (_allAccounts) is empty so post-reset filtering leaks nothing.
        vm.ShowFullHistory();
        vm.SearchText = "Ana";
        Assert.Empty(vm.Accounts);
        Assert.Equal(0, vm.OpenAccountsCount);
    }

    [Fact]
    public void UnauthorizedSession_BlocksInitialAndExplicitLoadData_AndFailsClosedOnCanCancelCredits()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Confidencial", 250m, "Pedido", CustomerDocument: "1030303030"));

        auth.Logout();

        var spy = new CountingStoreCreditService(credits);
        using var vm = new StoreCreditsViewModel(spy, new ConfirmingDialogStub(), settings, auth);

        Assert.Equal(0, spy.GetAccountsCalls);
        Assert.False(vm.CanCancelCredits);
        Assert.False(vm.CanReversePayments);
        Assert.Empty(vm.Accounts);
        Assert.Equal(0, vm.OpenAccountsCount);
        Assert.Equal(0m, vm.TotalReceivableBalance);

        // Explicit LoadData while logged out must not query or expose accounts.
        vm.LoadData();
        Assert.Equal(0, spy.GetAccountsCalls);
        Assert.False(vm.CanCancelCredits);
        Assert.Empty(vm.Accounts);

        // Once authenticated, LoadData populates state normally.
        auth.Login("admin", "admin1234");
        vm.LoadData();
        Assert.Equal(1, spy.GetAccountsCalls);
        Assert.True(vm.CanCancelCredits);
        Assert.Single(vm.Accounts);
        Assert.Equal(250m, vm.TotalReceivableBalance);

        // Calling LoadData after logout (even without ResetSessionState) clears stale state without querying DB.
        auth.Logout();
        vm.LoadData();
        Assert.Equal(1, spy.GetAccountsCalls);
        Assert.False(vm.CanCancelCredits);
        Assert.Empty(vm.Accounts);
        Assert.Equal(0, vm.OpenAccountsCount);
        Assert.Equal(0m, vm.TotalReceivableBalance);
    }

    [Fact]
    public void UserSwitch_AdminToSellerAndBack_IsolatesSessionStateAndPermissions()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        users.CreateUser("vendedor1", "Vendedor Uno", "clave123", UserRole.Seller);
        credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Activo", 180m, "Compra", CustomerDocument: "1040404040"));

        using var vm = new StoreCreditsViewModel(credits, new ConfirmingDialogStub(), settings, auth);
        Assert.True(vm.CanCancelCredits);
        Assert.True(vm.CanCancelSelected);
        Assert.True(vm.CanReversePayments);
        vm.CancelReasonText = "Borrador admin";
        vm.SearchText = "Activo";

        // Admin logs out -> session reset fails closed.
        auth.Logout();
        vm.ResetSessionState();
        Assert.False(vm.CanCancelCredits);
        Assert.False(vm.CanCancelSelected);
        Assert.False(vm.CanReversePayments);
        Assert.Empty(vm.Accounts);
        Assert.Equal(string.Empty, vm.CancelReasonText);

        // Seller logs in -> can view Cartera, cannot cancel/reverse, and sees no Admin drafts.
        auth.Login("vendedor1", "clave123");
        vm.LoadData();
        Assert.Single(vm.Accounts);
        Assert.False(vm.CanCancelCredits);
        Assert.False(vm.CanCancelSelected);
        Assert.False(vm.CanReversePayments);
        Assert.Equal(string.Empty, vm.CancelReasonText);
        Assert.Equal(string.Empty, vm.SearchText);

        // Seller logs out -> Admin logs back in cleanly.
        auth.Logout();
        vm.ResetSessionState();
        auth.Login("admin", "admin1234");
        vm.LoadData();
        Assert.Single(vm.Accounts);
        Assert.True(vm.CanCancelCredits);
        Assert.True(vm.CanCancelSelected);
        Assert.True(vm.CanReversePayments);
    }

    [Fact]
    public async Task SettingsChanged_ReloadsOnlyInActiveAuthorizedSession_SkipsAfterResetOrLogout_AndDisposeUnsubscribes()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Moneda", 100m, "Compra USD", CustomerDocument: "1050505050"));

        var spy = new CountingStoreCreditService(credits);
        var vm = new StoreCreditsViewModel(spy, new ConfirmingDialogStub(), settings, auth);

        Assert.Equal("USD", vm.CurrencyCode);
        Assert.Equal(1, spy.GetAccountsCalls);
        Assert.Single(vm.Accounts);

        // 1. Active authorized session: currency change reloads accounts in the new currency.
        await settings.UpdateSettingsAsync("Bodega Cartera", "EUR", 10);
        Assert.Equal("EUR", vm.CurrencyCode);
        Assert.Equal(2, spy.GetAccountsCalls);
        Assert.Single(vm.Accounts);

        // 2. After ResetSessionState: currency updates, but data is NOT reloaded.
        vm.ResetSessionState();
        await settings.UpdateSettingsAsync("Bodega Cartera", "COP", 10);
        Assert.Equal("COP", vm.CurrencyCode);
        Assert.Equal(2, spy.GetAccountsCalls);
        Assert.Empty(vm.Accounts);
        Assert.Equal(0, vm.OpenAccountsCount);
        Assert.Equal(0m, vm.TotalReceivableBalance);

        // 3. After Dispose: SettingsChanged is detached and no longer mutates the ViewModel.
        vm.Dispose();
        await settings.UpdateSettingsAsync("Bodega Cartera", "USD", 10);
        Assert.Equal("COP", vm.CurrencyCode);
        Assert.Equal(2, spy.GetAccountsCalls);

        // Dispose is idempotent.
        vm.Dispose();

        // 4. Logged-out session without ResetSessionState: external SettingsChanged must never reload accounts.
        var fakeSettings = new FakeSettingsService("USD");
        using var loggedOutVm = new StoreCreditsViewModel(spy, new ConfirmingDialogStub(), fakeSettings, auth);
        var callsBeforeLogout = spy.GetAccountsCalls;
        Assert.Single(loggedOutVm.Accounts);

        auth.Logout();
        fakeSettings.EmitCurrencyChange("EUR");

        Assert.Equal("EUR", loggedOutVm.CurrencyCode);
        Assert.Equal(callsBeforeLogout, spy.GetAccountsCalls);
    }

    private ServiceProvider BuildAuthenticatedProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Administrador", "admin1234");
        return provider;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class ConfirmingDialogStub : IDialogService
    {
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }

    private sealed class CountingStoreCreditService(IStoreCreditService inner) : IStoreCreditService
    {
        public int GetAccountsCalls { get; private set; }

        public StoreCreditAccountDto CreateManualCredit(CreateStoreCreditRequest request) => inner.CreateManualCredit(request);
        public StoreCreditPaymentDto RegisterPayment(RegisterStoreCreditPaymentRequest request) => inner.RegisterPayment(request);
        public StoreCreditPaymentDto ReversePayment(ReverseStoreCreditPaymentRequest request) => inner.ReversePayment(request);
        public StoreCreditAccountDto CancelCredit(int accountId, string reason) => inner.CancelCredit(accountId, reason);
        public StoreCreditAccountDto RefundCustomerCreditBalance(RefundCustomerCreditBalanceRequest request) => inner.RefundCustomerCreditBalance(request);
        public StoreCreditPaymentDto ApplyCustomerCreditBalanceToCredit(ApplyCustomerCreditBalanceRequest request) => inner.ApplyCustomerCreditBalanceToCredit(request);

        public IReadOnlyList<StoreCreditAccountDto> GetAccounts(StoreCreditFilter? filter = null)
        {
            GetAccountsCalls++;
            return inner.GetAccounts(filter);
        }

        public IReadOnlyList<StoreCreditPaymentDto> GetPayments(int accountId) => inner.GetPayments(accountId);
        public StoreCreditSettlementReceiptDto? GetSettlementReceipt(int accountId) => inner.GetSettlementReceipt(accountId);
        public IReadOnlyList<StoreCreditAuditEntryDto> GetAuditHistory(int accountId) => inner.GetAuditHistory(accountId);
        public StoreCreditSummaryDto GetSummary() => inner.GetSummary();
        public int GetOpenCount() => inner.GetOpenCount();
    }

    private sealed class FakeSettingsService : ISettingsService
    {
        private AppSettings _current;

        public FakeSettingsService(string currencyCode)
        {
            _current = new AppSettings("Bodega Prueba", currencyCode, 5);
        }

        public event Action<AppSettings>? SettingsChanged;

        public AppSettings GetSettings() => _current;

        public AppSettings UpdateSettings(
            string businessName,
            string currencyCode,
            int defaultLowStockThreshold,
            string? themeMode = null,
            decimal? shippingBaseFee = null,
            decimal? shippingRatePerKm = null,
            decimal? shippingRatePerMinute = null,
            string? enabledPaymentMethods = null,
            decimal? addiCommissionPercent = null,
            decimal? sistecreditoCommissionPercent = null,
            CreditFeeMode? creditFeeMode = null) =>
            throw new NotSupportedException();

        public Task<SettingsUpdateResult> UpdateSettingsAsync(
            string businessName,
            string currencyCode,
            int defaultLowStockThreshold,
            string? themeMode = null,
            CancellationToken cancellationToken = default,
            decimal? shippingBaseFee = null,
            decimal? shippingRatePerKm = null,
            decimal? shippingRatePerMinute = null,
            string? enabledPaymentMethods = null,
            decimal? addiCommissionPercent = null,
            decimal? sistecreditoCommissionPercent = null,
            CreditFeeMode? creditFeeMode = null,
            bool allowFallbackRate = false) =>
            throw new NotSupportedException();

        public AppSettings UpdateThemeMode(string themeMode) => _current;

        public void EmitCurrencyChange(string currencyCode)
        {
            _current = new AppSettings(_current.BusinessName, currencyCode, _current.DefaultLowStockThreshold);
            SettingsChanged?.Invoke(_current);
        }
    }
}
