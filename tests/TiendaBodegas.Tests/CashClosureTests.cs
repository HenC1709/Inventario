using System.IO;
using System.Windows.Documents;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Unit and SQLite integration tests for E8.1 per-employee shift cash closures.
/// </summary>
public sealed class CashClosureTests : IDisposable
{
    private readonly string _tempDirectory;

    public CashClosureTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE81Tests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void PreviewAndRegisterClosure_ReconcilesCashDigitalCreditPaymentsAndRefundsAccurately()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var product = new Product("Café 500g", "SKU-CJ-01", "Alimentos", null, 10m, 25m, minStock: 5);
        productRepo.Add(product);

        var shiftStart = new DateTime(2026, 12, 22, 8, 0, 0);
        var shiftEnd = new DateTime(2026, 12, 22, 16, 0, 0);

        // Cash sale: 100
        movementRepo.Add(new StockMovement(
            product.Id, 4, MovementType.Exit, "Venta efectivo", shiftStart.AddHours(1),
            performedByGuid: admin.UserGuid, performedByName: admin.DisplayName,
            paymentMethod: PaymentMethodType.Cash, unitPrice: 25m, netAmount: 100m, currencyCode: "USD"));

        // Transfer sale: 50
        movementRepo.Add(new StockMovement(
            product.Id, 2, MovementType.Exit, "Venta transferencia", shiftStart.AddHours(2),
            performedByGuid: admin.UserGuid, performedByName: admin.DisplayName,
            paymentMethod: PaymentMethodType.Transfer, paymentReference: "TRF-10",
            unitPrice: 25m, netAmount: 50m, currencyCode: "USD"));

        // Addi sale with 6% commission deducted to store: net 94
        movementRepo.Add(new StockMovement(
            product.Id, 4, MovementType.Exit, "Venta Addi", shiftStart.AddHours(3),
            performedByGuid: admin.UserGuid, performedByName: admin.DisplayName,
            paymentMethod: PaymentMethodType.Addi, paymentReference: "ADDI-99",
            commissionPercent: 6m, commissionAmount: 6m, netAmount: 94m, feeAddedToCustomer: false,
            unitPrice: 25m, currencyCode: "USD"));

        // Store credit sale: 75 (informational, must NOT enter physical cash or digital totals)
        movementRepo.Add(new StockMovement(
            product.Id, 3, MovementType.Exit, "Venta crédito", shiftStart.AddHours(4),
            performedByGuid: admin.UserGuid, performedByName: admin.DisplayName,
            paymentMethod: PaymentMethodType.StoreCredit, customerName: "Cliente Credito",
            unitPrice: 25m, netAmount: 75m, currencyCode: "USD"));

        // Quick adjustment exit: must be excluded
        movementRepo.Add(new StockMovement(
            product.Id, 2, MovementType.Exit, "Merma", shiftStart.AddHours(5),
            performedByGuid: admin.UserGuid, performedByName: admin.DisplayName,
            paymentMethod: PaymentMethodType.Cash, unitPrice: 25m, netAmount: 50m, currencyCode: "USD",
            originType: MovementOriginType.QuickAdjustment));

        // Store credit payments: +30 cash installment, -10 cash refund, +20 transfer installment, and internal credit-balance transfer (excluded)
        var creditAccount = new StoreCreditAccount(
            customerName: "Cliente Credito",
            originalAmount: 75m,
            productSummary: "Café",
            customerDocument: "CC 101010",
            dueDate: DateTime.Today.AddDays(30),
            createdByGuid: admin.UserGuid,
            createdByName: admin.DisplayName,
            currencyCode: "USD");
        creditRepo.AddAccount(creditAccount);
        var sourceAccount = new StoreCreditAccount(
            customerName: "Cliente Saldo",
            originalAmount: 50m,
            productSummary: "Saldo",
            customerDocument: "CC 202020",
            dueDate: DateTime.Today.AddDays(30),
            createdByGuid: admin.UserGuid,
            createdByName: admin.DisplayName,
            currencyCode: "USD");
        creditRepo.AddAccount(sourceAccount);

        creditRepo.AddPayment(new StoreCreditPayment(
            creditAccount.Id, 30m, PaymentMethodType.Cash, "", "Abono efectivo",
            admin.UserGuid, admin.DisplayName, shiftStart.AddHours(4.5), "USD"));
        creditRepo.AddPayment(StoreCreditPayment.CreateRefund(
            creditAccount.Id, 10m, PaymentMethodType.Cash, "", "Devolución efectivo",
            admin.UserGuid, admin.DisplayName, shiftStart.AddHours(5), "USD"));
        creditRepo.AddPayment(new StoreCreditPayment(
            creditAccount.Id, 20m, PaymentMethodType.Transfer, "TRF-CR-1", "Abono transferencia",
            admin.UserGuid, admin.DisplayName, shiftStart.AddHours(5.5), "USD"));
        creditRepo.AddPayment(new StoreCreditPayment(
            creditAccount.Id, 15m, PaymentMethodType.Cash, "FAV-CR-2", "Transferencia saldo interno",
            admin.UserGuid, admin.DisplayName, shiftStart.AddHours(5.7), "USD",
            sourceStoreCreditAccountId: sourceAccount.Id));

        // Expected cash = 40 (opening float) + 100 (cash sales) + 30 (cash credit payment) - 10 (cash refund) = 160.
        var preview = closures.PreviewClosure(new CashClosurePreviewRequest(
            EmployeeGuid: admin.UserGuid,
            PeriodStart: shiftStart,
            PeriodEnd: shiftEnd,
            OpeningFloat: 40m,
            CountedCash: 155m));

        Assert.True(preview.IsPreview);
        Assert.Equal(40m, preview.OpeningFloat);
        Assert.Equal(100m, preview.CashSalesAmount);
        Assert.Equal(30m, preview.CashCreditPaymentsAmount);
        Assert.Equal(10m, preview.CashRefundsAmount);
        Assert.Equal(160m, preview.ExpectedCash);
        Assert.Equal(155m, preview.CountedCash);
        Assert.Equal(-5m, preview.CashDifference);
        Assert.Equal("Faltante", preview.DifferenceStatusLabel);
        Assert.Equal(70m, preview.TransferAmount); // 50 sale + 20 credit installment
        Assert.Equal(0m, preview.CardAmount);
        Assert.Equal(94m, preview.AddiAmount);
        Assert.Equal(0m, preview.SistecreditoAmount);
        Assert.Equal(75m, preview.StoreCreditSalesAmount);
        Assert.Equal(4, preview.SalesCount);
        Assert.Equal(3, preview.CreditPaymentsCount);

        var saved = closures.RegisterClosure(new RegisterCashClosureRequest(
            EmployeeGuid: admin.UserGuid,
            PeriodStart: shiftStart,
            PeriodEnd: shiftEnd,
            OpeningFloat: 40m,
            CountedCash: 165m,
            Notes: "Turno mañana cerrado"));

        Assert.False(saved.IsPreview);
        Assert.True(saved.Id > 0);
        Assert.Equal($"#CJ-{saved.Id:0000}", saved.FolioCode);
        Assert.Equal(5m, saved.CashDifference);
        Assert.Equal("Sobrante", saved.DifferenceStatusLabel);

        var reloaded = closures.GetClosureById(saved.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(160m, reloaded!.ExpectedCash);
        Assert.Equal(165m, reloaded.CountedCash);
        Assert.Equal("USD", reloaded.CurrencyCode);
    }

    [Fact]
    public void PreviewClosure_ExcludesPendingStoppedReturnedDispatchesCancelledCreditsAndCourierShipping()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var product = new Product("Aceite 1L", "SKU-CJ-EX", "Alimentos", null, 5m, 20m, minStock: 5);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 100, "Stock inicial");

        var start = DateTime.Now.AddMinutes(-5);

        // 1. Approved COD dispatch where customer pays courier shipping separately -> only product subtotal (2 * 20 = 40) enters store cash.
        var approvedCod = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 2, "Cliente COD", "Calle 1", DispatchPaymentMethod.CashOnDelivery,
            CustomShippingFee: 8m,
            ShippingPaidByCustomerOnDelivery: true));
        dispatches.ApproveDispatch(approvedCod.Id, "Aprobado");

        // 2. PendingReview dispatch -> excluded until approved.
        _ = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 3, "Cliente Pendiente", "Calle 2", DispatchPaymentMethod.CashOnDelivery));

        // 3. Stopped dispatch -> excluded.
        var stopped = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 2, "Cliente Detenido", "Calle 3", DispatchPaymentMethod.Prepaid,
            ReferenceCode: "TRF-BAD", SalePaymentMethod: PaymentMethodType.Transfer));
        dispatches.StopDispatch(stopped.Id, "Comprobante falso");

        // 4. Cancelled store credit sale -> excluded.
        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 900100200", "Cliente Anulado", 10_000m);
        inventory.RegisterMovement(new StockMovementRequest(
            product.Id, MovementType.Exit, 5, "Crédito anulado",
            PaymentMethod: PaymentMethodType.StoreCredit,
            CustomerName: "Cliente Anulado",
            CustomerDocument: "CC 900100200"));
        var credit = credits.GetAccounts().Single();
        credits.CancelCredit(credit.Id, "Anulación de prueba");

        var end = DateTime.Now.AddMinutes(1);
        var preview = closures.PreviewClosure(new CashClosurePreviewRequest(admin.UserGuid, start, end));

        Assert.Equal(1, preview.SalesCount);
        Assert.Equal(40m, preview.CashSalesAmount);
        Assert.Equal(40m, preview.ExpectedCash);
        Assert.Equal(0m, preview.TransferAmount);
        Assert.Equal(0m, preview.StoreCreditSalesAmount);
    }

    [Fact]
    public void ConsecutiveShifts_PreventOverlap_AndSuggestNextNonOverlappingStart()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var product = new Product("Arroz 1kg", "SKU-CJ-SH", "Alimentos", null, 2m, 10m, minStock: 5);
        productRepo.Add(product);

        var today = DateTime.Today;
        var shift1Start = today.AddHours(8);
        var shift1End = today.AddHours(13);

        movementRepo.Add(new StockMovement(
            product.Id, 3, MovementType.Exit, "Venta mañana", today.AddHours(10),
            performedByGuid: admin.UserGuid, performedByName: admin.DisplayName,
            paymentMethod: PaymentMethodType.Cash, unitPrice: 10m, netAmount: 30m, currencyCode: "USD"));

        closures.RegisterClosure(new RegisterCashClosureRequest(
            admin.UserGuid, shift1Start, shift1End, OpeningFloat: 10m, CountedCash: 40m, Notes: "Mañana"));

        // Overlapping shift must be rejected.
        Assert.Throws<InvalidOperationException>(() => closures.RegisterClosure(
            new RegisterCashClosureRequest(admin.UserGuid, today.AddHours(12), today.AddHours(18), 0m, 0m)));

        // Suggested start for shift 2 advances 1 tick past shift1End so boundary sales are never double-counted.
        var suggestedShift2Start = closures.GetSuggestedPeriodStart(admin.UserGuid, today.AddHours(19));
        Assert.Equal(shift1End.AddTicks(1), suggestedShift2Start);

        movementRepo.Add(new StockMovement(
            product.Id, 2, MovementType.Exit, "Venta tarde", today.AddHours(15),
            performedByGuid: admin.UserGuid, performedByName: admin.DisplayName,
            paymentMethod: PaymentMethodType.Cash, unitPrice: 10m, netAmount: 20m, currencyCode: "USD"));

        var shift2 = closures.RegisterClosure(new RegisterCashClosureRequest(
            admin.UserGuid, suggestedShift2Start, today.AddHours(19), OpeningFloat: 0m, CountedCash: 20m, Notes: "Tarde"));

        Assert.Equal(1, shift2.SalesCount);
        Assert.Equal(20m, shift2.CashSalesAmount);
        Assert.Equal(0m, shift2.CashDifference);
        Assert.Equal(2, closures.GetClosures(admin.UserGuid).Count);
    }

    [Fact]
    public void CashClosureService_EnforcesFailClosedRbacForSellersAndUnauthenticatedUsers()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var seller = users.CreateUser("vendedor1", "Ana Vendedora", "VendeSegura1!", UserRole.Seller);

        var start = DateTime.Today.AddHours(8);
        var end = DateTime.Today.AddHours(12);
        var adminClosure = closures.RegisterClosure(new RegisterCashClosureRequest(admin.UserGuid, start, end, 0m, 0m));

        // Unauthenticated calls must fail closed.
        auth.Logout();
        Assert.Throws<InvalidOperationException>(() => closures.PreviewClosure(new CashClosurePreviewRequest()));
        Assert.Throws<InvalidOperationException>(() => closures.GetClosures());

        // Seller can close own shift and see only own history, never another user's shift.
        auth.Login("vendedor1", "VendeSegura1!");
        var sellerClosure = closures.RegisterClosure(new RegisterCashClosureRequest(null, start, end, 15m, 15m, "Turno Ana"));
        Assert.Equal(seller.UserGuid, sellerClosure.EmployeeGuid);

        var sellerHistory = closures.GetClosures();
        Assert.Single(sellerHistory);
        Assert.Equal(seller.UserGuid, sellerHistory[0].EmployeeGuid);

        Assert.Throws<InvalidOperationException>(() => closures.PreviewClosure(new CashClosurePreviewRequest(admin.UserGuid, start, end)));
        Assert.Throws<InvalidOperationException>(() => closures.GetClosures(admin.UserGuid));
        Assert.Throws<InvalidOperationException>(() => closures.GetClosureById(adminClosure.Id));

        // Admin sees closures from both employees.
        auth.Logout();
        auth.Login("admin", "AdminSegura1!");
        Assert.Equal(2, closures.GetClosures().Count);
    }

    [Fact]
    public void CashClosureFormViewModel_ComputesLiveDifference_PersistsAndPrintsTicket_AndLoadsInAuditTab()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        users.CreateUser("vendedor1", "Ana Vendedora", "VendeSegura1!", UserRole.Seller);

        var product = new Product("Café 500g", "SKU-VM-CJ", "Alimentos", null, 10m, 25m, minStock: 5);
        productRepo.Add(product);
        movementRepo.Add(new StockMovement(
            product.Id, 4, MovementType.Exit, "Venta efectivo", DateTime.Now.AddMinutes(-2),
            performedByGuid: admin.UserGuid, performedByName: admin.DisplayName,
            paymentMethod: PaymentMethodType.Cash, unitPrice: 25m, netAmount: 100m, currencyCode: "USD"));

        CashClosureSummaryDto? printedClosure = null;
        var fakePrinter = new FakeCashClosurePrinter(c => printedClosure = c);

        var vm = new CashClosureFormViewModel(closures, auth, users, settings, fakePrinter);
        Assert.True(vm.CanSelectEmployee);
        Assert.False(vm.CanSubmit); // Counted cash is required before confirming.
        Assert.Equal(100m, vm.ExpectedCashAmount);
        Assert.Equal("Sin contar", vm.LiveDifferenceLabel);

        vm.OpeningFloatText = "20";
        Assert.Equal(120m, vm.ExpectedCashAmount);

        vm.CountedCashText = "125";
        Assert.True(vm.CanSubmit);
        Assert.Equal("Sobrante", vm.LiveDifferenceLabel);
        Assert.Equal("Surplus", vm.LiveDifferenceTone);

        bool? dialogResult = null;
        vm.RequestClose += saved => dialogResult = saved;
        vm.Notes = "Cierre verificado";
        vm.ConfirmClosureCommand.Execute(null);

        Assert.True(dialogResult);
        Assert.NotNull(vm.SavedClosure);
        Assert.NotNull(printedClosure);
        Assert.Equal(vm.SavedClosure!.Id, printedClosure!.Id);
        Assert.Equal(5m, vm.SavedClosure.CashDifference);

        // Verify AuditViewModel loads and filters the persisted closure in the CashClosures tab.
        var auditVm = provider.GetRequiredService<AuditViewModel>();
        auditVm.LoadData();
        auditVm.SelectCashClosuresTabCommand.Execute(null);
        Assert.True(auditVm.IsCashClosuresTab);
        Assert.Single(auditVm.CashClosures);
        Assert.Equal(vm.SavedClosure.FolioCode, auditVm.CashClosures[0].FolioCode);

        // Verify 80 mm thermal FlowDocument generation on an isolated STA thread without creating Application.Current.
        RunOnStaThread(() =>
        {
            var printer = new WpfPrinterService(settings, (_, _) => true);
            var doc = printer.BuildCashClosureDocument(vm.SavedClosure!, "Tienda Prueba");
            Assert.Equal(WpfPrinterService.ThermalPrintableWidthDips, doc.PageWidth);
            var fullText = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
            Assert.Contains("CIERRE DE CAJA POR TURNO", fullText);
            Assert.Contains(vm.SavedClosure.FolioCode, fullText);
            Assert.Contains("SOBRANTE", fullText);
            Assert.Contains("Firma empleado", fullText);
        });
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
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
    }

    private sealed class FakeCashClosurePrinter : IPrinterService
    {
        private readonly Action<CashClosureSummaryDto> _onPrint;

        public FakeCashClosurePrinter(Action<CashClosureSummaryDto> onPrint) => _onPrint = onPrint;

        public bool PrintMovementTicket(StockMovementDisplayDto movement, string? businessName = null, string? currencyCode = null) => false;

        public bool PrintCashClosureTicket(CashClosureSummaryDto closure, string? businessName = null)
        {
            _onPrint(closure);
            return true;
        }
    }

    private ServiceProvider BuildEmptyProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteDataContext>().InitializeSchema();
        return provider;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
