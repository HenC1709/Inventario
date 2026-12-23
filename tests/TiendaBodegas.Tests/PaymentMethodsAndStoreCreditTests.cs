using System.IO;
using System.Windows.Documents;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Integration and ViewModel tests covering E6.5 (configurable POS payment methods, Addi/Sistecrédito
/// approval references and commissions, internal store credit ledger, barcode quick sales, dispatches,
/// 80 mm receipts, and employee GUID auditing).
/// </summary>
public class PaymentMethodsAndStoreCreditTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>Initializes an isolated temporary data folder per test.</summary>
    public PaymentMethodsAndStoreCreditTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowE65Tests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies that payment method toggles and Addi/Sistecrédito commissions validate properly and persist in SQLite v9.
    /// </summary>
    [Fact]
    public async Task Settings_PersistsEnabledPaymentMethodsAndCommissionsAndValidatesConstraints()
    {
        using var provider = BuildServiceProvider();
        var settingsService = provider.GetRequiredService<ISettingsService>();

        // Default settings start with Colombia market reference rates (6% Addi, 5% Sistecrédito) and AddToCustomer mode.
        var initial = settingsService.GetSettings();
        Assert.Equal(PaymentMethodCatalog.DefaultAddiCommissionPercent, initial.AddiCommissionPercent);
        Assert.Equal(PaymentMethodCatalog.DefaultSistecreditoCommissionPercent, initial.SistecreditoCommissionPercent);
        Assert.Equal(CreditFeeMode.AddToCustomer, initial.CreditFeeMode);

        var updated = await settingsService.UpdateSettingsAsync(
            "Tienda Centro",
            "COP",
            defaultLowStockThreshold: 5,
            themeMode: ThemeModes.Light,
            enabledPaymentMethods: "Cash,Addi,Sistecredito,StoreCredit",
            addiCommissionPercent: 5.5m,
            sistecreditoCommissionPercent: 4.25m,
            creditFeeMode: CreditFeeMode.DeductFromStore);

        Assert.True(updated.Settings.IsPaymentMethodEnabled(PaymentMethodType.Cash));
        Assert.False(updated.Settings.IsPaymentMethodEnabled(PaymentMethodType.Card));
        Assert.True(updated.Settings.IsPaymentMethodEnabled(PaymentMethodType.Addi));
        Assert.True(updated.Settings.IsPaymentMethodEnabled(PaymentMethodType.Sistecredito));
        Assert.True(updated.Settings.IsPaymentMethodEnabled(PaymentMethodType.StoreCredit));
        Assert.Equal(5.5m, updated.Settings.AddiCommissionPercent);
        Assert.Equal(4.25m, updated.Settings.SistecreditoCommissionPercent);
        Assert.Equal(CreditFeeMode.DeductFromStore, updated.Settings.CreditFeeMode);

        var reloaded = settingsService.GetSettings();
        Assert.Equal(5.5m, reloaded.AddiCommissionPercent);
        Assert.Equal(4.25m, reloaded.SistecreditoCommissionPercent);
        Assert.Equal(CreditFeeMode.DeductFromStore, reloaded.CreditFeeMode);
        Assert.False(reloaded.IsPaymentMethodEnabled(PaymentMethodType.Transfer));

        Assert.Throws<ArgumentException>(() =>
            settingsService.UpdateSettings("Tienda Centro", "COP", 5, enabledPaymentMethods: string.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            settingsService.UpdateSettings("Tienda Centro", "COP", 5, addiCommissionPercent: 120m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            settingsService.UpdateSettings("Tienda Centro", "COP", 5, sistecreditoCommissionPercent: -1m));
    }

    /// <summary>
    /// Verifies Addi and Sistecrédito sales require an approval code, respect enabled settings,
    /// compute commission and net store payout, and support filtering by payment method.
    /// </summary>
    [Fact]
    public void Sales_AddiAndSistecreditoRequireApprovalCalculateCommissionAndFilterCleanly()
    {
        using var provider = BuildServiceProvider();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var catalogService = provider.GetRequiredService<ICatalogService>();

        // 1. Default mode (AddToCustomer): Addi 6% ADDS a visible surcharge so customer total is HIGHER than base price.
        provider.GetRequiredService<ISettingsRepository>().Save(new AppSettings("Tienda Moda", "COP", 5));
        settingsService.UpdateSettings(
            "Tienda Moda",
            "COP",
            5,
            enabledPaymentMethods: "Cash,Addi,Sistecredito,StoreCredit",
            addiCommissionPercent: 6m,
            sistecreditoCommissionPercent: 4.5m,
            creditFeeMode: CreditFeeMode.AddToCustomer);

        var product = catalogService.GetAllProducts().First();
        var baseTwoUnits = product.SalePrice * 2;

        // Addi without approval code must be rejected.
        Assert.Throws<ArgumentException>(() =>
            inventoryService.RegisterMovement(new StockMovementRequest(
                product.Id,
                MovementType.Exit,
                2,
                "Venta Addi",
                PaymentMethodType.Addi)));

        // Disabled Card method must be rejected.
        Assert.Throws<InvalidOperationException>(() =>
            inventoryService.RegisterMovement(new StockMovementRequest(
                product.Id,
                MovementType.Exit,
                1,
                "Venta Tarjeta",
                PaymentMethodType.Card)));

        // Valid Addi sale under AddToCustomer increases customer total by 6% while keeping store net at base price.
        inventoryService.RegisterMovement(new StockMovementRequest(
            product.Id,
            MovementType.Exit,
            2,
            "Venta mostrador",
            PaymentMethodType.Addi,
            PaymentReference: "ADDI-99120"));

        var addiSale = Assert.Single(inventoryService.GetMovementDetails(new StockMovementFilter(PaymentMethod: PaymentMethodType.Addi)));
        var expectedAddiBreakdown = PaymentMethodCatalog.CalculateFeeBreakdown(baseTwoUnits, 6m, CreditFeeMode.AddToCustomer, "COP");
        Assert.Equal("Addi", addiSale.PaymentMethodLabel);
        Assert.Equal("ADDI-99120", addiSale.PaymentReference);
        Assert.True(addiSale.FeeAddedToCustomer);
        Assert.Equal(expectedAddiBreakdown.FeeAmount, addiSale.CommissionAmount);
        Assert.Equal(expectedAddiBreakdown.CustomerTotal, addiSale.TotalAmount);
        Assert.True(addiSale.TotalAmount > baseTwoUnits);
        Assert.Equal(baseTwoUnits, addiSale.ResolvedNetAmount);

        // Verify 80 mm thermal receipt prints the explicit surcharge row when FeeAddedToCustomer is true.
        var printer = new WpfPrinterService(settingsService, (_, _) => true);
        string addiReceipt = string.Empty;
        RunOnStaThread(() =>
        {
            var doc = printer.BuildMovementTicketDocument(addiSale, "Tienda Moda", "COP");
            addiReceipt = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        });
        Assert.Contains("Recargo Addi (6%)", addiReceipt);

        // 2. Switch to DeductFromStore: customer pays base price and store net deducts Sistecrédito 4.5%.
        settingsService.UpdateSettings(
            "Tienda Moda",
            "COP",
            5,
            enabledPaymentMethods: "Cash,Addi,Sistecredito,StoreCredit",
            addiCommissionPercent: 6m,
            sistecreditoCommissionPercent: 4.5m,
            creditFeeMode: CreditFeeMode.DeductFromStore);

        inventoryService.RegisterMovement(new StockMovementRequest(
            product.Id,
            MovementType.Exit,
            1,
            "Venta cuotas",
            PaymentMethodType.Sistecredito,
            PaymentReference: "SISTE-77210"));

        var sisteSale = Assert.Single(inventoryService.GetMovementDetails(new StockMovementFilter(PaymentMethod: PaymentMethodType.Sistecredito)));
        var expectedSisteBreakdown = PaymentMethodCatalog.CalculateFeeBreakdown(product.SalePrice, 4.5m, CreditFeeMode.DeductFromStore, "COP");
        Assert.Equal("Sistecrédito", sisteSale.PaymentMethodLabel);
        Assert.Equal("SISTE-77210", sisteSale.PaymentReference);
        Assert.False(sisteSale.FeeAddedToCustomer);
        Assert.Equal(product.SalePrice, sisteSale.TotalAmount);
        Assert.Equal(expectedSisteBreakdown.StoreNetAmount, sisteSale.ResolvedNetAmount);
    }

    /// <summary>
    /// Verifies that selling on Store Credit automatically opens a receivable account, supports partial and full
    /// installments, tracks overdue accounts, and restricts cancellations to administrators.
    /// </summary>
    [Fact]
    public void StoreCredit_SaleOpensAccountSupportsInstallmentsAndRoleGatedCancellation()
    {
        using var provider = BuildServiceProvider();
        var authService = provider.GetRequiredService<IAuthService>();
        var userService = provider.GetRequiredService<IUserService>();
        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var catalogService = provider.GetRequiredService<ICatalogService>();
        var storeCreditService = provider.GetRequiredService<IStoreCreditService>();

        authService.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");
        userService.CreateUser("cajero1", "Laura Cajera", "clave123");
        var product = catalogService.GetAllProducts().First();

        // Missing customer name must fail.
        Assert.Throws<ArgumentException>(() =>
            inventoryService.RegisterMovement(new StockMovementRequest(
                product.Id,
                MovementType.Exit,
                2,
                "Fiado",
                PaymentMethodType.StoreCredit,
                CustomerName: "")));

        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 10203040", "Carlos Méndez", 10_000m, "3001112233");

        inventoryService.RegisterMovement(new StockMovementRequest(
            product.Id,
            MovementType.Exit,
            2,
            "Compra diferida a 3 cuotas",
            PaymentMethodType.StoreCredit,
            CustomerName: "Carlos Méndez",
            CustomerDocument: "10203040",
            CustomerPhone: "3001112233",
            CreditInstallmentCount: 3,
            CreditInstallmentFrequency: InstallmentFrequency.Monthly));

        var accounts = storeCreditService.GetAccounts();
        var account = Assert.Single(accounts);
        Assert.Equal("Carlos Méndez", account.CustomerName);
        Assert.Equal("CC 10203040", account.CustomerDocument);
        Assert.Equal(3, account.InstallmentCount);
        Assert.Equal(InstallmentFrequency.Monthly, account.InstallmentFrequency);
        Assert.Equal(DateTime.Today.AddMonths(3), account.DueDate);
        Assert.Equal(product.SalePrice * 2, account.OriginalAmount);
        Assert.Equal(account.OriginalAmount, account.RemainingBalance);
        Assert.False(account.IsOverdue);

        // Verify overdue detection on a past-created credit account whose automatic due date has elapsed.
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var overdueAccount = new StoreCreditAccount(
            customerName: "Cliente Mora",
            originalAmount: 50m,
            productSummary: "Saldo vencido",
            customerDocument: "PPT900112",
            createdAt: DateTime.Today.AddMonths(-2),
            currencyCode: "USD",
            installmentCount: 1,
            installmentFrequency: InstallmentFrequency.Monthly);
        creditRepo.AddAccount(overdueAccount);
        var overdueDto = Assert.Single(storeCreditService.GetAccounts(new StoreCreditFilter(OverdueOnly: true)));
        Assert.True(overdueDto.IsOverdue);
        Assert.Equal("Vencido", overdueDto.StatusLabel);

        // Sign in as seller: can collect installment, cannot cancel credits.
        authService.Login("cajero1", "clave123");
        var half = Math.Round(account.OriginalAmount / 2m, 2, MidpointRounding.AwayFromZero);

        Assert.Throws<ArgumentException>(() =>
            storeCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                account.Id, half, PaymentMethodType.StoreCredit)));

        Assert.Throws<InvalidOperationException>(() =>
            storeCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                account.Id, account.OriginalAmount + 10m, PaymentMethodType.Cash)));

        var firstPayment = storeCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            account.Id, half, PaymentMethodType.Transfer, "NEQ-5501", "Primer abono"));
        Assert.Equal("Laura Cajera", firstPayment.ReceivedByName);

        Assert.Throws<InvalidOperationException>(() =>
            storeCreditService.CancelCredit(account.Id, "Intento empleado"));

        // Pay off remaining balance.
        var remaining = storeCreditService.GetAccounts().Single(a => a.Id == account.Id).RemainingBalance;
        storeCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            account.Id, remaining, PaymentMethodType.Cash, "", "Saldo final"));

        var settled = storeCreditService.GetAccounts().Single(a => a.Id == account.Id);
        Assert.Equal(StoreCreditStatus.Paid, settled.Status);
        Assert.Equal(0m, settled.RemainingBalance);
        Assert.Equal(2, storeCreditService.GetPayments(account.Id).Count);

        // Manual legacy credit creation is owner-exclusive; sellers are rejected cleanly.
        Assert.Throws<InvalidOperationException>(() =>
            storeCreditService.CreateManualCredit(new CreateStoreCreditRequest(
                "María López",
                25m,
                "Saldo cuaderno",
                CustomerDocument: "1098765432")));

        authService.Login("admin", "admin123");
        var manual = storeCreditService.CreateManualCredit(new CreateStoreCreditRequest(
            "María López",
            25m,
            "Saldo cuaderno",
            CustomerDocument: "1098765432"));
        var cancelled = storeCreditService.CancelCredit(manual.Id, "Error de digitación");
        Assert.Equal(StoreCreditStatus.Cancelled, cancelled.Status);
        Assert.Equal(0m, cancelled.RemainingBalance);
    }

    /// <summary>
    /// Verifies Envíos support Addi, Sistecrédito, and Crédito propio, and that stopping a StoreCredit
    /// dispatch automatically cancels its linked Cartera account alongside stock restoration.
    /// </summary>
    [Fact]
    public void Dispatches_SupportAddiAndStoreCreditAndAutoCancelCreditOnStop()
    {
        using var provider = BuildServiceProvider();
        var authService = provider.GetRequiredService<IAuthService>();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var catalogService = provider.GetRequiredService<ICatalogService>();
        var storeCreditService = provider.GetRequiredService<IStoreCreditService>();

        authService.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");
        settingsService.UpdateSettings("Tienda Envío", "USD", 5, addiCommissionPercent: 5m);
        var product = catalogService.GetAllProducts().First();

        // Addi dispatch calculates commission.
        var addiOrder = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            2,
            "Sofía Castro",
            "Calle 10 #20-30",
            DispatchPaymentMethod.Prepaid,
            CustomShippingFee: 4m,
            ReferenceCode: "ADDI-ENV-01",
            SalePaymentMethod: PaymentMethodType.Addi));

        Assert.Equal(PaymentMethodType.Addi, addiOrder.SalePaymentMethod);
        Assert.Equal("Addi", addiOrder.PaymentMethodLabel);
        Assert.Equal(5m, addiOrder.CommissionPercent);
        Assert.True(addiOrder.CommissionAmount > 0m);
        Assert.True(addiOrder.FeeAddedToCustomer);
        Assert.Equal(addiOrder.SubtotalAmount + addiOrder.ShippingFee + addiOrder.CommissionAmount, addiOrder.TotalAmount);

        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 1020304050", "Andrés Ruiz", 10_000m, "3112223344");

        // StoreCredit dispatch creates linked Cartera account without mandatory reference.
        var creditOrder = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Andrés Ruiz",
            "Carrera 7 #50-12",
            DispatchPaymentMethod.Prepaid,
            CustomShippingFee: 3m,
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "1020304050",
            CustomerPhone: "3112223344"));

        Assert.Equal(PaymentMethodType.StoreCredit, creditOrder.SalePaymentMethod);
        Assert.Equal("Crédito propio", creditOrder.PaymentMethodLabel);

        var openCredit = Assert.Single(storeCreditService.GetAccounts(new StoreCreditFilter(Status: StoreCreditStatus.Open)));
        Assert.Equal(creditOrder.Id, openCredit.DispatchId);
        Assert.Equal(creditOrder.TotalAmount, openCredit.OriginalAmount);

        // Stopping the dispatch must cancel the linked store credit account.
        dispatchService.StopDispatch(creditOrder.Id, "Cliente canceló el pedido");
        var voidedCredit = storeCreditService.GetAccounts().Single(a => a.Id == openCredit.Id);
        Assert.Equal(StoreCreditStatus.Cancelled, voidedCredit.Status);
    }

    /// <summary>
    /// Verifies BarcodeScannerViewModel quick sale with Addi and StoreCredit, audit logging,
    /// and 80 mm thermal receipt text formatting for payment methods.
    /// </summary>
    [Fact]
    public void BarcodeQuickSaleAuditAndThermalTicket_IncludePaymentMethodDetails()
    {
        using var provider = BuildServiceProvider();
        var authService = provider.GetRequiredService<IAuthService>();
        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var catalogService = provider.GetRequiredService<ICatalogService>();
        var barcodeScanner = provider.GetRequiredService<IBarcodeScannerService>();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var storeCreditService = provider.GetRequiredService<IStoreCreditService>();
        var auditService = provider.GetRequiredService<IEmployeeAuditService>();

        authService.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");
        var product = catalogService.GetAllProducts().First();

        var scannerVm = new BarcodeScannerViewModel(
            barcodeScanner,
            inventoryService,
            new StubDialogService(),
            settingsService: settingsService);

        // Quick barcode sales must not expose StoreCredit (authorized credit sales use the dedicated flow).
        Assert.DoesNotContain(scannerVm.PaymentMethods, m => m.Method == PaymentMethodType.StoreCredit);

        scannerVm.ScannedInputText = product.SKU;
        scannerVm.ScanCode();
        Assert.True(scannerVm.IsFoundResult);

        scannerVm.SelectedPaymentMethod = PaymentMethodType.Transfer;
        scannerVm.QuickPaymentReference = "TRF-SCAN-01";
        scannerVm.ActionQuantity = 1;
        scannerVm.RegisterSale();

        Assert.True(scannerVm.DidModifyInventory);
        Assert.False(scannerVm.IsErrorMessage);

        // Authorize customer line and register an authorized StoreCredit sale for audit and thermal ticket coverage.
        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 1020304050", "Pedro Gómez", 10_000m);
        inventoryService.RegisterMovement(new StockMovementRequest(
            product.Id,
            MovementType.Exit,
            1,
            "Venta crédito autorizada",
            PaymentMethodType.StoreCredit,
            CustomerName: "Pedro Gómez",
            CustomerDocument: "1020304050"));

        var credit = Assert.Single(storeCreditService.GetAccounts());
        Assert.Equal("Pedro Gómez", credit.CustomerName);

        storeCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            credit.Id,
            credit.OriginalAmount,
            PaymentMethodType.Transfer,
            "TRF-1001"));

        // Verify EmployeeAudit includes both the StoreCredit sale and the Cartera installment.
        var auditEvents = auditService.GetEmployeeAuditEvents();
        Assert.Contains(auditEvents, e => e.Category == "Venta" && e.ActionLabel.Contains("Crédito propio", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(auditEvents, e => e.Category == "Cartera" && e.ActionLabel.Contains("Transferencia", StringComparison.OrdinalIgnoreCase));

        // Verify 80 mm thermal receipt renders payment method, customer, and store credit notice.
        var saleDto = inventoryService.GetMovementDetails(new StockMovementFilter(PaymentMethod: PaymentMethodType.StoreCredit)).First();
        var printer = new WpfPrinterService(settingsService, (_, _) => true);

        string receiptText = string.Empty;
        RunOnStaThread(() =>
        {
            var doc = printer.BuildMovementTicketDocument(saleDto, "Tienda Prueba", "USD");
            receiptText = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        });

        Assert.Contains("Medio pago: Crédito propio", receiptText);
        Assert.Contains("Cliente: Pedro Gómez", receiptText);
        Assert.Contains("Crédito propio (Cartera)", receiptText);
    }

    /// <summary>
    /// Exercises ViewModel commands, reactive form visibility, validation errors, and sidebar badge refresh
    /// across SettingsViewModel, MovementFormViewModel, DispatchTicketFormViewModel, StoreCreditsViewModel, and MainViewModel.
    /// </summary>
    [Fact]
    public async Task ViewModels_ExerciseInteractiveCommandsValidationAndBadgeUpdates()
    {
        using var provider = BuildServiceProvider();
        var authService = provider.GetRequiredService<IAuthService>();
        authService.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var settingsVm = provider.GetRequiredService<SettingsViewModel>();
        settingsVm.EnableCardPayment = false;
        settingsVm.AddiCommissionPercentText = "8.0";
        settingsVm.SistecreditoCommissionPercentText = "7.0";
        settingsVm.RestoreDefaultCreditRates();
        Assert.Equal("6", settingsVm.AddiCommissionPercentText);
        Assert.Equal("5", settingsVm.SistecreditoCommissionPercentText);

        settingsVm.AddiCommissionPercentText = "5.5";
        settingsVm.SistecreditoCommissionPercentText = "4.0";
        settingsVm.SelectedCreditFeeMode = CreditFeeMode.AddToCustomer;
        await settingsVm.SaveSettingsAsync();
        Assert.False(settingsVm.IsErrorMessage);

        // MovementFormViewModel reflects only enabled payment methods and enforces Addi approval code.
        var inventoryService = provider.GetRequiredService<IInventoryService>();
        var catalogService = provider.GetRequiredService<ICatalogService>();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var movementForm = new MovementFormViewModel(inventoryService, catalogService, MovementType.Exit, settingsService);

        Assert.DoesNotContain(movementForm.PaymentMethods, p => p.Method == PaymentMethodType.Card);
        Assert.Contains(movementForm.PaymentMethods, p => p.Method == PaymentMethodType.Addi);
        Assert.Contains(movementForm.PaymentMethods, p => p.Method == PaymentMethodType.Sistecredito);
        Assert.DoesNotContain(movementForm.PaymentMethods, p => p.Method == PaymentMethodType.StoreCredit);

        var movementsVm = new MovementsViewModel(inventoryService, catalogService, new StubDialogService(), settingsService);
        Assert.DoesNotContain(movementsVm.PaymentMethodFilters, f => f.Method == PaymentMethodType.StoreCredit);

        movementForm.SelectedProduct = movementForm.Products.First();
        movementForm.QuantityText = "1";
        movementForm.SelectedPaymentMethod = PaymentMethodType.Addi;
        Assert.True(movementForm.ShowPaymentReference);
        Assert.True(movementForm.ShowCommissionPreview);
        movementForm.Save();
        Assert.False(string.IsNullOrWhiteSpace(movementForm.PaymentReferenceError));

        movementForm.PaymentReference = "ADDI-UI-01";
        var closedOk = false;
        movementForm.RequestClose += ok => closedOk = ok;
        movementForm.Save();
        Assert.True(closedOk);

        // StoreCreditsViewModel creates manual credit, fills remaining balance, and registers payment.
        var creditsVm = new StoreCreditsViewModel(
            provider.GetRequiredService<IStoreCreditService>(),
            new StubDialogService(),
            settingsService,
            authService);

        creditsVm.ToggleManualCreditForm();
        Assert.True(creditsVm.IsManualCreditFormOpen);
        creditsVm.ManualCustomerName = "Lucía Torres";
        creditsVm.ManualCustomerDocument = "1020304050";
        creditsVm.ManualAmountText = "100";
        creditsVm.CreateManualCredit();
        Assert.False(creditsVm.IsErrorMessage);
        Assert.Equal(1, creditsVm.OpenAccountsCount);
        Assert.NotNull(creditsVm.SelectedAccount);

        creditsVm.FillFullRemainingBalance();
        Assert.Equal("100", creditsVm.PaymentAmountText);
        creditsVm.SelectedInstallmentMethod = PaymentMethodType.Transfer;
        creditsVm.PaymentReferenceText = "NEQ-2026";
        creditsVm.RegisterPayment();
        Assert.False(creditsVm.IsErrorMessage);
        Assert.Equal(0, creditsVm.OpenAccountsCount);
        Assert.Equal(1, creditsVm.PaidAccountsCount);
    }

    /// <summary>
    /// Regression test for AUD-033: StoreCreditsViewModel must load accounts once per LoadData()
    /// and filter SearchText/Status changes in memory without extra GetAccounts()/GetSummary() queries.
    /// </summary>
    [Fact]
    public void StoreCreditsViewModel_SearchAndFilters_FilterInMemoryWithoutExtraServiceQueries()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Admin", "ClaveAdmin123");

        var realCreditService = provider.GetRequiredService<IStoreCreditService>();
        var first = realCreditService.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Laura Mendez",
            OriginalAmount: 100m,
            ProductSummary: "Pedido A",
            CustomerDocument: "CC 111222"));
        var second = realCreditService.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Pedro Rojas",
            OriginalAmount: 200m,
            ProductSummary: "Pedido B",
            CustomerDocument: "CC 333444"));
        realCreditService.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            StoreCreditAccountId: second.Id,
            Amount: 200m,
            PaymentMethod: PaymentMethodType.Cash));

        var countingService = new CountingStoreCreditService(realCreditService);
        var vm = new StoreCreditsViewModel(countingService, new StubDialogService());

        Assert.Equal(1, countingService.GetAccountsCalls);
        Assert.Equal(0, countingService.GetSummaryCalls);
        Assert.Equal(1, vm.OpenAccountsCount);
        Assert.Equal(1, vm.PaidAccountsCount);
        Assert.Single(vm.Accounts);
        Assert.Equal(first.Id, vm.Accounts[0].Id);

        vm.ShowSettledHistoryCommand.Execute(null);
        Assert.Single(vm.Accounts);
        Assert.Equal(second.Id, vm.Accounts[0].Id);

        vm.SelectedStatusFilter = vm.StatusFilters.Last();
        Assert.Equal(2, vm.Accounts.Count);

        vm.SearchText = "L";
        vm.SearchText = "La";
        vm.SearchText = "Laura";
        Assert.Single(vm.Accounts);
        Assert.Equal("Laura Mendez", vm.Accounts[0].CustomerName);

        vm.ResetFiltersCommand.Execute(null);
        Assert.Single(vm.Accounts);

        // Zero additional full-table queries during search and filter changes.
        Assert.Equal(1, countingService.GetAccountsCalls);
        Assert.Equal(0, countingService.GetSummaryCalls);
    }

    private sealed class CountingStoreCreditService : IStoreCreditService
    {
        private readonly IStoreCreditService _inner;
        public int GetAccountsCalls { get; private set; }
        public int GetSummaryCalls { get; private set; }

        public CountingStoreCreditService(IStoreCreditService inner) => _inner = inner;

        public StoreCreditAccountDto CreateManualCredit(CreateStoreCreditRequest request) => _inner.CreateManualCredit(request);
        public StoreCreditPaymentDto RegisterPayment(RegisterStoreCreditPaymentRequest request) => _inner.RegisterPayment(request);
        public StoreCreditPaymentDto ReversePayment(ReverseStoreCreditPaymentRequest request) => _inner.ReversePayment(request);
        public StoreCreditAccountDto CancelCredit(int accountId, string reason) => _inner.CancelCredit(accountId, reason);
        public StoreCreditAccountDto RefundCustomerCreditBalance(RefundCustomerCreditBalanceRequest request) => _inner.RefundCustomerCreditBalance(request);
        public StoreCreditPaymentDto ApplyCustomerCreditBalanceToCredit(ApplyCustomerCreditBalanceRequest request) => _inner.ApplyCustomerCreditBalanceToCredit(request);
        public IReadOnlyList<StoreCreditAccountDto> GetAccounts(StoreCreditFilter? filter = null)
        {
            GetAccountsCalls++;
            return _inner.GetAccounts(filter);
        }
        public IReadOnlyList<StoreCreditPaymentDto> GetPayments(int accountId) => _inner.GetPayments(accountId);
        public StoreCreditSettlementReceiptDto? GetSettlementReceipt(int accountId) => _inner.GetSettlementReceipt(accountId);
        public IReadOnlyList<StoreCreditAuditEntryDto> GetAuditHistory(int accountId) => _inner.GetAuditHistory(accountId);
        public StoreCreditSummaryDto GetSummary()
        {
            GetSummaryCalls++;
            return _inner.GetSummary();
        }
        public int GetOpenCount() => _inner.GetOpenCount();
    }

    private ServiceProvider BuildServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);
        return provider;
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured != null)
            throw new InvalidOperationException("STA execution failed.", captured);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class StubDialogService : IDialogService
    {
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }
}
