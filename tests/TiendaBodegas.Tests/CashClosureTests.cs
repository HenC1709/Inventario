using System.IO;
using System.Windows.Documents;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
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

        // 1. Approved COD dispatch where customer pays courier shipping separately -> NO income before collection;
        //    once collection is confirmed, only product subtotal (2 * 20 = 40) enters store cash.
        var approvedCod = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 2, "Cliente COD", "Calle 1", DispatchPaymentMethod.CashOnDelivery,
            CustomShippingFee: 8m,
            ShippingPaidByCustomerOnDelivery: true));
        dispatches.ApproveDispatch(approvedCod.Id, "Aprobado");
        Assert.Equal(0m, closures.PreviewClosure(new CashClosurePreviewRequest(admin.UserGuid, start, DateTime.Now.AddMinutes(1))).CashSalesAmount);
        dispatches.RegisterDispatchCollection(approvedCod.Id);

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
        Assert.Equal("$20.00", vm.OpeningFloatFormatted);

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

    [Fact]
    public void Reconciliation_AccountsForCreditBalanceExcess_ReturnChange_BalanceApplicationWithoutDoubleCount_AndBalanceRefunds()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var shift1Start = DateTime.Now.AddMinutes(-2);

        var credit1 = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente Saldo",
            OriginalAmount: 70m,
            ProductSummary: "Crédito 1",
            CustomerDocument: "CC 10203040"));

        var credit2 = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente Saldo",
            OriginalAmount: 50m,
            ProductSummary: "Crédito 2",
            CustomerDocument: "CC 10203040"));

        var credit3 = credits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente Saldo",
            OriginalAmount: 40m,
            ProductSummary: "Crédito 3",
            CustomerDocument: "CC 10203040"));

        // 1. Overpayment with CreditBalance: owes 70, hands 100 cash -> cashier keeps 100 (30 credit balance).
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            StoreCreditAccountId: credit1.Id,
            Amount: 100m,
            PaymentMethod: PaymentMethodType.Cash,
            OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        // 2. Overpayment with ReturnChange: owes 50, hands 60 cash, returns 10 change -> cashier keeps 50.
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            StoreCreditAccountId: credit2.Id,
            Amount: 60m,
            PaymentMethod: PaymentMethodType.Cash,
            OverpaymentHandling: OverpaymentHandlingMode.ReturnChange));

        // 3. Apply 15 of the 30 credit balance to credit3 -> MUST NOT count as new cash income.
        credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
            SourceAccountId: credit1.Id,
            TargetAccountId: credit3.Id,
            Amount: 15m));

        // 4. Refund remaining 15 credit balance: 10 in Cash, 5 in Transfer.
        credits.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
            StoreCreditAccountId: credit1.Id,
            Amount: 10m,
            PaymentMethod: PaymentMethodType.Cash,
            Notes: "Devolución parcial efectivo"));

        credits.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
            StoreCreditAccountId: credit1.Id,
            Amount: 5m,
            PaymentMethod: PaymentMethodType.Transfer,
            ReferenceCode: "TRF-DEV-1",
            Notes: "Devolución saldo transferencia"));

        var shift1End = DateTime.Now.AddSeconds(2);
        var preview = closures.PreviewClosure(new CashClosurePreviewRequest(
            EmployeeGuid: admin.UserGuid,
            PeriodStart: shift1Start,
            PeriodEnd: shift1End,
            OpeningFloat: 0m));

        // Cash inflow = 100 (credit1 + excess) + 50 (credit2 net of change) = 150.
        // Cash refunds = 10 (credit balance refund). Expected cash = 140.
        // Transfer net = -5 (credit balance transfer refund). Credit balance application of 15 adds 0.
        Assert.Equal(150m, preview.CashCreditPaymentsAmount);
        Assert.Equal(10m, preview.CashRefundsAmount);
        Assert.Equal(140m, preview.ExpectedCash);
        Assert.Equal(-5m, preview.TransferAmount);
    }

    [Fact]
    public void PrepaidDispatch_ConfirmedCollection_DoesNotDoubleCountOnApprovalOrMarkDispatched()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var seller = users.CreateUser("vendedor1", "Ana Vendedora", "VendeSegura1!", UserRole.Seller);

        var product = new Product("Café Especial", "SKU-ENV-CJ", "Alimentos", null, 10m, 30m, minStock: 5);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 20, "Stock inicial");

        // Seller creates a prepaid Transfer dispatch during Shift 1 (not yet collected).
        auth.Logout();
        auth.Login("vendedor1", "VendeSegura1!");
        var shift1Start = DateTime.Now.AddSeconds(-5);
        var pending = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            2,
            "Cliente Envío",
            "Calle 10",
            DispatchPaymentMethod.Prepaid,
            ReferenceCode: "TRF-ENV-1",
            CustomShippingFee: 5m,
            SalePaymentMethod: PaymentMethodType.Transfer));

        // Seller closes Shift 1 before payment collection is confirmed.
        Thread.Sleep(25);
        var shift1End = DateTime.Now;
        var shift1Preview = closures.PreviewClosure(new CashClosurePreviewRequest(seller.UserGuid, shift1Start, shift1End));
        Assert.Equal(0, shift1Preview.SalesCount);
        Assert.Equal(0m, shift1Preview.TransferAmount);
        Assert.True(shift1Preview.HasPendingDispatches);
        Assert.Equal(1, shift1Preview.PendingDispatchesCount);

        var shift1Saved = closures.RegisterClosure(new RegisterCashClosureRequest(
            seller.UserGuid, shift1Start, shift1End, OpeningFloat: 0m, CountedCash: 0m, Notes: "Turno 1"));

        // Shift 2: Seller confirms bank transfer collection; Owner then approves and marks dispatched.
        Thread.Sleep(25);
        var shift2Start = closures.GetSuggestedPeriodStart(seller.UserGuid, DateTime.Now.AddMinutes(5));
        var collected = dispatches.RegisterDispatchCollection(pending.Id);
        Assert.True(collected.IsCollected);
        Assert.Equal(seller.UserGuid, collected.CollectedByGuid);
        Assert.Equal(65m, collected.CollectedAmount);

        // Duplicate collection confirmation MUST be rejected.
        Assert.Throws<InvalidOperationException>(() => dispatches.RegisterDispatchCollection(pending.Id));

        auth.Logout();
        auth.Login("admin", "AdminSegura1!");
        dispatches.ApproveDispatch(pending.Id, "Comprobante verificado");

        Thread.Sleep(25);
        var shift2End = DateTime.Now;

        // Owner's closure does NOT receive the seller's collected transfer.
        var ownerPreview = closures.PreviewClosure(new CashClosurePreviewRequest(admin.UserGuid, shift1Start, shift2End));
        Assert.Equal(0, ownerPreview.SalesCount);
        Assert.Equal(0m, ownerPreview.TransferAmount);

        // Seller's Shift 2 captures the confirmed transfer once (2 * 30 + 5 = 65).
        var shift2Saved = closures.RegisterClosure(new RegisterCashClosureRequest(
            seller.UserGuid, shift2Start, shift2End, OpeningFloat: 0m, CountedCash: 0m, Notes: "Turno 2"));
        Assert.Equal(1, shift2Saved.SalesCount);
        Assert.Equal(65m, shift2Saved.TransferAmount);
        Assert.Equal(0, shift2Saved.PendingDispatchesCount);

        // Shift 3: Owner marks as Dispatched -> MUST NOT create a second income.
        Thread.Sleep(25);
        var shift3Start = closures.GetSuggestedPeriodStart(seller.UserGuid, DateTime.Now.AddMinutes(10));
        dispatches.MarkDispatched(pending.Id, "Entregado a mensajero");
        Thread.Sleep(25);
        var shift3End = DateTime.Now;

        var shift3Preview = closures.PreviewClosure(new CashClosurePreviewRequest(seller.UserGuid, shift3Start, shift3End));
        Assert.Equal(0, shift3Preview.SalesCount);
        Assert.Equal(0m, shift3Preview.TransferAmount);

        // Historical Shift 1 and Shift 2 snapshots remain completely immutable.
        Assert.Equal(0m, closures.GetClosureById(shift1Saved.Id)!.TransferAmount);
        Assert.Equal(65m, closures.GetClosureById(shift2Saved.Id)!.TransferAmount);
    }

    [Fact]
    public void CodDispatch_AttributesCashToCollectorOnNextBusinessDay_WithoutFictitiousIncomeWhenPending()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var sellerA = users.CreateUser("vendedorA", "Ana Vendedora", "VendeSegura1!", UserRole.Seller);
        var sellerB = users.CreateUser("vendedorB", "Bruno Cajero", "VendeSegura2!", UserRole.Seller);

        var product = new Product("Azúcar 1kg", "SKU-COD-DAY", "Alimentos", null, 5m, 25m, minStock: 5);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 20, "Stock inicial");

        var day1 = DateTime.Today.AddDays(-1);
        var day2 = DateTime.Today;

        // Seller A creates COD dispatch on Day 1; Owner approves and marks Dispatched.
        auth.Logout();
        auth.Login("vendedorA", "VendeSegura1!");
        var codOrder = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 2, "Cliente COD", "Calle 20", DispatchPaymentMethod.CashOnDelivery,
            CustomShippingFee: 10m, ShippingPaidByCustomerOnDelivery: false));

        auth.Logout();
        auth.Login("admin", "AdminSegura1!");
        dispatches.ApproveDispatch(codOrder.Id, "Ticket impreso");
        dispatches.MarkDispatched(codOrder.Id, "Con mensajero");

        // Before cash is collected, NONE of the users (Seller A, Seller B, or Owner) have fictitious cash income.
        Assert.Equal(0m, closures.PreviewClosure(new CashClosurePreviewRequest(sellerA.UserGuid, day1, day2.AddHours(23))).CashSalesAmount);
        Assert.Equal(0m, closures.PreviewClosure(new CashClosurePreviewRequest(sellerB.UserGuid, day1, day2.AddHours(23))).CashSalesAmount);
        Assert.Equal(0m, closures.PreviewClosure(new CashClosurePreviewRequest(admin.UserGuid, day1, day2.AddHours(23))).CashSalesAmount);

        // Seller B closes Day 1 at 18:00.
        auth.Logout();
        auth.Login("vendedorB", "VendeSegura2!");
        var day1ClosureB = closures.RegisterClosure(new RegisterCashClosureRequest(
            sellerB.UserGuid, day1.AddHours(8), day1.AddHours(18), OpeningFloat: 0m, CountedCash: 0m, Notes: "Cierre Día 1"));

        // Courier delivers cash to Seller B on Day 2 at 10:00 (2 * 25 + 10 shipping = 60).
        var collectedAtDay2 = day2.AddHours(10);
        var collected = dispatches.RegisterDispatchCollection(codOrder.Id, PaymentMethodType.Cash, collectedAtDay2);
        Assert.Equal(sellerB.UserGuid, collected.CollectedByGuid);
        Assert.Equal(60m, collected.CollectedAmount);

        // GetSuggestedPeriodStart for Seller B resumes continuously after Day 1 18:00 (no inter-day gap).
        var suggestedStart = closures.GetSuggestedPeriodStart(sellerB.UserGuid, day2.AddHours(18));
        Assert.Equal(day1.AddHours(18).AddTicks(1), suggestedStart);

        var day2ClosureB = closures.RegisterClosure(new RegisterCashClosureRequest(
            sellerB.UserGuid, suggestedStart, day2.AddHours(18), OpeningFloat: 0m, CountedCash: 60m, Notes: "Cierre Día 2"));

        Assert.Equal(1, day2ClosureB.SalesCount);
        Assert.Equal(60m, day2ClosureB.CashSalesAmount);
        Assert.Equal(0m, day2ClosureB.CashDifference);

        // Seller A (creator) and Owner (approver) still have 0m; Seller B's historical Day 1 closure stayed immutable.
        auth.Logout();
        auth.Login("admin", "AdminSegura1!");
        Assert.Equal(0m, closures.PreviewClosure(new CashClosurePreviewRequest(sellerA.UserGuid, day1, day2.AddHours(23))).CashSalesAmount);
        Assert.Equal(0m, closures.PreviewClosure(new CashClosurePreviewRequest(admin.UserGuid, day1, day2.AddHours(23))).CashSalesAmount);
        Assert.Equal(0m, closures.GetClosureById(day1ClosureB.Id)!.CashSalesAmount);
    }

    [Fact]
    public void DispatchCancellationAndReturn_DeductCashOnlyWhenPreviouslyCollected_PreservingHistoricalClosures()
    {
        using var provider = BuildEmptyProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var product = new Product("Chocolate 500g", "SKU-COD-RET", "Alimentos", null, 8m, 20m, minStock: 5);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 20, "Stock inicial");

        var shift1Start = DateTime.Now.AddMinutes(-2);

        // 1. Uncollected COD dispatch is approved and then stopped -> NO money deducted from cash closure and stock restored.
        var uncollectedOrder = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Cliente Cancelado", "Calle 1", DispatchPaymentMethod.CashOnDelivery));
        Assert.Equal(19, inventory.GetTotalStockByProduct(product.Id));
        dispatches.ApproveDispatch(uncollectedOrder.Id, "Aprobado");
        var stoppedUncollected = dispatches.StopDispatch(uncollectedOrder.Id, "Cliente canceló antes de pagar");
        Assert.False(stoppedUncollected.IsCollected);
        Assert.False(stoppedUncollected.IsRefunded);
        Assert.False(stoppedUncollected.IsRefundPending);
        Assert.Equal(20, inventory.GetTotalStockByProduct(product.Id));
        Assert.Throws<InvalidOperationException>(() =>
            dispatches.RegisterDispatchRefund(uncollectedOrder.Id, PaymentMethodType.Cash));

        // 2. Collected COD dispatch (2 * 20 = 40) is collected in Shift 1, then closed immutably.
        var collectedOrder = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 2, "Cliente Devolución", "Calle 2", DispatchPaymentMethod.CashOnDelivery));
        Assert.Equal(18, inventory.GetTotalStockByProduct(product.Id));
        dispatches.ApproveDispatch(collectedOrder.Id, "Aprobado");
        dispatches.MarkDispatched(collectedOrder.Id, "Enviado");
        dispatches.RegisterDispatchCollection(collectedOrder.Id);

        Thread.Sleep(25);
        var shift1End = DateTime.Now;
        var shift1Saved = closures.RegisterClosure(new RegisterCashClosureRequest(
            admin.UserGuid, shift1Start, shift1End, OpeningFloat: 0m, CountedCash: 40m, Notes: "Turno 1 cobrado"));
        Assert.Equal(40m, shift1Saved.CashSalesAmount);
        Assert.Equal(0m, shift1Saved.CashRefundsAmount);

        // 3. In Shift 2, customer returns the order: strictly logistic + stock restoration, NO automatic cash refund.
        Thread.Sleep(25);
        var shift2Start = closures.GetSuggestedPeriodStart(admin.UserGuid, DateTime.Now.AddMinutes(5));
        var returnedCollected = dispatches.ReturnDispatch(collectedOrder.Id, "Empaque dañado, mercancía devuelta");
        Assert.True(returnedCollected.IsCollected);
        Assert.False(returnedCollected.IsRefunded);
        Assert.True(returnedCollected.IsRefundPending);
        Assert.True(returnedCollected.CanRegisterRefund);
        Assert.Equal("Reembolso pendiente", returnedCollected.CollectionStatusLabel);
        Assert.Equal(20, inventory.GetTotalStockByProduct(product.Id));

        Thread.Sleep(25);
        var shift2End = DateTime.Now;
        var shift2Saved = closures.RegisterClosure(new RegisterCashClosureRequest(
            admin.UserGuid, shift2Start, shift2End, OpeningFloat: 50m, CountedCash: 50m, Notes: "Turno 2 solo devolución logística"));
        Assert.Equal(0m, shift2Saved.CashSalesAmount);
        Assert.Equal(0m, shift2Saved.CashRefundsAmount);
        Assert.Equal(50m, shift2Saved.ExpectedCash);

        // 4. On a later commercial day (Shift 3), the effective monetary refund is confirmed in Cash.
        var nextDayRefundTime = shift2End.Date.AddDays(1).AddHours(11);
        var refunded = dispatches.RegisterDispatchRefund(collectedOrder.Id, PaymentMethodType.Cash, nextDayRefundTime);
        Assert.True(refunded.IsRefunded);
        Assert.False(refunded.IsRefundPending);
        Assert.False(refunded.CanRegisterRefund);
        Assert.Equal("Reembolso confirmado", refunded.CollectionStatusLabel);
        Assert.Equal(PaymentMethodType.Cash, refunded.RefundedPaymentMethod);
        Assert.Equal(admin.UserGuid, refunded.RefundedByGuid);
        Assert.Equal(20, inventory.GetTotalStockByProduct(product.Id));

        var shift3Start = closures.GetSuggestedPeriodStart(admin.UserGuid, nextDayRefundTime.AddHours(6));
        var shift3Preview = closures.PreviewClosure(new CashClosurePreviewRequest(
            admin.UserGuid, shift3Start, nextDayRefundTime.AddHours(6), OpeningFloat: 50m));
        Assert.Equal(0m, shift3Preview.CashSalesAmount);
        Assert.Equal(40m, shift3Preview.CashRefundsAmount);
        Assert.Equal(10m, shift3Preview.ExpectedCash);

        // Historical Shift 1 and Shift 2 closures remained completely unchanged.
        var reloadedShift1 = closures.GetClosureById(shift1Saved.Id)!;
        Assert.Equal(40m, reloadedShift1.CashSalesAmount);
        Assert.Equal(0m, reloadedShift1.CashRefundsAmount);
        var reloadedShift2 = closures.GetClosureById(shift2Saved.Id)!;
        Assert.Equal(0m, reloadedShift2.CashRefundsAmount);
    }

    [Fact]
    public void DispatchRefund_TransferCollectedAndCashRefunded_ByDistinctAuthorizedUser_ReconcilesEffectiveMethodAndActor()
    {
        var dbDir = Path.Combine(_tempDirectory, "refund-distinct-actors");
        Directory.CreateDirectory(dbDir);

        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(dbDir);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteDataContext>().InitializeSchema();

        var realAuth = provider.GetRequiredService<IAuthService>();
        var userService = provider.GetRequiredService<IUserService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var owner = realAuth.RegisterInitialAdministrator("owner", "Dueño Logístico", "AdminSegura1!");
        var seller = userService.CreateUser("seller1", "Ana Vendedora", "ClaveSegura1!");
        var product = new Product("Café Molido 1kg", "SKU-REF-TR", "Alimentos", null, 15m, 30m, minStock: 5);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 10, "Stock inicial");

        // Seller cannot authorize or register dispatch refunds.
        var dispatchRepo = provider.GetRequiredService<IDispatchRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var storeCreditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var unitOfWork = provider.GetRequiredService<IUnitOfWork>();

        var adminFinance = new User(
            username: "admin_caja",
            displayName: "Admin Caja",
            passwordHash: "hash",
            role: UserRole.Administrator,
            isActive: true,
            userGuid: Guid.NewGuid(),
            isOwner: false);

        var switchableAuth = new SwitchableAuthStub(owner);
        var dispatches = new DispatchManager(
            dispatchRepo,
            productRepo,
            movementRepo,
            settingsService,
            authService: switchableAuth,
            storeCreditRepository: storeCreditRepo,
            unitOfWork: unitOfWork);
        var closures = new CashClosureManager(
            provider.GetRequiredService<ICashClosureRepository>(),
            movementRepo,
            productRepo,
            provider.GetRequiredService<IUserRepository>(),
            dispatchRepository: dispatchRepo,
            storeCreditRepository: storeCreditRepo,
            settingsService: settingsService,
            authService: switchableAuth);

        var day1 = DateTime.Today.AddDays(-2);
        var day2 = DateTime.Today.AddDays(-1);

        // 1. Prepaid Transfer dispatch (2 * 30 + 5 = 65) collected by Owner via Transfer on Day 1.
        var transferOrder = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 2, "Cliente Transferencia", "Calle 10",
            DispatchPaymentMethod.Prepaid,
            ReferenceCode: "TX-8801",
            SalePaymentMethod: PaymentMethodType.Transfer,
            CustomShippingFee: 5m));
        dispatches.RegisterDispatchCollection(transferOrder.Id, PaymentMethodType.Transfer, day1.AddHours(10));
        dispatches.ApproveDispatch(transferOrder.Id, "Transferencia verificada");
        dispatches.MarkDispatched(transferOrder.Id, "Enviado");

        var day1OwnerPreview = closures.PreviewClosure(new CashClosurePreviewRequest(
            owner.UserGuid, day1.AddHours(8), day1.AddHours(18)));
        Assert.Equal(65m, day1OwnerPreview.TransferAmount);
        Assert.Equal(0m, day1OwnerPreview.CashSalesAmount);
        Assert.Equal(0m, day1OwnerPreview.CashRefundsAmount);

        // 2. Owner registers logistic return -> stock restored (10), zero refund yet.
        var returned = dispatches.ReturnDispatch(transferOrder.Id, "Cliente devolvió el paquete");
        Assert.Equal(owner.UserGuid, returned.ReviewedByGuid);
        Assert.False(returned.IsRefunded);
        Assert.True(returned.IsRefundPending);
        Assert.Equal(10, inventory.GetTotalStockByProduct(product.Id));

        // 3. Seller attempting RegisterDispatchRefund is rejected.
        switchableAuth.SetCurrentUser(seller);
        Assert.Throws<InvalidOperationException>(() =>
            dispatches.RegisterDispatchRefund(transferOrder.Id, PaymentMethodType.Cash, day2.AddHours(11)));

        // 4. Distinct authorized Admin (Admin Caja) confirms refund in Cash (different from original Transfer!).
        switchableAuth.SetCurrentUser(adminFinance);
        var refunded = dispatches.RegisterDispatchRefund(transferOrder.Id, PaymentMethodType.Cash, day2.AddHours(11));
        Assert.True(refunded.IsRefunded);
        Assert.Equal(adminFinance.UserGuid, refunded.RefundedByGuid);
        Assert.Equal("Admin Caja", refunded.RefundedByName);
        Assert.Equal(PaymentMethodType.Cash, refunded.RefundedPaymentMethod);
        Assert.Equal(owner.UserGuid, refunded.ReviewedByGuid);

        // 5. Day 2 closure attributes 65m Cash refund strictly to Admin Caja (not Owner, and NOT Transfer!).
        var day2FinancePreview = closures.PreviewClosure(new CashClosurePreviewRequest(
            adminFinance.UserGuid, day2.AddHours(8), day2.AddHours(18), OpeningFloat: 100m));
        Assert.Equal(65m, day2FinancePreview.CashRefundsAmount);
        Assert.Equal(0m, day2FinancePreview.TransferAmount);
        Assert.Equal(35m, day2FinancePreview.ExpectedCash);

        var day2OwnerPreview = closures.PreviewClosure(new CashClosurePreviewRequest(
            owner.UserGuid, day2.AddHours(8), day2.AddHours(18), OpeningFloat: 100m));
        Assert.Equal(0m, day2OwnerPreview.CashRefundsAmount);
        Assert.Equal(0m, day2OwnerPreview.TransferAmount);

        // 6. StoreCredit dispatch rejects RegisterDispatchRefund (preserves Cartera flow).
        switchableAuth.SetCurrentUser(owner);
        var creditDispatch = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Cliente Fiado", "Calle 20",
            DispatchPaymentMethod.Prepaid,
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "CC 1020304050"));
        dispatches.StopDispatch(creditDispatch.Id, "Cancelado");
        Assert.Throws<InvalidOperationException>(() =>
            dispatches.RegisterDispatchRefund(creditDispatch.Id, PaymentMethodType.Cash));
    }

    [Fact]
    public async Task DispatchRefund_ConcurrentConfirmations_AllowExactlyOneRefundAndPreserveInventory()
    {
        var dbDir = Path.Combine(_tempDirectory, "refund-concurrent");
        Directory.CreateDirectory(dbDir);

        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(dbDir);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteDataContext>().InitializeSchema();

        var auth = provider.GetRequiredService<IAuthService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var closures = provider.GetRequiredService<ICashClosureService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Dueño", "AdminSegura1!");
        var product = new Product("Aceite 1L", "SKU-CONC-REF", "Alimentos", null, 10m, 25m, minStock: 2);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 10, "Stock inicial");

        var order = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 2, "Cliente Concurrente", "Calle 5", DispatchPaymentMethod.CashOnDelivery));
        dispatches.ApproveDispatch(order.Id, "OK");
        dispatches.MarkDispatched(order.Id, "En ruta");
        dispatches.RegisterDispatchCollection(order.Id, PaymentMethodType.Cash, DateTime.Now.AddHours(-2));
        dispatches.ReturnDispatch(order.Id, "Devuelto");
        Assert.Equal(10, inventory.GetTotalStockByProduct(product.Id));

        // Build two independent service providers sharing the same SQLite file to exercise real concurrent writes.
        var sp1Services = new ServiceCollection();
        sp1Services.AddTiendaBodegasServices(dbDir);
        sp1Services.AddOfflineTestExchangeRates();
        using var sp1 = sp1Services.BuildServiceProvider();
        sp1.GetRequiredService<IAuthService>().Login("admin", "AdminSegura1!");

        var sp2Services = new ServiceCollection();
        sp2Services.AddTiendaBodegasServices(dbDir);
        sp2Services.AddOfflineTestExchangeRates();
        using var sp2 = sp2Services.BuildServiceProvider();
        sp2.GetRequiredService<IAuthService>().Login("admin", "AdminSegura1!");

        var refundStart = DateTime.Now.AddMinutes(-1);
        using var gate = new ManualResetEventSlim(false);
        var task1 = Task.Run(() =>
        {
            gate.Wait();
            return sp1.GetRequiredService<IDispatchService>().RegisterDispatchRefund(order.Id, PaymentMethodType.Cash);
        });
        var task2 = Task.Run(() =>
        {
            gate.Wait();
            return sp2.GetRequiredService<IDispatchService>().RegisterDispatchRefund(order.Id, PaymentMethodType.Cash);
        });

        gate.Set();

        var successes = 0;
        var failures = 0;
        foreach (var task in new[] { task1, task2 })
        {
            try
            {
                await task;
                successes++;
            }
            catch (InvalidOperationException)
            {
                failures++;
            }
        }

        Assert.Equal(1, successes);
        Assert.Equal(1, failures);

        // Sequential duplicate refund is also rejected, stock remains intact (10), and closure counts 50m once.
        Assert.Throws<InvalidOperationException>(() =>
            dispatches.RegisterDispatchRefund(order.Id, PaymentMethodType.Cash));
        Assert.Equal(10, inventory.GetTotalStockByProduct(product.Id));

        var preview = closures.PreviewClosure(new CashClosurePreviewRequest(
            admin.UserGuid, refundStart, DateTime.Now.AddMinutes(1), OpeningFloat: 100m));
        Assert.Equal(50m, preview.CashRefundsAmount);
        Assert.Equal(50m, preview.ExpectedCash);
    }

    [Fact]
    public void MigrationV29_OnPopulatedV28Database_PreservesLegacyDispatchesAndClosuresWithoutFabricatingCollectionDates()
    {
        var dbDir = Path.Combine(_tempDirectory, "v28-upgrade");
        Directory.CreateDirectory(dbDir);

        // 1. Seed a populated database and roll SchemaVersions + Dispatches back to a real v28 state.
        using (var context = new TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteDataContext(dbDir))
        {
            context.InitializeSchema();
            using var conn = context.CreateRawOpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA foreign_keys = OFF;
                DELETE FROM SchemaVersions WHERE Version >= 29;
                CREATE TABLE Dispatches_V28 (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CreatedAt TEXT NOT NULL,
                    UpdatedAt TEXT NOT NULL,
                    MovementId INTEGER NOT NULL,
                    ProductId INTEGER NOT NULL,
                    ProductSku TEXT NOT NULL,
                    ProductName TEXT NOT NULL,
                    Quantity INTEGER NOT NULL,
                    UnitPrice TEXT NOT NULL,
                    SubtotalAmount TEXT NOT NULL,
                    DistanceKm TEXT NOT NULL,
                    EstimatedMinutes INTEGER NOT NULL,
                    ShippingFee TEXT NOT NULL,
                    TotalAmount TEXT NOT NULL,
                    PaymentMethod INTEGER NOT NULL,
                    Status INTEGER NOT NULL,
                    RecipientName TEXT NOT NULL,
                    DestinationAddress TEXT NOT NULL,
                    ReferenceCode TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    CreatedBy TEXT NOT NULL DEFAULT '',
                    ReviewedBy TEXT NOT NULL DEFAULT '',
                    ReviewNotes TEXT NOT NULL DEFAULT '',
                    StockRestored INTEGER NOT NULL DEFAULT 0,
                    OriginChannel TEXT NOT NULL DEFAULT '',
                    PaymentPlatform TEXT NOT NULL DEFAULT '',
                    ProofFilePath TEXT NOT NULL DEFAULT '',
                    CourierName TEXT NOT NULL DEFAULT '',
                    ShippingPaidByCustomerOnDelivery INTEGER NOT NULL DEFAULT 0,
                    CreatedByGuid TEXT NOT NULL DEFAULT '',
                    ReviewedByGuid TEXT NOT NULL DEFAULT '',
                    SalePaymentMethod INTEGER NOT NULL DEFAULT 0,
                    CommissionPercent TEXT NOT NULL DEFAULT '0',
                    CommissionAmount TEXT NOT NULL DEFAULT '0',
                    FeeAddedToCustomer INTEGER NOT NULL DEFAULT 0,
                    CurrencyCode TEXT NOT NULL DEFAULT 'USD'
                );
                DROP TABLE Dispatches;
                ALTER TABLE Dispatches_V28 RENAME TO Dispatches;
                PRAGMA foreign_keys = ON;
                """;
            cmd.ExecuteNonQuery();

            // Insert a legacy product, entry stock, exit movements, an approved (indeterminate) COD dispatch,
            // a pending (provably uncollected) COD dispatch, and a historical CashClosure under v28.
            using var seed = conn.CreateCommand();
            var legacyGuid = Guid.NewGuid().ToString("D");
            seed.CommandText = """
                INSERT INTO Products (Id, Name, SKU, Category, SupplierId, PurchasePrice, SalePrice, MinStock)
                VALUES (1, 'Harina 1kg', 'SKU-LEG-28', 'Alimentos', NULL, '5', '15', 2);
                INSERT INTO StockMovements (Id, ProductId, Quantity, MovementType, Notes, Date, PerformedByGuid, PerformedByName, PaymentMethod, UnitPrice, NetAmount, CurrencyCode, OriginType)
                VALUES (10, 1, 20, 0, 'Stock inicial v28', '2026-12-20T08:00:00.0000000', @Guid, 'Admin', 0, '5', '100', 'USD', 0);
                INSERT INTO StockMovements (Id, ProductId, Quantity, MovementType, Notes, Date, PerformedByGuid, PerformedByName, PaymentMethod, UnitPrice, NetAmount, CurrencyCode, OriginType)
                VALUES (1, 1, 2, 1, 'Reserva envío legacy aprobado', '2026-12-20T10:00:00.0000000', @Guid, 'Admin', 0, '15', '30', 'USD', 2);
                INSERT INTO StockMovements (Id, ProductId, Quantity, MovementType, Notes, Date, PerformedByGuid, PerformedByName, PaymentMethod, UnitPrice, NetAmount, CurrencyCode, OriginType)
                VALUES (2, 1, 1, 1, 'Reserva envío legacy pendiente', '2026-12-20T11:00:00.0000000', @Guid, 'Admin', 0, '15', '15', 'USD', 2);
                INSERT INTO Dispatches (
                    Id, CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity,
                    UnitPrice, SubtotalAmount, DistanceKm, EstimatedMinutes, ShippingFee, TotalAmount,
                    PaymentMethod, Status, RecipientName, DestinationAddress, ReferenceCode, Notes,
                    CreatedBy, ReviewedBy, ReviewNotes, StockRestored,
                    OriginChannel, PaymentPlatform, ProofFilePath, CourierName, ShippingPaidByCustomerOnDelivery,
                    CreatedByGuid, ReviewedByGuid, SalePaymentMethod, CommissionPercent, CommissionAmount, FeeAddedToCustomer, CurrencyCode
                )
                VALUES (
                    1, '2026-12-20T10:00:00.0000000', '2026-12-20T10:15:00.0000000', 1, 1, 'SKU-LEG-28', 'Harina 1kg', 2,
                    '15', '30', '2', 10, '0', '30',
                    0, 1, 'Cliente Legacy Aprobado', 'Calle Antigua 1', '', '',
                    'Admin', 'Admin', 'Aprobado v28', 0,
                    '', '', '', '', 0,
                    @Guid, @Guid, 0, '0', '0', 0, 'USD'
                );
                INSERT INTO Dispatches (
                    Id, CreatedAt, UpdatedAt, MovementId, ProductId, ProductSku, ProductName, Quantity,
                    UnitPrice, SubtotalAmount, DistanceKm, EstimatedMinutes, ShippingFee, TotalAmount,
                    PaymentMethod, Status, RecipientName, DestinationAddress, ReferenceCode, Notes,
                    CreatedBy, ReviewedBy, ReviewNotes, StockRestored,
                    OriginChannel, PaymentPlatform, ProofFilePath, CourierName, ShippingPaidByCustomerOnDelivery,
                    CreatedByGuid, ReviewedByGuid, SalePaymentMethod, CommissionPercent, CommissionAmount, FeeAddedToCustomer, CurrencyCode
                )
                VALUES (
                    2, '2026-12-20T11:00:00.0000000', '2026-12-20T11:00:00.0000000', 2, 1, 'SKU-LEG-28', 'Harina 1kg', 1,
                    '15', '15', '2', 10, '0', '15',
                    0, 0, 'Cliente Legacy Pendiente', 'Calle Antigua 2', '', '',
                    'Admin', '', '', 0,
                    '', '', '', '', 0,
                    @Guid, '', 0, '0', '0', 0, 'USD'
                );
                INSERT INTO CashClosures (
                    EmployeeGuid, EmployeeName, PeriodStart, PeriodEnd, ClosedAt, CurrencyCode,
                    OpeningFloat, CashSalesAmount, CashCreditPaymentsAmount, CashRefundsAmount,
                    ExpectedCash, CountedCash, CashDifference, TransferAmount, CardAmount,
                    AddiAmount, SistecreditoAmount, StoreCreditSalesAmount,
                    SalesCount, CreditPaymentsCount, Notes, ClosedByGuid, ClosedByName
                )
                VALUES (
                    @Guid, 'Admin', '2026-12-20T08:00:00.0000000', '2026-12-20T18:00:00.0000000', '2026-12-20T18:05:00.0000000', 'USD',
                    '0', '30', '0', '0', '30', '30', '0', '0', '0', '0', '0', '0', 1, 0, 'Histórico v28', @Guid, 'Admin'
                );
                """;
            seed.Parameters.AddWithValue("@Guid", legacyGuid);
            seed.ExecuteNonQuery();
        }

        // 2. Re-open on v29 -> migration runs non-destructively without fabricating dates or allowing duplicate income.
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(dbDir);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        var upgradedContext = provider.GetRequiredService<TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteDataContext>();
        upgradedContext.InitializeSchema();

        Assert.Equal(Enumerable.Range(1, 29).ToArray(),
            TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteSchemaMigrator.GetAppliedVersions(upgradedContext).ToArray());

        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var allMigrated = dispatchService.GetDispatches().OrderBy(d => d.Id).ToList();
        Assert.Equal(2, allMigrated.Count);

        // Indeterminate legacy Approved dispatch: flagged IsLegacyPreV29, explicit status, ordinary collection blocked.
        var legacyApproved = allMigrated[0];
        Assert.Equal(DispatchStatus.Approved, legacyApproved.Status);
        Assert.True(legacyApproved.IsLegacyPreV29);
        Assert.False(legacyApproved.IsCollected);
        Assert.Null(legacyApproved.CollectedAt);
        Assert.Null(legacyApproved.CollectedByGuid);
        Assert.Null(legacyApproved.CollectedAmount);
        Assert.False(legacyApproved.CanRegisterCollection);
        Assert.Equal("Histórico: cobro sin verificar", legacyApproved.CollectionStatusLabel);
        Assert.Equal("Legacy", legacyApproved.CollectionStatusTone);
        Assert.Throws<InvalidOperationException>(() => dispatchService.RegisterDispatchCollection(legacyApproved.Id));

        // Provably uncollected legacy PendingReview dispatch: NOT flagged legacy; can be approved and collected post-v29.
        var legacyPending = allMigrated[1];
        Assert.Equal(DispatchStatus.PendingReview, legacyPending.Status);
        Assert.False(legacyPending.IsLegacyPreV29);
        dispatchService.ApproveDispatch(legacyPending.Id, "Aprobado en v29");
        var collectedLegacyPending = dispatchService.RegisterDispatchCollection(legacyPending.Id);
        Assert.True(collectedLegacyPending.IsCollected);
        Assert.Equal(15m, collectedLegacyPending.CollectedAmount);

        // New post-v29 dispatch has full traceability and normal collection allowed.
        var newDispatch = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            1, 1, "Cliente Nuevo v29", "Calle Nueva", DispatchPaymentMethod.CashOnDelivery));
        Assert.False(newDispatch.IsLegacyPreV29);
        var approvedNew = dispatchService.ApproveDispatch(newDispatch.Id, "Aprobado");
        Assert.True(approvedNew.CanRegisterCollection);
        var collectedNew = dispatchService.RegisterDispatchCollection(newDispatch.Id);
        Assert.True(collectedNew.IsCollected);
        Assert.Equal(15m, collectedNew.CollectedAmount);

        var closureRepo = provider.GetRequiredService<ICashClosureRepository>();
        var legacyClosure = Assert.Single(closureRepo.GetAll());
        Assert.Equal(30m, legacyClosure.CashSalesAmount);
        Assert.Equal("Histórico v28", legacyClosure.Notes);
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

    private sealed class SwitchableAuthStub : IAuthService
    {
        public event Action<User?>? CurrentUserChanged;
        public User? CurrentUser { get; private set; }

        public SwitchableAuthStub(User initialUser) => CurrentUser = initialUser;

        public void SetCurrentUser(User? user)
        {
            CurrentUser = user;
            CurrentUserChanged?.Invoke(user);
        }

        public bool HasAnyUser() => true;
        public User RegisterInitialAdministrator(string username, string displayName, string password) => throw new NotSupportedException();
        public User Login(string username, string password) => throw new NotSupportedException();
        public void Logout() => SetCurrentUser(null);
        public string? GetRememberedUsername() => null;
        public void SetRememberedUsername(string? username) { }
        public string? ConsumePendingRecoveryKey() => null;
        public string ResetAdminPasswordWithRecoveryKey(string username, string recoveryKey, string newPassword) => throw new NotSupportedException();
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
