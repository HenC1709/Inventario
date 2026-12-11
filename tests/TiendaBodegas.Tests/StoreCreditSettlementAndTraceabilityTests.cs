using System.IO;
using System.Windows.Documents;
using Microsoft.Data.Sqlite;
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
/// Comprehensive unit and integration tests for store credit liquidation, balance separation,
/// duplicate/concurrency guards, overpayment policies, compensating reversals with reactivation,
/// persistent financial audit logs, 80 mm settlement receipts with QR verification, and restart persistence.
/// </summary>
public sealed class StoreCreditSettlementAndTraceabilityTests : IDisposable
{
    private readonly string _tempDirectory;

    public StoreCreditSettlementAndTraceabilityTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowCreditSettlementTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void PartialPayments_UpdatePendingBalanceAndKeepAccountInActivePortfolio()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Ana Gómez",
            300m,
            "Compra a cuotas",
            CustomerDocument: "1020304050"));

        var payment1 = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id,
            120m,
            PaymentMethodType.Cash,
            Notes: "Cuota 1",
            OperationId: "OP-PARTIAL-1"));

        Assert.Equal(StoreCreditPaymentKind.Installment, payment1.EntryKind);
        Assert.False(payment1.IsSettlement);

        var active = Assert.Single(credits.GetAccounts(new StoreCreditFilter(ActiveOnly: true)));
        Assert.Equal(120m, active.PaidAmount);
        Assert.Equal(180m, active.RemainingBalance);
        Assert.Equal("Parcial", active.StatusLabel);
        Assert.True(active.IsPartiallyPaid);
        Assert.Null(active.SettledAt);

        var partialOnly = Assert.Single(credits.GetAccounts(new StoreCreditFilter(PartiallyPaidOnly: true)));
        Assert.Equal(created.Id, partialOnly.Id);

        var summary = credits.GetSummary();
        Assert.Equal(1, summary.OpenAccountsCount);
        Assert.Equal(1, summary.PartiallyPaidAccountsCount);
        Assert.Equal(0, summary.PaidAccountsCount);
        Assert.Equal(180m, summary.TotalReceivableBalance);
        Assert.Equal(300m, summary.TotalHistoricalGrantedAmount);
        Assert.Equal(120m, summary.TotalHistoricalRecoveredAmount);
    }

    [Fact]
    public void FullSettlement_SetsStatusLiquidadoZeroPendingLeavesActivePortfolioAndPersistsSettledAt()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Luis Pérez",
            250m,
            "Saldo crédito tienda",
            CustomerDocument: "1098765432"));

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 100m, PaymentMethodType.Transfer, "TRF-101", "Abono 1", OperationId: "OP-SET-1"));

        var finalPayment = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 150m, PaymentMethodType.Cash, "", "Liquidación", OperationId: "OP-SET-2"));

        Assert.True(finalPayment.IsSettlement);
        Assert.Equal(StoreCreditPaymentKind.Settlement, finalPayment.EntryKind);
        Assert.True(finalPayment.HasReceiptCode);

        // Must disappear from active portfolio and appear in settled history.
        Assert.Empty(credits.GetAccounts(new StoreCreditFilter(ActiveOnly: true)));
        var settled = Assert.Single(credits.GetAccounts(new StoreCreditFilter(Status: StoreCreditStatus.Paid)));
        Assert.Equal(StoreCreditStatus.Paid, settled.Status);
        Assert.Equal("Liquidado", settled.StatusLabel);
        Assert.Equal(0m, settled.RemainingBalance);
        Assert.Equal(250m, settled.PaidAmount);
        Assert.NotNull(settled.SettledAt);

        // Active debt KPI must be 0 while historical totals stay intact.
        var summary = credits.GetSummary();
        Assert.Equal(0, summary.OpenAccountsCount);
        Assert.Equal(1, summary.PaidAccountsCount);
        Assert.Equal(0m, summary.TotalReceivableBalance);
        Assert.Equal(250m, summary.TotalHistoricalGrantedAmount);
        Assert.Equal(250m, summary.TotalHistoricalRecoveredAmount);
        Assert.Equal(2, credits.GetPayments(created.Id).Count);
    }

    [Fact]
    public void RegisterPayment_OnSettledCredit_IsRejectedWithoutMutatingLedger()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Saldado",
            100m,
            "Crédito",
            CustomerDocument: "1011121314"));

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 100m, PaymentMethodType.Cash, OperationId: "OP-CLOSE-1"));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                created.Id, 10m, PaymentMethodType.Cash, OperationId: "OP-CLOSE-2")));

        Assert.Contains("liquidado", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Single(credits.GetPayments(created.Id));
    }

    [Fact]
    public void RegisterPayment_DuplicateOperationIdOrDuplicateReferenceOrImmediateRepeat_IsRejected()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Duplicados",
            500m,
            "Crédito",
            CustomerDocument: "1020304050"));

        // 1. Duplicate explicit OperationId.
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 50m, PaymentMethodType.Cash, Notes: "Cuota 1", OperationId: "OP-DUP-1"));

        Assert.Throws<InvalidOperationException>(() =>
            credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                created.Id, 50m, PaymentMethodType.Cash, Notes: "Cuota 1", OperationId: "OP-DUP-1")));

        // 2. Duplicate reference + method + amount even with a different OperationId.
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 80m, PaymentMethodType.Transfer, ReferenceCode: "NEQ-9001", OperationId: "OP-DUP-2"));

        Assert.Throws<InvalidOperationException>(() =>
            credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                created.Id, 80m, PaymentMethodType.Transfer, ReferenceCode: "neq-9001", OperationId: "OP-DUP-3")));

        // 3. Immediate identical double-click without OperationId.
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 40m, PaymentMethodType.Cash, Notes: "Doble clic"));

        Assert.Throws<InvalidOperationException>(() =>
            credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                created.Id, 40m, PaymentMethodType.Cash, Notes: "Doble clic")));

        var account = credits.GetAccounts().Single(a => a.Id == created.Id);
        Assert.Equal(170m, account.PaidAmount);
        Assert.Equal(330m, account.RemainingBalance);
        Assert.Equal(3, credits.GetPayments(created.Id).Count);
    }

    [Fact]
    public async Task RegisterPayment_ConcurrentThreads_SerializeSafelyPreventingOverpaymentOrNegativeBalance()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Concurrente",
            100m,
            "Crédito",
            CustomerDocument: "1040506070"));

        using var barrier = new Barrier(2);
        var tasks = Enumerable.Range(1, 2).Select(index => Task.Run(() =>
        {
            barrier.SignalAndWait();
            try
            {
                credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                    created.Id,
                    100m,
                    PaymentMethodType.Cash,
                    Notes: $"Intento {index}",
                    OperationId: $"OP-CONC-{index}"));
                return (Succeeded: true, Error: (Exception?)null);
            }
            catch (Exception ex)
            {
                return (Succeeded: false, Error: ex);
            }
        })).ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r.Succeeded));
        Assert.Equal(1, results.Count(r => !r.Succeeded && r.Error is InvalidOperationException));

        var account = credits.GetAccounts().Single(a => a.Id == created.Id);
        Assert.Equal(StoreCreditStatus.Paid, account.Status);
        Assert.Equal(100m, account.PaidAmount);
        Assert.Equal(0m, account.RemainingBalance);
        Assert.Single(credits.GetPayments(created.Id));
    }

    [Fact]
    public void RegisterPayment_Overpayment_SupportsRejectReturnChangeAndAuthorizedCreditBalance()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        // 1. Default Reject policy rejects overpayment.
        var c1 = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Estricto", 100m, "Compra 1", CustomerDocument: "1001001001"));

        Assert.Throws<InvalidOperationException>(() =>
            credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                c1.Id, 130m, PaymentMethodType.Cash, OverpaymentHandling: OverpaymentHandlingMode.Reject)));

        // 2. Explicit ReturnChange settles exact balance and records change returned without negative balance.
        var changePayment = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            c1.Id, 130m, PaymentMethodType.Cash, OperationId: "OP-CHG-1", OverpaymentHandling: OverpaymentHandlingMode.ReturnChange));

        Assert.Equal(100m, changePayment.Amount);
        Assert.Equal(130m, changePayment.TenderedAmount);
        Assert.Equal(30m, changePayment.ExcessAmount);
        Assert.True(changePayment.IsSettlement);
        var settledC1 = credits.GetAccounts().Single(a => a.Id == c1.Id);
        Assert.Equal(0m, settledC1.RemainingBalance);
        Assert.Equal(0m, settledC1.CustomerCreditBalance);

        // 3. Explicit CreditBalance settles exact balance and records customer credit balance (saldo a favor).
        var c2 = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Saldo Favor", 200m, "Compra 2", CustomerDocument: "1002002002"));

        var creditBalPayment = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            c2.Id, 245m, PaymentMethodType.Transfer, "TRF-245", OperationId: "OP-FAV-1", OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        Assert.Equal(200m, creditBalPayment.Amount);
        Assert.Equal(245m, creditBalPayment.TenderedAmount);
        Assert.Equal(45m, creditBalPayment.ExcessAmount);
        Assert.True(creditBalPayment.IsSettlement);

        var settledC2 = credits.GetAccounts().Single(a => a.Id == c2.Id);
        Assert.Equal(StoreCreditStatus.Paid, settledC2.Status);
        Assert.Equal(0m, settledC2.RemainingBalance);
        Assert.Equal(45m, settledC2.CustomerCreditBalance);
        Assert.Equal(45m, credits.GetSummary().TotalCustomerCreditBalance);
    }

    [Fact]
    public void ReversePayment_CompensatingEntryRecalculatesBalanceAndReactivatesSettledCredit()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Reversión",
            200m,
            "Compra a cuotas",
            CustomerDocument: "1050607080"));

        var p1 = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 80m, PaymentMethodType.Cash, Notes: "Cuota 1", OperationId: "OP-REV-P1"));
        var p2 = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 120m, PaymentMethodType.Transfer, "TRF-REV", Notes: "Cuota 2", OperationId: "OP-REV-P2"));

        Assert.Equal(StoreCreditStatus.Paid, credits.GetAccounts().Single(a => a.Id == created.Id).Status);

        // Reverse the settling payment via compensating ledger entry -> reactivates the credit.
        var reversal = credits.ReversePayment(new ReverseStoreCreditPaymentRequest(
            created.Id, p2.Id, "Transferencia rechazada por banco", OperationId: "OP-REV-DO1"));

        Assert.Equal(-120m, reversal.Amount);
        Assert.Equal(StoreCreditPaymentKind.Reversal, reversal.EntryKind);
        Assert.Equal(p2.Id, reversal.ReversedPaymentId);

        // Cannot reverse the same payment twice.
        Assert.Throws<InvalidOperationException>(() =>
            credits.ReversePayment(new ReverseStoreCreditPaymentRequest(created.Id, p2.Id, "Segundo intento")));

        // Account is reactivated in active portfolio with recalculated balance and null SettledAt.
        var reactivated = Assert.Single(credits.GetAccounts(new StoreCreditFilter(ActiveOnly: true)));
        Assert.Equal(StoreCreditStatus.Open, reactivated.Status);
        Assert.Equal("Parcial", reactivated.StatusLabel);
        Assert.Equal(80m, reactivated.PaidAmount);
        Assert.Equal(120m, reactivated.RemainingBalance);
        Assert.Null(reactivated.SettledAt);
        Assert.Null(credits.GetSettlementReceipt(created.Id));

        // Original payment is preserved (never deleted) alongside the compensating reversal.
        var payments = credits.GetPayments(created.Id);
        Assert.Equal(3, payments.Count);
        Assert.Equal(80m, payments.Sum(p => p.Amount));
        Assert.True(payments.Single(p => p.Id == p2.Id).IsReversed);
        Assert.False(payments.Single(p => p.Id == p2.Id).CanReverse);
        Assert.True(payments.Single(p => p.Id == p1.Id).CanReverse);

        // Persistent audit logs and employee audit both reflect Settlement and Reactivation.
        var creditAudit = credits.GetAuditHistory(created.Id);
        Assert.Contains(creditAudit, e => e.EventType == "Settlement" && e.PreviousBalance == 120m && e.NewBalance == 0m);
        Assert.Contains(creditAudit, e => e.EventType == "Reactivation" && e.PreviousBalance == 0m && e.NewBalance == 120m
            && e.PreviousStatus == StoreCreditStatus.Paid && e.NewStatus == StoreCreditStatus.Open);

        var employeeEvents = audit.GetEmployeeAuditEvents(category: "Cartera");
        Assert.Contains(employeeEvents, e => e.ActionLabel.Contains("Liquidación", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(employeeEvents, e => e.ActionLabel.Contains("Reactivación", StringComparison.OrdinalIgnoreCase) && e.MonetaryAmount == -120m);
    }

    [Fact]
    public void SettlementReceipt_Generates80mmThermalTicketWithQrAndReprintsWithoutCreatingMovements()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Sofía Vargas",
            300m,
            "Electrodoméstico",
            CustomerDocument: "1030405060",
            CustomerPhone: "3105558899"));

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 100m, PaymentMethodType.Cash, Notes: "Cuota 1", OperationId: "OP-REC-1"));
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            created.Id, 200m, PaymentMethodType.Transfer, "NEQ-7711", Notes: "Pago final", OperationId: "OP-REC-2"));

        var paymentsBefore = credits.GetPayments(created.Id).Count;
        var auditsBefore = credits.GetAuditHistory(created.Id).Count;

        var receipt = credits.GetSettlementReceipt(created.Id);
        Assert.NotNull(receipt);
        Assert.Equal(created.Id, receipt!.CreditId);
        Assert.Equal("#CR-0001", receipt.CreditFolio);
        Assert.Equal("OP-REC-2", receipt.OperationId);
        Assert.Equal("Sofía Vargas", receipt.CustomerName);
        Assert.Equal(300m, receipt.OriginalAmount);
        Assert.Equal(100m, receipt.PreviousPaymentsTotal);
        Assert.Equal(200m, receipt.LastPaymentAmount);
        Assert.Equal(300m, receipt.TotalPaid);
        Assert.Equal(0m, receipt.RemainingBalance);
        Assert.Equal("Liquidado", receipt.CreditStatusLabel);
        Assert.Equal("Admin Principal", receipt.ResponsibleUserName);
        Assert.StartsWith("SF:LIQ|#CR-0001|", receipt.QrPayload);
        Assert.Equal(QrPayloadBuilder.VerificationCodeLength, receipt.VerificationCode.Length);

        // Verify QR verification works both by full QR payload and by 8-char fallback code.
        var scanFull = qrScanner.ResolveScannedText(receipt.QrPayload);
        Assert.Equal(QrScanResultKind.CreditSettlement, scanFull.Kind);
        Assert.True(scanFull.IsAuthentic);
        Assert.Equal(created.Id, scanFull.StoreCreditAccountId);

        var scanShort = qrScanner.ResolveScannedText(receipt.VerificationCode);
        Assert.Equal(QrScanResultKind.CreditSettlement, scanShort.Kind);
        Assert.True(scanShort.IsAuthentic);

        // Tampered verification code must be flagged.
        var tamperedPayload = receipt.QrPayload[..^8] + "00000000";
        if (string.Equals(tamperedPayload, receipt.QrPayload, StringComparison.Ordinal))
            tamperedPayload = receipt.QrPayload[..^8] + "FFFFFFFF";
        var scanTampered = qrScanner.ResolveScannedText(tamperedPayload);
        Assert.Equal(QrScanResultKind.Tampered, scanTampered.Kind);
        Assert.False(scanTampered.IsAuthentic);

        // Print and reprint twice on STA thread -> must produce valid 80 mm document and zero new DB rows.
        var printCount = 0;
        var receiptText = string.Empty;
        RunOnStaThread(() =>
        {
            var printer = new WpfPrinterService(settings, (doc, _) =>
            {
                printCount++;
                receiptText = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
                return true;
            }, qrCodeService);

            Assert.True(printer.PrintStoreCreditSettlementReceipt(receipt, "Tienda Central", "USD"));
            Assert.True(printer.PrintStoreCreditSettlementReceipt(receipt, "Tienda Central", "USD"));
        });

        Assert.Equal(2, printCount);
        Assert.Contains("COMPROBANTE DE LIQUIDACIÓN", receiptText);
        Assert.Contains(receipt.OperationId, receiptText);
        Assert.Contains(receipt.CreditFolio, receiptText);
        Assert.Contains("Sofía Vargas", receiptText);
        Assert.Contains("Importe original", receiptText);
        Assert.Contains("Abonos anteriores", receiptText);
        Assert.Contains("Último abono", receiptText);
        Assert.Contains("Total pagado", receiptText);
        Assert.Contains("Saldo pendiente", receiptText);
        Assert.Contains("Transferencia", receiptText);
        Assert.Contains("Admin Principal", receiptText);
        Assert.Contains("LIQUIDADO", receiptText);
        Assert.Contains(receipt.VerificationCode, receiptText);

        Assert.Equal(paymentsBefore, credits.GetPayments(created.Id).Count);
        Assert.Equal(auditsBefore, credits.GetAuditHistory(created.Id).Count);
    }

    [Fact]
    public void SettlementHistoryAndAuditLogs_PersistAcrossApplicationRestart()
    {
        int creditId;
        string expectedReceiptCode;
        string expectedVerificationCode;

        using (var firstInstance = BuildServiceProvider())
        {
            var auth = firstInstance.GetRequiredService<IAuthService>();
            var credits = firstInstance.GetRequiredService<IStoreCreditService>();
            auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

            var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
                "Carlos Persistencia",
                150m,
                "Saldo persistente",
                CustomerDocument: "1070809010"));

            creditId = created.Id;
            credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                creditId, 50m, PaymentMethodType.Cash, OperationId: "OP-RST-1"));
            credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                creditId, 100m, PaymentMethodType.Transfer, "TRF-RST", OperationId: "OP-RST-2"));

            var receipt = credits.GetSettlementReceipt(creditId)!;
            expectedReceiptCode = receipt.ReceiptCode;
            expectedVerificationCode = receipt.VerificationCode;
        }

        SqliteConnection.ClearAllPools();

        // Simulate full application restart with a fresh DI container pointing to the same SQLite directory.
        using (var restartedInstance = BuildServiceProvider())
        {
            var auth = restartedInstance.GetRequiredService<IAuthService>();
            Assert.NotNull(auth.Login("admin", "admin123"));

            var credits = restartedInstance.GetRequiredService<IStoreCreditService>();
            Assert.Empty(credits.GetAccounts(new StoreCreditFilter(ActiveOnly: true)));

            var settled = Assert.Single(credits.GetAccounts(new StoreCreditFilter(Status: StoreCreditStatus.Paid)));
            Assert.Equal(creditId, settled.Id);
            Assert.Equal("Liquidado", settled.StatusLabel);
            Assert.Equal(0m, settled.RemainingBalance);
            Assert.NotNull(settled.SettledAt);

            var payments = credits.GetPayments(creditId);
            Assert.Equal(2, payments.Count);

            var audits = credits.GetAuditHistory(creditId);
            Assert.Equal(3, audits.Count); // Creation + Payment + Settlement

            var reloadedReceipt = credits.GetSettlementReceipt(creditId);
            Assert.NotNull(reloadedReceipt);
            Assert.Equal(expectedReceiptCode, reloadedReceipt!.ReceiptCode);
            Assert.Equal(expectedVerificationCode, reloadedReceipt.VerificationCode);
        }
    }

    [Fact]
    public void TransactionFailure_DuringSettlementAuditInsert_RollsBackPaymentAndAccountAtomically()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var sqliteContext = provider.GetRequiredService<SqliteDataContext>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var created = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Rollback",
            120m,
            "Compra prueba",
            CustomerDocument: "1088776655"));

        // Inject a SQLite trigger that aborts when StoreCreditAuditLogs receives a Settlement entry.
        using (var conn = sqliteContext.CreateOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TRIGGER TR_AbortSettlementAudit
                BEFORE INSERT ON StoreCreditAuditLogs
                WHEN NEW.EventType = 'Settlement'
                BEGIN
                    SELECT RAISE(ABORT, 'simulated audit persistence failure');
                END;
                """;
            cmd.ExecuteNonQuery();
        }

        Assert.Throws<SqliteException>(() =>
            credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
                created.Id, 120m, PaymentMethodType.Cash, OperationId: "OP-ROLLBACK-1")));

        // Account must remain Open with full balance and zero persisted payment rows.
        var intact = Assert.Single(credits.GetAccounts(new StoreCreditFilter(ActiveOnly: true)));
        Assert.Equal(StoreCreditStatus.Open, intact.Status);
        Assert.Equal(0m, intact.PaidAmount);
        Assert.Equal(120m, intact.RemainingBalance);
        Assert.Null(intact.SettledAt);
        Assert.Empty(credits.GetPayments(created.Id));
    }

    [Fact]
    public void StoreCreditsAndDashboardViewModels_SeparateActiveFromLiquidatedAndSupportReprint()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var printedReceipts = new List<StoreCreditSettlementReceiptDto>();
        var stubPrinter = new CapturingPrinterService(r => printedReceipts.Add(r));
        var vm = new StoreCreditsViewModel(credits, new ConfirmingDialogStub(), settings, auth, stubPrinter);

        // Default view is Cartera activa.
        Assert.True(vm.IsActivePortfolioFilter);

        vm.ManualCustomerName = "Valeria Ruiz";
        vm.ManualCustomerDocument = "1020304050";
        vm.ManualAmountText = "100";
        vm.CreateManualCredit();

        Assert.Single(vm.Accounts);
        Assert.Equal(100m, vm.TotalReceivableBalance);
        Assert.Equal(100m, vm.TotalHistoricalGrantedAmount);
        Assert.Equal(0m, vm.TotalCollectedAmount);

        vm.FillFullRemainingBalance();
        vm.SelectedInstallmentMethod = PaymentMethodType.Transfer;
        vm.PaymentReferenceText = "TRF-VM-01";
        vm.RegisterPayment();

        // Settled credit leaves active portfolio immediately while remaining in Liquidados history.
        Assert.Empty(vm.Accounts);
        Assert.Equal(0m, vm.TotalReceivableBalance);
        Assert.Equal(0, vm.OpenAccountsCount);
        Assert.Equal(1, vm.PaidAccountsCount);
        Assert.Equal(100m, vm.TotalHistoricalGrantedAmount);
        Assert.Equal(100m, vm.TotalCollectedAmount);
        Assert.True(vm.HasLastSettlementReceipt);

        vm.InspectLastSettledCredit();
        Assert.True(vm.IsSettledHistoryFilter);
        var settledInHistory = Assert.Single(vm.Accounts);
        Assert.Equal("Liquidado", settledInHistory.StatusLabel);
        Assert.True(vm.CanPrintSelectedReceipt);

        vm.PrintSelectedSettlementReceipt();
        Assert.Single(printedReceipts);
        Assert.Single(credits.GetPayments(settledInHistory.Id));

        // Dashboard reflects 0 active receivable and 1 settled credit, and raises navigation to Cartera.
        var dashboard = new DashboardViewModel(inventory, credits, settings);
        Assert.Equal(0, dashboard.OpenCreditsCount);
        Assert.Equal(1, dashboard.PaidCreditsCount);
        Assert.Equal(0m, dashboard.TotalReceivableBalance);

        var navigatedToCredits = false;
        dashboard.NavigateToStoreCreditsRequested += () => navigatedToCredits = true;
        dashboard.ReviewStoreCreditsCommand.Execute(null);
        Assert.True(navigatedToCredits);
    }

    [Fact]
    public void CustomerCreditBalance_CanBeAppliedAtomicallyToAnotherCreditAndRefundedWithAudit()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var source = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Laura Cliente", 100m, "Compra 1", CustomerDocument: "1010101010"));
        var target = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Laura Cliente", 80m, "Compra 2", CustomerDocument: "1010101010"));

        // Overpay source by 50 -> creates 50 customer credit balance.
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            source.Id, 150m, PaymentMethodType.Transfer, "NEQ-150",
            OperationId: "OP-FAV-OVER", OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        Assert.Equal(50m, credits.GetSummary().TotalCustomerCreditBalance);

        // Apply 30 from source's credit balance to target open credit atomically.
        var appliedPayment = credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
            source.Id, target.Id, 30m, "Cruce de saldo a favor", OperationId: "OP-FAV-APPLY-1"));

        Assert.Equal(30m, appliedPayment.Amount);
        Assert.Equal(20m, credits.GetAccounts().Single(a => a.Id == source.Id).CustomerCreditBalance);
        Assert.Equal(50m, credits.GetAccounts().Single(a => a.Id == target.Id).RemainingBalance);

        // Duplicate OperationId is rejected.
        Assert.Throws<InvalidOperationException>(() =>
            credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
                source.Id, target.Id, 10m, OperationId: "OP-FAV-APPLY-1")));

        // Cannot refund more than remaining 20.
        Assert.Throws<InvalidOperationException>(() =>
            credits.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
                source.Id, 25m, PaymentMethodType.Cash)));

        // Refund remaining 20 via transfer.
        var afterRefund = credits.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
            source.Id, 20m, PaymentMethodType.Transfer, "NEQ-DEV20", "Devolución saldo", OperationId: "OP-FAV-REF-1"));

        Assert.Equal(0m, afterRefund.CustomerCreditBalance);
        Assert.Equal(0m, credits.GetSummary().TotalCustomerCreditBalance);

        var sourceAudit = credits.GetAuditHistory(source.Id);
        Assert.Contains(sourceAudit, e => e.EventType == "CreditBalanceAppliedOut" && e.PreviousBalance == 50m && e.NewBalance == 20m);
        Assert.Contains(sourceAudit, e => e.EventType == "CreditBalanceRefund" && e.PreviousBalance == 20m && e.NewBalance == 0m);

        var empEvents = audit.GetEmployeeAuditEvents(category: "Cartera");
        Assert.Contains(empEvents, e => e.ActionLabel.Contains("Devolución saldo a favor", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(empEvents, e => e.ActionLabel.Contains("Saldo a favor aplicado", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MigrationV15_BackfillsStoreCreditAuditLogsForLegacyPreV14AccountsAndPayments()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var sqliteContext = provider.GetRequiredService<SqliteDataContext>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var legacy = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Legado", 200m, "Saldo previo v13", CustomerDocument: "1022334455"));
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            legacy.Id, 75m, PaymentMethodType.Cash, OperationId: "OP-LEG-1"));
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            legacy.Id, 125m, PaymentMethodType.Transfer, "TRF-LEG", OperationId: "OP-LEG-2"));

        // Simulate a pre-v14 database upgraded to v14 without StoreCreditAuditLogs rows yet.
        using (var conn = sqliteContext.CreateOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                DELETE FROM StoreCreditAuditLogs;
                DELETE FROM SchemaVersions WHERE Version = 15;
                """;
            cmd.ExecuteNonQuery();
        }

        Assert.Empty(credits.GetAuditHistory(legacy.Id));

        // Re-running Migrate applies v15 and backfills exact decimal running balances idempotently.
        SqliteSchemaMigrator.Migrate(sqliteContext);
        SqliteSchemaMigrator.Migrate(sqliteContext);

        var backfilled = credits.GetAuditHistory(legacy.Id);
        Assert.Equal(3, backfilled.Count);
        Assert.Contains(backfilled, e => e.EventType == "Creation" && e.PreviousBalance == 0m && e.NewBalance == 200m);
        Assert.Contains(backfilled, e => e.EventType == "Payment" && e.PreviousBalance == 200m && e.NewBalance == 125m && e.Amount == 75m);
        Assert.Contains(backfilled, e => e.EventType == "Settlement" && e.PreviousBalance == 125m && e.NewBalance == 0m && e.Amount == 125m
            && e.PreviousStatus == StoreCreditStatus.Open && e.NewStatus == StoreCreditStatus.Paid);
    }

    [Fact]
    public void StoreCreditsViewModel_HidesReferenceOnCash_KeepsSingleActiveFilter_AndShowsDueDateAndPaymentFeedback()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var vm = new StoreCreditsViewModel(credits, new ConfirmingDialogStub(), settings, auth);

        // Cash hides reference input; Transfer shows Nequi reference; switching back to Cash clears stale reference.
        vm.SelectedInstallmentMethod = PaymentMethodType.Cash;
        Assert.False(vm.ShowPaymentReference);

        vm.SelectedInstallmentMethod = PaymentMethodType.Transfer;
        Assert.True(vm.ShowPaymentReference);
        Assert.Contains("Nequi", vm.PaymentReferencePlaceholder, StringComparison.OrdinalIgnoreCase);
        vm.PaymentReferenceText = "NEQ-1234";

        vm.SelectedInstallmentMethod = PaymentMethodType.Cash;
        Assert.False(vm.ShowPaymentReference);
        Assert.Equal(string.Empty, vm.PaymentReferenceText);

        // Exactly ONE filter flag is active at a time across every segmented tab.
        Action[] filterSwitches =
        [
            () => vm.ShowActivePortfolio(),
            () => vm.ShowPartiallyPaid(),
            () => vm.ShowOverdueCredits(),
            () => vm.ShowSettledHistory(),
            () => vm.ShowCancelledHistory(),
            () => vm.ShowFullHistory()
        ];

        foreach (var switcher in filterSwitches)
        {
            switcher();
            var activeFlags = new[]
            {
                vm.IsActivePortfolioFilter,
                vm.IsPartiallyPaidFilter,
                vm.IsOverdueFilter,
                vm.IsSettledHistoryFilter,
                vm.IsCancelledFilter,
                vm.IsFullHistoryFilter
            };
            Assert.Equal(1, activeFlags.Count(flag => flag));
        }

        // Create credit, record partial Cash payment, verify visual confirmation card + progress + due date countdown.
        vm.ShowActivePortfolio();
        vm.ManualCustomerName = "Camila Ospina";
        vm.ManualCustomerDocument = "1055667788";
        vm.ManualAmountText = "200";
        vm.CreateManualCredit();

        var visualEvents = 0;
        vm.PaymentConfirmedVisualRequested += () => visualEvents++;

        vm.PaymentAmountText = "80";
        vm.SelectedInstallmentMethod = PaymentMethodType.Cash;
        vm.RegisterPayment();

        Assert.Equal(1, visualEvents);
        Assert.True(vm.HasRecentPaymentConfirmation);
        Assert.False(vm.RecentPaymentConfirmation!.IsSettlement);
        Assert.NotNull(vm.SelectedAccount);
        Assert.Equal(40.0, vm.SelectedAccount!.PaidProgressPercent);
        Assert.Equal("40% pagado", vm.SelectedAccount.PaidProgressLabel);
        Assert.Equal("OnTrack", vm.SelectedAccount.DueDateUrgency);
        Assert.Contains("días", vm.SelectedAccount.DueDateCountdownLabel, StringComparison.OrdinalIgnoreCase);

        // Cash payment metadata must never include a dangling "Ref:" prefix.
        var savedCashPayment = Assert.Single(vm.SelectedPayments);
        Assert.DoesNotContain("Ref:", savedCashPayment.MetadataSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RegisterPayment_AndDomainEntity_RejectUnauthorizedUndefinedAndDisabledMethods()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        var account = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Medios",
            200m,
            "Crédito prueba",
            CustomerDocument: "1020304050"));

        var invalidMethods = new[]
        {
            PaymentMethodType.Addi,
            PaymentMethodType.Sistecredito,
            PaymentMethodType.StoreCredit,
            (PaymentMethodType)99
        };

        foreach (var method in invalidMethods)
        {
            Assert.Throws<ArgumentException>(() => new StoreCreditPayment(account.Id, 20m, method));
            Assert.Throws<ArgumentException>(() => StoreCreditPayment.CreateRefund(account.Id, 20m, method));
            Assert.Throws<ArgumentException>(() => credits.RegisterPayment(
                new RegisterStoreCreditPaymentRequest(account.Id, 20m, method)));
            Assert.Throws<ArgumentException>(() => credits.RefundCustomerCreditBalance(
                new RefundCustomerCreditBalanceRequest(account.Id, 10m, method)));
        }

        // Disable Card in settings -> service must reject Card and ViewModel must drop it.
        var vm = new StoreCreditsViewModel(credits, new ConfirmingDialogStub(), settings, auth);
        Assert.Contains(vm.InstallmentPaymentMethods, o => o.Method == PaymentMethodType.Card);

        settings.UpdateSettings("Tienda Centro", "USD", 5, enabledPaymentMethods: "Cash,Transfer,StoreCredit");

        Assert.DoesNotContain(vm.InstallmentPaymentMethods, o => o.Method == PaymentMethodType.Card);
        Assert.Throws<InvalidOperationException>(() => credits.RegisterPayment(
            new RegisterStoreCreditPaymentRequest(account.Id, 50m, PaymentMethodType.Card)));
    }

    [Fact]
    public void StoreCredit_NormalizesCurrencyDecimalsAndSettlesExtendedDecimalsFromUi()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        auth.RegisterInitialAdministrator("admin", "Admin Principal", "admin123");

        // AUD-025 repro: USD credit 100 + installment 33.334 normalizes to 33.33, leaving 66.67 that settles via UI.
        var usdAccount = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Decimales",
            100.004m,
            "Crédito USD",
            CustomerDocument: "1033445566"));
        Assert.Equal(100m, usdAccount.OriginalAmount);

        Assert.Throws<ArgumentOutOfRangeException>(() => credits.RegisterPayment(
            new RegisterStoreCreditPaymentRequest(usdAccount.Id, 0.001m, PaymentMethodType.Cash)));

        var partial = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            usdAccount.Id, 33.334m, PaymentMethodType.Cash, OperationId: "OP-DEC-1"));
        Assert.Equal(33.33m, partial.Amount);

        var vm = new StoreCreditsViewModel(credits, new ConfirmingDialogStub(), settings, auth);
        vm.SelectedAccount = vm.Accounts.Single(a => a.Id == usdAccount.Id);
        vm.FillFullRemainingBalance();
        Assert.Equal("66,67", vm.PaymentAmountText);

        vm.SelectedInstallmentMethod = PaymentMethodType.Cash;
        vm.RegisterPayment();

        Assert.False(vm.IsErrorMessage);
        var settledUsd = credits.GetAccounts().Single(a => a.Id == usdAccount.Id);
        Assert.Equal(StoreCreditStatus.Paid, settledUsd.Status);
        Assert.Equal(0m, settledUsd.RemainingBalance);

        // Legacy hydrated account with >2 decimals (66.666m remaining) still settles via FillFullRemainingBalance,
        // while a genuine overpayment above the rounded balance (66.68m) is rejected.
        var legacyAccount = StoreCreditAccount.Hydrate(
            id: 0,
            customerName: "Cliente Legado",
            customerDocument: "CC 1044556677",
            customerPhone: "",
            movementId: null,
            dispatchId: null,
            productSummary: "Saldo legado",
            originalAmount: 100m,
            paidAmount: 33.334m,
            status: StoreCreditStatus.Open,
            createdAt: DateTime.Now.AddDays(-5),
            dueDate: DateTime.Today.AddDays(25),
            updatedAt: DateTime.Now.AddDays(-1),
            notes: "",
            createdByGuid: null,
            createdByName: "Admin",
            currencyCode: "USD");
        creditRepo.AddAccount(legacyAccount);

        Assert.Throws<InvalidOperationException>(() => credits.RegisterPayment(
            new RegisterStoreCreditPaymentRequest(legacyAccount.Id, 66.68m, PaymentMethodType.Cash)));

        vm.LoadData();
        vm.SelectedAccount = vm.Accounts.Single(a => a.Id == legacyAccount.Id);
        vm.FillFullRemainingBalance();
        Assert.Equal("66,67", vm.PaymentAmountText);
        vm.RegisterPayment();

        Assert.False(vm.IsErrorMessage);
        var settledLegacy = credits.GetAccounts().Single(a => a.Id == legacyAccount.Id);
        Assert.Equal(StoreCreditStatus.Paid, settledLegacy.Status);
        Assert.Equal(0m, settledLegacy.RemainingBalance);

        // COP normalizes amounts to 0 decimals.
        var copAccount = new StoreCreditAccount(
            customerName: "Cliente COP",
            originalAmount: 300_000.4m,
            customerDocument: "1055667788",
            currencyCode: "COP");
        Assert.Equal(300_000m, copAccount.OriginalAmount);
        var copApplied = copAccount.ApplyPayment(100_000.6m, OverpaymentHandlingMode.Reject);
        Assert.Equal(100_001m, copApplied.AppliedAmount);
        Assert.Equal(199_999m, copAccount.RemainingBalance);
    }

    private ServiceProvider BuildServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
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

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempDirectory))
                Directory.Delete(_tempDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class ConfirmingDialogStub : IDialogService
    {
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }

    private sealed class CapturingPrinterService : IPrinterService
    {
        private readonly Action<StoreCreditSettlementReceiptDto> _onPrint;

        public CapturingPrinterService(Action<StoreCreditSettlementReceiptDto> onPrint) => _onPrint = onPrint;

        public bool PrintMovementTicket(StockMovementDisplayDto movement, string? businessName = null, string? currencyCode = null) => false;

        public bool PrintStoreCreditSettlementReceipt(StoreCreditSettlementReceiptDto receipt, string? businessName = null, string? currencyCode = null)
        {
            _onPrint(receipt);
            return true;
        }
    }
}
