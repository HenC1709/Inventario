using System.IO;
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
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Comprehensive governance, financial math, legal cap, delinquency, concurrency, idempotency,
/// and bypass-closure tests for StockFlow's owner-authorized customer credit line system.
/// </summary>
public sealed class CustomerCreditGovernanceTests : IDisposable
{
    private readonly string _tempDir;

    public CustomerCreditGovernanceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"StockFlow_CreditGov_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void OwnerOnlyGovernance_RejectsNonOwnerAdminAndSeller_AndAuditsUnauthorizedAttempts()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var userRepo = provider.GetRequiredService<IUserRepository>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();

        var owner = auth.RegisterInitialAdministrator("dueno", "Propietario Principal", "DuenoSegura1!");
        Assert.True(owner.IsOwner);

        var seller = users.CreateUser("vendedor1", "Ana Empleada", "VendeSegura1!", UserRole.Seller);
        Assert.False(seller.IsOwner);

        // Register customer and submit an initial request as Seller.
        auth.Logout();
        auth.Login("vendedor1", "VendeSegura1!");
        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
            "Laura Cliente", CustomerDocumentType.Cc, "1020304050", "3001234567"));
        var pendingReq = creditService.SubmitAuthorizationRequest(
            new SubmitCreditAuthorizationRequest(customer.CustomerId, 1_000_000m, "Cliente frecuente"));

        // Verify Seller is rejected on every owner-only operation and every rejection is audited.
        AssertAllOwnerOperationsRejected(creditService, storeCredits, pendingReq.Id, customer.CustomerId);

        // Now demote the Administrator row to IsOwner = 0 in SQLite to simulate a delegated non-owner Administrator
        // and prove Role = Administrator alone NEVER grants owner-exclusive credit authority.
        var dbContext = provider.GetRequiredService<SqliteDataContext>();
        using (var conn = dbContext.CreateRawOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE Users SET IsOwner = 0 WHERE Id = @Id;";
            cmd.Parameters.AddWithValue("@Id", owner.Id);
            cmd.ExecuteNonQuery();
        }

        auth.Logout();
        auth.Login("dueno", "DuenoSegura1!");
        Assert.Equal(UserRole.Administrator, auth.CurrentUser!.Role);
        Assert.False(auth.CurrentUser.IsOwner);
        Assert.False(RolePermissions.IsOwner(auth.CurrentUser));
        AssertAllOwnerOperationsRejected(creditService, storeCredits, pendingReq.Id, customer.CustomerId);

        // Restore IsOwner = 1 and verify all unauthorized attempts were persisted and surfaced in EmployeeAudit.
        using (var conn = dbContext.CreateRawOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE Users SET IsOwner = 1 WHERE Id = @Id;";
            cmd.Parameters.AddWithValue("@Id", owner.Id);
            cmd.ExecuteNonQuery();
        }

        auth.Logout();
        auth.Login("dueno", "DuenoSegura1!");
        var govLogs = creditService.GetGovernanceAuditLogs();
        var unauthorizedLogs = govLogs.Where(l => l.EventType == "UnauthorizedAttempt").ToList();
        Assert.True(unauthorizedLogs.Count >= 14);
        Assert.Contains(unauthorizedLogs, l => l.ActorName == "Ana Empleada");
        Assert.Contains(unauthorizedLogs, l => l.ActorName == "Propietario Principal");

        var auditEvents = audit.GetEmployeeAuditEvents();
        Assert.Contains(auditEvents, e => e.ActionLabel.Contains("Intento no autorizado", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertAllOwnerOperationsRejected(
        ICustomerCreditService creditService,
        IStoreCreditService storeCredits,
        int requestId,
        int customerId)
    {
        Assert.Throws<InvalidOperationException>(() =>
            creditService.ApproveRequest(new ApproveCreditRequestCommand(requestId, 1_000_000m)));
        Assert.Throws<InvalidOperationException>(() =>
            creditService.RejectRequest(new RejectCreditRequestCommand(requestId, "No autorizado")));
        Assert.Throws<InvalidOperationException>(() =>
            creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customerId, 500_000m)));
        Assert.Throws<InvalidOperationException>(() =>
            creditService.SuspendCreditLine(new SuspendCreditLineCommand(customerId, "Intento")));
        Assert.Throws<InvalidOperationException>(() =>
            creditService.ReactivateCreditLine(new ReactivateCreditLineCommand(customerId)));
        Assert.Throws<InvalidOperationException>(() =>
            creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(1.5m, 29.27m, 0, "America/Bogota")));
        Assert.Throws<InvalidOperationException>(() =>
            storeCredits.CreateManualCredit(new CreateStoreCreditRequest("Manual", 100m, "Bypass", CustomerDocument: "CC 1020304050")));
    }

    [Fact]
    public void AuthorizationRequests_PreventDuplicates_AndSupportApprovalAndRejection()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        users.CreateUser("emp1", "Empleado Uno", "EmpSegura1!", UserRole.Seller);

        auth.Logout();
        auth.Login("emp1", "EmpSegura1!");

        var profile = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
            "Mateo Vargas", CustomerDocumentType.Ppt, "9876543", "3109998877"));
        Assert.Equal("PPT 9876543", profile.CanonicalDocument);
        Assert.Equal(CreditLineStatus.NotAuthorized, profile.LineStatus);

        var req1 = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(
            profile.CustomerId, 800_000m, "Primera solicitud"));
        Assert.Equal(CreditRequestKind.InitialAuthorization, req1.RequestKind);
        Assert.Equal(CreditRequestStatus.Pending, req1.Status);

        // Duplicate pending request must be rejected.
        Assert.Throws<InvalidOperationException>(() =>
            creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(
                profile.CustomerId, 900_000m, "Duplicada")));

        // Owner rejects first request.
        auth.Logout();
        auth.Login("dueno", "DuenoSegura1!");
        var rejected = creditService.RejectRequest(new RejectCreditRequestCommand(req1.Id, "Falta soporte de ingresos"));
        Assert.Equal(CreditRequestStatus.Rejected, rejected.Status);

        var afterReject = creditService.LookupCustomerByDocument(CustomerDocumentType.Ppt, "9876543");
        Assert.NotNull(afterReject);
        Assert.Equal(CreditLineStatus.Rejected, afterReject!.LineStatus);

        // Employee can now submit a fresh request and Owner approves it immediately.
        auth.Logout();
        auth.Login("emp1", "EmpSegura1!");
        var req2 = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(
            profile.CustomerId, 600_000m, "Solicitud ajustada"));

        auth.Logout();
        auth.Login("dueno", "DuenoSegura1!");
        var approved = creditService.ApproveRequest(new ApproveCreditRequestCommand(req2.Id, 650_000m, "Aprobado con verificación"));
        Assert.Equal(CreditLineStatus.Active, approved.LineStatus);
        Assert.Equal(650_000m, approved.ApprovedLimit);
        Assert.Equal(650_000m, approved.AvailableCredit);
    }

    [Fact]
    public async Task ScheduledIncrease_ActivatesNextBusinessDay_WhileReductionAndSuspensionAreImmediate()
    {
        // Controlled UTC clock: 2026-12-22 15:00Z = 2026-12-22 10:00 America/Bogota (UTC-5).
        var currentUtc = new DateTime(2026, 12, 22, 15, 0, 0, DateTimeKind.Utc);
        using var provider = BuildProvider(() => currentUtc);

        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        await settings.UpdateSettingsAsync("Bodega Central", "COP", 5);
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(0m, 29.27m, 0, "America/Bogota"));

        var product = catalog.CreateProduct("Bulto Arroz", "ARR-GOV-1", "Alimentos", null, 300_000m, 500_000m, 2);
        inventory.RegisterInitialStock(product.Id, 10);

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
            "Diana Gómez", CustomerDocumentType.Cc, "1011223344"));
        var initial = creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 1_000_000m, "Cupo inicial"));
        Assert.Equal(1_000_000m, initial.ApprovedLimit);
        Assert.Null(initial.ScheduledLimit);

        // Schedule increase on active line: takes effect next business day (2026-12-23 America/Bogota).
        var scheduled = creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 2_000_000m, "Buen comportamiento"));
        Assert.Equal(1_000_000m, scheduled.ApprovedLimit);
        Assert.Equal(2_000_000m, scheduled.ScheduledLimit);
        Assert.Equal(new DateTime(2026, 12, 23), scheduled.ScheduledEffectiveDate);

        // Still 2026-12-22 23:30 America/Bogota (2026-12-23 04:30Z): must NOT activate yet!
        currentUtc = new DateTime(2026, 12, 23, 4, 30, 0, DateTimeKind.Utc);
        var stillSameBusinessDay = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1011223344")!;
        Assert.Equal(1_000_000m, stillSameBusinessDay.ApprovedLimit);
        Assert.Equal(2_000_000m, stillSameBusinessDay.ScheduledLimit);

        // Cross midnight in America/Bogota (2026-12-23 00:05 = 2026-12-23 05:05Z): activates automatically!
        currentUtc = new DateTime(2026, 12, 23, 5, 5, 0, DateTimeKind.Utc);
        var nextBusinessDay = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1011223344")!;
        Assert.Equal(2_000_000m, nextBusinessDay.ApprovedLimit);
        Assert.Null(nextBusinessDay.ScheduledLimit);
        Assert.Contains(creditService.GetGovernanceAuditLogs(customer.CustomerId), l => l.EventType == "LimitIncreaseApplied");

        // Make a $500.000 credit sale, then immediately reduce limit to $300.000.
        var sale = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            CustomerId: customer.CustomerId,
            Items: [new CreditSaleItemRequest(product.Id, 1)],
            InstallmentCount: 2,
            InstallmentFrequency: InstallmentFrequency.Monthly,
            OperationId: "OP-SCHED-1"));

        var reduced = creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 300_000m, "Ajuste de riesgo"));
        Assert.Equal(300_000m, reduced.ApprovedLimit);
        Assert.Equal(500_000m, reduced.UsedCredit);
        Assert.Equal(0m, reduced.AvailableCredit);

        // Existing open debt remains untouched.
        var openAccount = storeCredits.GetAccounts().Single(a => a.Id == sale.Id);
        Assert.Equal(500_000m, openAccount.RemainingBalance);

        // Immediate suspension blocks new sales but still allows installment collection.
        var suspended = creditService.SuspendCreditLine(new SuspendCreditLineCommand(customer.CustomerId, "Revisión de cartera"));
        Assert.Equal(CreditLineStatus.Suspended, suspended.LineStatus);
        Assert.Throws<InvalidOperationException>(() =>
            creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
                CustomerId: customer.CustomerId,
                Items: [new CreditSaleItemRequest(product.Id, 1)],
                InstallmentCount: 1,
                InstallmentFrequency: InstallmentFrequency.Monthly,
                OperationId: "OP-SUSP-BLOCK")));

        // Collecting payment on suspended customer's existing account succeeds cleanly.
        var payment = storeCredits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            sale.Id, 100_000m, PaymentMethodType.Cash, Notes: "Abono con línea suspendida"));
        Assert.Equal(100_000m, payment.Amount);

        // Reactivate restores active status.
        var reactivated = creditService.ReactivateCreditLine(new ReactivateCreditLineCommand(customer.CustomerId, "Regularizado"));
        Assert.Equal(CreditLineStatus.Active, reactivated.LineStatus);
    }

    [Fact]
    public async Task FinancingRules_EnforceLegalCap_ConsumeTotalFinanced_AndPreserveHistoricalRates()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();
        var cashClosures = provider.GetRequiredService<ICashClosureService>();

        var owner = auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        await settings.UpdateSettingsAsync("Bodega Financiera", "COP", 5);

        // 2.5% monthly ~= 34.49% E.A. -> exceeds Colombian SFC 29.27% E.A. legal cap -> must be rejected.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(2.5m, 29.27m, 0, "America/Bogota")));

        // 2.0% monthly ~= 26.82% E.A. -> valid within legal cap.
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(2.0m, 29.27m, 0, "America/Bogota"));

        var rice = catalog.CreateProduct("Arroz Premium", "FIN-RICE", "Alimentos", null, 100_000m, 150_000m, 2);
        var oil = catalog.CreateProduct("Aceite Garrafa", "FIN-OIL", "Alimentos", null, 80_000m, 100_000m, 2);
        inventory.RegisterInitialStock(rice.Id, 20);
        inventory.RegisterInitialStock(oil.Id, 20);

        // Assemble a combo ($250.000) to test multi-product + combo catalog pricing.
        var combo = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            "Combo Hogar", "FIN-CMB", "Combos", 250_000m, 5,
            [new MarketComboComponentRequest(rice.Id, 1), new MarketComboComponentRequest(oil.Id, 1)]));

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
            "Julián Torres", CustomerDocumentType.Cc, "1050607080"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 1_000_000m));

        // Subtotal < $300.000 COP must be rejected even if financing would push total above $300.000.
        // 1x rice ($150.000) + 1x oil ($100.000) = $250.000 subtotal.
        Assert.Throws<InvalidOperationException>(() =>
            creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
                CustomerId: customer.CustomerId,
                Items: [new CreditSaleItemRequest(rice.Id, 1), new CreditSaleItemRequest(oil.Id, 1)],
                InstallmentCount: 12,
                InstallmentFrequency: InstallmentFrequency.Monthly,
                OperationId: "OP-MIN-COP")));

        // Valid multi-item + combo sale: 1x rice ($150.000) + 1x combo ($250.000) = $400.000 subtotal.
        // 5 monthly installments at 2.0%/month -> 10.0% applied financing = $40.000 -> TotalFinanced = $440.000.
        var shiftStart = DateTime.Now.AddMinutes(-2);
        var sale1 = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            CustomerId: customer.CustomerId,
            Items: [new CreditSaleItemRequest(rice.Id, 1), new CreditSaleItemRequest(combo.ComboProductId, 1)],
            InstallmentCount: 5,
            InstallmentFrequency: InstallmentFrequency.Monthly,
            Notes: "Compra mixta financiada",
            OperationId: "OP-FIN-1"));

        Assert.Equal(400_000m, sale1.SubtotalAmount);
        Assert.Equal(10m, sale1.FinancingPercent);
        Assert.Equal(40_000m, sale1.FinancingAmount);
        Assert.Equal(440_000m, sale1.OriginalAmount);
        Assert.False(sale1.IsLegacyManual);

        // Credit limit consumption MUST equal TotalFinanced ($440.000), leaving $560.000 available.
        var profileAfterSale1 = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1050607080")!;
        Assert.Equal(440_000m, profileAfterSale1.UsedCredit);
        Assert.Equal(560_000m, profileAfterSale1.AvailableCredit);

        // Financed credit sale MUST NOT count as physical cash in CashClosureManager (merchandise total appears in StoreCreditSalesAmount).
        var closurePreview = cashClosures.PreviewClosure(new CashClosurePreviewRequest(
            owner.UserGuid, shiftStart, DateTime.Now.AddMinutes(2), OpeningFloat: 0m, CountedCash: 0m));
        Assert.Equal(0m, closurePreview.ExpectedCash);
        Assert.Equal(0m, closurePreview.CashSalesAmount);
        Assert.Equal(400_000m, closurePreview.StoreCreditSalesAmount);

        // Owner changes financing rate to 0% -> existing sale1 keeps its original 10% snapshot (non-retroactive).
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(0m, 29.27m, 0, "America/Bogota"));
        var sale1Reloaded = storeCredits.GetAccounts().Single(a => a.Id == sale1.Id);
        Assert.Equal(10m, sale1Reloaded.FinancingPercent);
        Assert.Equal(40_000m, sale1Reloaded.FinancingAmount);
        Assert.Equal(440_000m, sale1Reloaded.OriginalAmount);

        // New sale uses the updated 0% rate.
        var sale2 = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            CustomerId: customer.CustomerId,
            Items: [new CreditSaleItemRequest(rice.Id, 2)], // $300.000 subtotal
            InstallmentCount: 3,
            InstallmentFrequency: InstallmentFrequency.Monthly,
            OperationId: "OP-FIN-2"));
        Assert.Equal(0m, sale2.FinancingPercent);
        Assert.Equal(0m, sale2.FinancingAmount);
        Assert.Equal(300_000m, sale2.OriginalAmount);
    }

    [Fact]
    public void DelinquencyAndReconciliation_BlockOverdue_ReleaseQuotaOnPayments_AndRestoreOnCancel()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        settings.UpdateSettings("Bodega Mora", "USD", 5);

        var product = catalog.CreateProduct("Cafetera Industrial", "MORA-1", "Hogar", null, 40m, 100m, 2);
        inventory.RegisterInitialStock(product.Id, 10);

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
            "Roberto Mora", CustomerDocumentType.Cc, "1077889900"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 500m));

        // Seed an overdue open account linked to this customer (created 2 months ago, 1 monthly installment -> due 1 month ago).
        var overdue = new StoreCreditAccount(
            customerName: "Roberto Mora",
            originalAmount: 100m,
            productSummary: "Saldo vencido",
            customerDocument: "CC 1077889900",
            createdAt: DateTime.Today.AddMonths(-2),
            currencyCode: "USD",
            installmentCount: 1,
            installmentFrequency: InstallmentFrequency.Monthly,
            customerId: customer.CustomerId,
            subtotalAmount: 100m,
            financingPercent: 0m,
            financingAmount: 0m,
            isLegacyManual: false);
        creditRepo.AddAccount(overdue);

        // Customer is delinquent -> new credit sales and limit-increase requests must be blocked.
        var delinquentProfile = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1077889900")!;
        Assert.True(delinquentProfile.IsDelinquent);
        Assert.Equal(100m, delinquentProfile.UsedCredit);
        Assert.Equal(400m, delinquentProfile.AvailableCredit);

        Assert.Throws<InvalidOperationException>(() =>
            creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
                customer.CustomerId, [new CreditSaleItemRequest(product.Id, 1)], 1, InstallmentFrequency.Monthly, OperationId: "OP-MORA-1")));
        Assert.Throws<InvalidOperationException>(() =>
            creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(customer.CustomerId, 800m, "Aumento con mora")));

        Assert.Contains(creditService.GetGovernanceAuditLogs(customer.CustomerId), l => l.EventType == "DelinquencyBlocked");

        // Paying the overdue account releases quota 1:1 and clears delinquency block.
        storeCredits.RegisterPayment(new RegisterStoreCreditPaymentRequest(overdue.Id, 100m, PaymentMethodType.Cash));
        var clearedProfile = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1077889900")!;
        Assert.False(clearedProfile.IsDelinquent);
        Assert.Equal(0m, clearedProfile.UsedCredit);
        Assert.Equal(500m, clearedProfile.AvailableCredit);

        // Now credit sale succeeds (2x $100 = $200).
        var sale = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            customer.CustomerId, [new CreditSaleItemRequest(product.Id, 2)], 2, InstallmentFrequency.Monthly, OperationId: "OP-OK-1"));
        Assert.Equal(8, inventory.GetTotalStockByProduct(product.Id));
        Assert.Equal(200m, creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1077889900")!.UsedCredit);

        // Partial installment ($80) releases $80 of quota; reversing that payment re-consumes $80 of quota.
        var pmt = storeCredits.RegisterPayment(new RegisterStoreCreditPaymentRequest(sale.Id, 80m, PaymentMethodType.Transfer, "TRF-80"));
        Assert.Equal(120m, creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1077889900")!.UsedCredit);
        Assert.Equal(380m, creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1077889900")!.AvailableCredit);

        storeCredits.ReversePayment(new ReverseStoreCreditPaymentRequest(sale.Id, pmt.Id, "Transferencia rechazada"));
        Assert.Equal(200m, creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1077889900")!.UsedCredit);
        Assert.Equal(300m, creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1077889900")!.AvailableCredit);

        // Cancelling the un-paid credit sale atomically restores stock (8 -> 10) and frees 100% of quota (UsedCredit -> 0).
        storeCredits.CancelCredit(sale.Id, "Devolución total cliente");
        Assert.Equal(10, inventory.GetTotalStockByProduct(product.Id));
        var afterCancel = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1077889900")!;
        Assert.Equal(0m, afterCancel.UsedCredit);
        Assert.Equal(500m, afterCancel.AvailableCredit);
    }

    [Fact]
    public async Task ConcurrentCreditSales_EnforceLimitAtomically_AndRespectOperationIdIdempotency()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        await settings.UpdateSettingsAsync("Bodega Concurrencia", "COP", 5);

        var product = catalog.CreateProduct("Nevera Compacta", "CONC-1", "Hogar", null, 200_000m, 350_000m, 1);
        inventory.RegisterInitialStock(product.Id, 10);

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
            "Camila Concurrente", CustomerDocumentType.Cc, "1099887766"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 500_000m));

        // Fire 2 simultaneous sales of $350.000 against a $500.000 limit: strictly 1 must succeed and 1 must fail.
        using var barrier = new Barrier(2);
        var tasks = new[] { "OP-RACE-1", "OP-RACE-2" }.Select(opId => Task.Run(() =>
        {
            barrier.SignalAndWait();
            try
            {
                var dto = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
                    customer.CustomerId,
                    [new CreditSaleItemRequest(product.Id, 1)],
                    2,
                    InstallmentFrequency.Monthly,
                    OperationId: opId));
                return (Success: true, OpId: opId, Account: (StoreCreditAccountDto?)dto, Error: (Exception?)null);
            }
            catch (Exception ex)
            {
                return (Success: false, OpId: opId, Account: (StoreCreditAccountDto?)null, Error: ex);
            }
        })).ToArray();

        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, results.Count(r => r.Success));
        Assert.Equal(1, results.Count(r => !r.Success));
        Assert.Equal(9, inventory.GetTotalStockByProduct(product.Id));

        var winner = results.Single(r => r.Success);
        var profile = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1099887766")!;
        Assert.Equal(350_000m, profile.UsedCredit);
        Assert.Equal(150_000m, profile.AvailableCredit);

        // Re-submitting the winning OperationId must be rejected cleanly without deducting extra stock or double-consuming quota.
        Assert.Throws<InvalidOperationException>(() =>
            creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
                customer.CustomerId,
                [new CreditSaleItemRequest(product.Id, 1)],
                2,
                InstallmentFrequency.Monthly,
                OperationId: winner.OpId)));
        Assert.Equal(9, inventory.GetTotalStockByProduct(product.Id));
        Assert.Equal(350_000m, creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1099887766")!.UsedCredit);
    }

    [Fact]
    public void BypassRoutes_RequireAuthorizedCreditLine_AndLegacyCreditsRemainIntact()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        settings.UpdateSettings("Bodega Seguridad", "USD", 5);

        var product = catalog.CreateProduct("Licuadora", "SEC-1", "Hogar", null, 20m, 50m, 2);
        inventory.RegisterInitialStock(product.Id, 10);

        // Unauthorized StoreCredit via InventoryManager is blocked.
        Assert.Throws<InvalidOperationException>(() =>
            inventory.RegisterMovement(new StockMovementRequest(
                product.Id, MovementType.Exit, 1, "Intento bypass",
                PaymentMethod: PaymentMethodType.StoreCredit,
                CustomerName: "Sin Línea",
                CustomerDocument: "CC 1044332211")));

        // Unauthorized StoreCredit via DispatchManager is blocked.
        Assert.Throws<InvalidOperationException>(() =>
            dispatches.CreatePendingDispatch(new CreateDispatchRequest(
                product.Id, 1, "Sin Línea Envío", "Calle 1", DispatchPaymentMethod.Prepaid,
                SalePaymentMethod: PaymentMethodType.StoreCredit,
                CustomerDocument: "CC 1044332211")));

        Assert.Equal(10, inventory.GetTotalStockByProduct(product.Id));

        // Legacy manual credits created by owner remain preserved with IsLegacyManual = true and payable.
        var legacy = storeCredits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Histórico", 75m, "Saldo cuaderno antiguo", CustomerDocument: "CC 10101010"));
        Assert.True(legacy.IsLegacyManual);
        Assert.Null(legacy.CustomerId);
        Assert.Equal(75m, legacy.RemainingBalance);

        storeCredits.RegisterPayment(new RegisterStoreCreditPaymentRequest(legacy.Id, 25m, PaymentMethodType.Cash));
        Assert.Equal(50m, storeCredits.GetAccounts().Single(a => a.Id == legacy.Id).RemainingBalance);
    }

    private ServiceProvider BuildProvider(Func<DateTime>? utcNow = null)
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDir);
        services.AddOfflineTestExchangeRates();

        if (utcNow != null)
        {
            services.AddSingleton<ICustomerCreditService>(sp => new CustomerCreditManager(
                sp.GetRequiredService<ICustomerCreditRepository>(),
                sp.GetRequiredService<IStoreCreditRepository>(),
                sp.GetRequiredService<IProductRepository>(),
                sp.GetRequiredService<IStockMovementRepository>(),
                sp.GetRequiredService<ISettingsRepository>(),
                sp.GetRequiredService<IMarketComboRepository>(),
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<IAuthService>(),
                sp.GetRequiredService<IUserRepository>(),
                sp.GetRequiredService<IUnitOfWork>(),
                utcNow));
        }

        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<SqliteDataContext>().InitializeSchema();
        return provider;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
