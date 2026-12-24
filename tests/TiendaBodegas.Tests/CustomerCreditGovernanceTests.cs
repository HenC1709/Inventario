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

        // Any positive COP purchase within the authorized credit limit is allowed (no $300.000 minimum floor).
        // 1x rice ($150.000) in 2 monthly installments @ 2.0%/month -> 4% financing ($6.000) -> TotalFinanced = $156.000.
        var smallSale = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            CustomerId: customer.CustomerId,
            Items: [new CreditSaleItemRequest(rice.Id, 1)],
            InstallmentCount: 2,
            InstallmentFrequency: InstallmentFrequency.Monthly,
            OperationId: "OP-SMALL-COP"));
        Assert.Equal(150_000m, smallSale.SubtotalAmount);
        Assert.Equal(4m, smallSale.FinancingPercent);
        Assert.Equal(6_000m, smallSale.FinancingAmount);
        Assert.Equal(156_000m, smallSale.OriginalAmount);

        // Settle the small sale so the full $1.000.000 limit is free for the multi-item + combo verification below.
        storeCredits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            smallSale.Id, 156_000m, PaymentMethodType.Cash, Notes: "Pago compra pequeña"));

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
        // Shift includes the settled small sale ($150.000 cash payment) + sale1 ($400.000 financed) + smallSale ($150.000 financed).
        var closurePreview = cashClosures.PreviewClosure(new CashClosurePreviewRequest(
            owner.UserGuid, shiftStart, DateTime.Now.AddMinutes(2), OpeningFloat: 0m, CountedCash: 0m));
        Assert.Equal(0m, closurePreview.CashSalesAmount);
        Assert.Equal(550_000m, closurePreview.StoreCreditSalesAmount);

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

    [Fact]
    public void RoleScopedCarteraKpis_RedactGlobalFinancialsForSellerAndDelegatedAdmin_AndHideOwnerSelfRequests()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        var owner = auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        var seller = users.CreateUser("emp_kpi", "Logan Empleado", "EmpSegura1!", UserRole.Seller);

        Assert.Equal("Propietario titular", RolePermissions.GetDisplayLabel(owner));
        Assert.Equal("Empleado", RolePermissions.GetDisplayLabel(seller));

        var product = catalog.CreateProduct("Arroz Saco", "KPI-1", "Alimentos", null, 30m, 100m, 2);
        inventory.RegisterInitialStock(product.Id, 10);

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Yuli Cliente", CustomerDocumentType.Cc, "1058264785"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 500m));
        creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            customer.CustomerId,
            [new CreditSaleItemRequest(product.Id, 2)],
            2,
            InstallmentFrequency.Monthly,
            OperationId: "OP-KPI-1"));

        // 1. Owner sees full global financial KPIs and NEVER sees redundant self-request forms.
        var ownerSummary = storeCredits.GetSummary();
        Assert.True(ownerSummary.IncludesFinancialTotals);
        Assert.Equal(200m, ownerSummary.TotalReceivableBalance);
        Assert.Equal(1, ownerSummary.OpenAccountsCount);

        using var vm = new TiendaBodegas.UI.ViewModels.StoreCreditsViewModel(
            storeCredits,
            new NoOpDialogService(),
            settings,
            auth,
            catalogService: catalog,
            inventoryService: inventory,
            customerCreditService: creditService);
        Assert.True(vm.IsOwner);
        Assert.True(vm.ShowOwnerFinancialKpis);
        Assert.False(vm.ShowOperationalKpis);
        Assert.Equal(200m, vm.TotalReceivableBalance);
        Assert.False(vm.CanSubmitCustomerRequest);

        var ownerSaleVm = new TiendaBodegas.UI.ViewModels.CreditSaleFormViewModel(
            creditService, catalog, inventory, "USD", isOwner: true);
        ownerSaleVm.DocumentNumberText = "1058264785";
        ownerSaleVm.LookupCustomerCommand.Execute(null);
        Assert.False(ownerSaleVm.CanRequestAuthorization);

        // 2. Seller sees only operational counts; global financials are redacted at service AND ViewModel layers.
        auth.Logout();
        auth.Login("emp_kpi", "EmpSegura1!");
        var sellerSummary = storeCredits.GetSummary();
        Assert.False(sellerSummary.IncludesFinancialTotals);
        Assert.Equal(1, sellerSummary.OpenAccountsCount);
        Assert.Equal(0m, sellerSummary.TotalReceivableBalance);
        Assert.Equal(0m, sellerSummary.TotalCollectedAmount);
        Assert.Equal(0m, sellerSummary.TotalHistoricalGrantedAmount);
        Assert.Equal(0m, sellerSummary.TotalCustomerCreditBalance);

        vm.LoadData();
        Assert.False(vm.IsOwner);
        Assert.False(vm.ShowOwnerFinancialKpis);
        Assert.True(vm.ShowOperationalKpis);
        Assert.Equal(1, vm.OpenAccountsCount);
        Assert.Equal(0m, vm.TotalReceivableBalance);
        Assert.Equal(0m, vm.TotalCollectedAmount);
        Assert.Equal(0m, vm.TotalHistoricalGrantedAmount);
        Assert.True(vm.CanSubmitCustomerRequest);

        // Legacy manual window command must reject non-owners fail-closed.
        vm.OpenManualCreditWindowCommand.Execute(null);
        Assert.True(vm.IsErrorMessage);

        // 3. Delegated non-owner Administrator (Role = Administrator, IsOwner = false) must NOT see owner financial totals.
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
        Assert.Equal("Administrador", RolePermissions.GetDisplayLabel(auth.CurrentUser));

        var delegatedSummary = storeCredits.GetSummary();
        Assert.False(delegatedSummary.IncludesFinancialTotals);
        Assert.Equal(0m, delegatedSummary.TotalReceivableBalance);
        Assert.Equal(0m, delegatedSummary.TotalHistoricalGrantedAmount);

        vm.LoadData();
        Assert.False(vm.IsOwner);
        Assert.False(vm.ShowOwnerFinancialKpis);
        Assert.True(vm.ShowOperationalKpis);
        Assert.Equal(0m, vm.TotalReceivableBalance);
    }

    [Fact]
    public void CurrencyFormatter_FormatsCopWithColombianGrouping_AndPreservesUsdAndEur()
    {
        Assert.Equal("$300.000", CurrencyFormatter.Format(300_000m, "COP"));
        Assert.Equal("$1.250.000", CurrencyFormatter.Format(1_250_000m, "COP"));
        Assert.Equal("$0", CurrencyFormatter.Format(0m, "COP"));
        Assert.Equal("-$50.000", CurrencyFormatter.Format(-50_000m, "COP"));
        Assert.Equal("COP $1.250.000", CurrencyFormatter.Format(1_250_000m, "COP", includeCodePrefix: true));
        Assert.Equal("$12.00", CurrencyFormatter.Format(12m, "USD"));
        Assert.Equal("€2,605.10", CurrencyFormatter.Format(2605.10m, "EUR"));
    }

    [Fact]
    public void CustomerRegistrationModalAndFilters_PreventDuplicates_NeverAutoGrantCredit_AndFilterAllStates()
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

        // 1. CustomerFormViewModel initializes CC, validates fields, registers without credit line, and blocks duplicates.
        var formVm = new TiendaBodegas.UI.ViewModels.CustomerFormViewModel(creditService);
        Assert.Equal(CustomerDocumentType.Cc, formVm.SelectedDocumentType);

        formVm.SaveCommand.Execute(null);
        Assert.False(string.IsNullOrEmpty(formVm.FullNameError));
        Assert.False(string.IsNullOrEmpty(formVm.DocumentError));
        Assert.Null(formVm.CreatedCustomer);

        bool? closedOutcome = null;
        formVm.RequestClose += ok => closedOutcome = ok;
        formVm.FullName = "Andrés Morales";
        formVm.DocumentNumber = "1020304050";
        formVm.Phone = "3005551122";
        formVm.SaveCommand.Execute(null);

        Assert.True(closedOutcome);
        Assert.NotNull(formVm.CreatedCustomer);
        Assert.Equal(CreditLineStatus.NotAuthorized, formVm.CreatedCustomer!.LineStatus);
        Assert.Equal(0m, formVm.CreatedCustomer.ApprovedLimit);
        Assert.False(formVm.CreatedCustomer.HasPositiveAvailableCredit);
        Assert.False(formVm.CreatedCustomer.HasPositiveUsedCredit);
        Assert.Equal("Neutral", formVm.CreatedCustomer.LineStatusTone);

        // Duplicate document must be rejected contextually without overwriting existing record.
        var dupVm = new TiendaBodegas.UI.ViewModels.CustomerFormViewModel(creditService)
        {
            FullName = "Otro Nombre",
            SelectedDocumentType = CustomerDocumentType.Cc,
            DocumentNumber = "1020304050"
        };
        dupVm.SaveCommand.Execute(null);
        Assert.Contains("Ya existe un cliente registrado", dupVm.DocumentError);
        Assert.Null(dupVm.CreatedCustomer);

        // 2. Seed one customer per existing credit state to verify every filter pill and search.
        var pending = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Pendiente", CustomerDocumentType.Cc, "1020304051", "3011111111"));
        creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(pending.CustomerId, 500m, "Solicitud"));

        var authorized = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Autorizado", CustomerDocumentType.Cc, "1020304052", "3022222222"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(authorized.CustomerId, 600m));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(authorized.CustomerId, 900m, "Aumento futuro"));

        var delinquent = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Mora", CustomerDocumentType.Cc, "1020304053"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(delinquent.CustomerId, 500m));
        creditRepo.AddAccount(new StoreCreditAccount(
            customerName: "Cliente Mora",
            originalAmount: 100m,
            productSummary: "Vencido",
            customerDocument: "CC 1020304053",
            createdAt: DateTime.Today.AddMonths(-2),
            currencyCode: "USD",
            installmentCount: 1,
            installmentFrequency: InstallmentFrequency.Monthly,
            customerId: delinquent.CustomerId,
            subtotalAmount: 100m));

        var suspended = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Suspendido", CustomerDocumentType.Cc, "1020304054"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(suspended.CustomerId, 500m));
        creditService.SuspendCreditLine(new SuspendCreditLineCommand(suspended.CustomerId, "Revisión"));

        var rejected = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Rechazado", CustomerDocumentType.Ppt, "9876543"));
        var rejReq = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(rejected.CustomerId, 400m));
        creditService.RejectRequest(new RejectCreditRequestCommand(rejReq.Id, "Sin soporte"));

        // OpenCustomerRegistrationWindowCommand refreshes list and selects the new customer.
        var dialogStub = new CustomerModalDialogStub("Lucía Nueva", CustomerDocumentType.Ppt, "7654321", "3159990000");
        using var vm = new TiendaBodegas.UI.ViewModels.StoreCreditsViewModel(
            storeCredits, dialogStub, settings, auth,
            catalogService: catalog, inventoryService: inventory, customerCreditService: creditService);

        vm.SelectSectionCommand.Execute("1");
        Assert.Equal(6, vm.CustomerProfiles.Count);

        vm.SelectCustomerStatusFilterCommand.Execute("NotAuthorized");
        Assert.Single(vm.CustomerProfiles);
        Assert.Equal("Andrés Morales", vm.CustomerProfiles[0].FullName);

        vm.SelectCustomerStatusFilterCommand.Execute("Pending");
        Assert.Single(vm.CustomerProfiles);
        Assert.Equal("Cliente Pendiente", vm.CustomerProfiles[0].FullName);

        vm.SelectCustomerStatusFilterCommand.Execute("Authorized");
        Assert.Single(vm.CustomerProfiles);
        Assert.Equal("Cliente Autorizado", vm.CustomerProfiles[0].FullName);
        Assert.True(vm.CustomerProfiles[0].HasScheduledIncrease);
        Assert.True(vm.CustomerProfiles[0].HasPositiveAvailableCredit);

        vm.SelectCustomerStatusFilterCommand.Execute("Delinquent");
        Assert.Single(vm.CustomerProfiles);
        Assert.Equal("Cliente Mora", vm.CustomerProfiles[0].FullName);

        vm.SelectCustomerStatusFilterCommand.Execute("Suspended");
        Assert.Single(vm.CustomerProfiles);
        Assert.Equal("Cliente Suspendido", vm.CustomerProfiles[0].FullName);

        vm.SelectCustomerStatusFilterCommand.Execute("Rejected");
        Assert.Single(vm.CustomerProfiles);
        Assert.Equal("Cliente Rechazado", vm.CustomerProfiles[0].FullName);

        // Search by phone + contextual empty state + clear filters.
        vm.SelectCustomerStatusFilterCommand.Execute("All");
        vm.CustomerSearchText = "3022222222";
        Assert.Single(vm.CustomerProfiles);
        Assert.Equal("Cliente Autorizado", vm.CustomerProfiles[0].FullName);

        vm.CustomerSearchText = "inexistente-xyz";
        Assert.Empty(vm.CustomerProfiles);
        Assert.True(vm.HasActiveCustomerFilters);
        Assert.Contains("filtro actual", vm.EmptyCustomersTitle);

        vm.ClearCustomerFiltersCommand.Execute(null);
        Assert.Equal(6, vm.CustomerProfiles.Count);

        // Register via modal command -> automatically refreshes list, resets filters, and selects newly created customer.
        vm.SelectCustomerStatusFilterCommand.Execute("Suspended");
        vm.OpenCustomerRegistrationWindowCommand.Execute(null);
        Assert.True(vm.IsCustomerFilterAll);
        Assert.Equal(7, vm.CustomerProfiles.Count);
        Assert.NotNull(vm.SelectedCustomerProfile);
        Assert.Equal("Lucía Nueva", vm.SelectedCustomerProfile!.FullName);
        Assert.Equal(CreditLineStatus.NotAuthorized, vm.SelectedCustomerProfile.LineStatus);
    }

    [Fact]
    public void AuthorizationRequestsTable_SupportsFiltersSearchCustomApprovalAndStateRefresh()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        users.CreateUser("emp_sol", "Logan Empleado", "EmpSegura1!", UserRole.Seller);

        var custInit = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Luis Inicial", CustomerDocumentType.Cc, "10300001"));
        var custInc = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Yuli Aumento", CustomerDocumentType.Cc, "10300002"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(custInc.CustomerId, 400m));
        var custRej = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Pedro Rechazo", CustomerDocumentType.Ppt, "8887776"));

        auth.Logout();
        auth.Login("emp_sol", "EmpSegura1!");
        var reqInit = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(custInit.CustomerId, 600m, "Cliente nuevo"));
        var reqInc = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(custInc.CustomerId, 900m, "Mayor volumen"));
        var reqRej = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(custRej.CustomerId, 300m, "Sin soporte"));

        auth.Logout();
        auth.Login("dueno", "DuenoSegura1!");
        creditService.RejectRequest(new RejectCreditRequestCommand(reqRej.Id, "Documentación incompleta"));

        var capturedConfirmations = new List<string>();
        var dialogStub = new CapturingConfirmDialogStub(msg => capturedConfirmations.Add(msg));
        using var vm = new TiendaBodegas.UI.ViewModels.StoreCreditsViewModel(
            storeCredits, dialogStub, settings, auth,
            catalogService: catalog, inventoryService: inventory, customerCreditService: creditService);

        vm.SelectSectionCommand.Execute("2");
        Assert.True(vm.IsRequestFilterPending);
        Assert.Equal(2, vm.PendingRequestsCount);
        Assert.Equal(2, vm.AuthorizationRequests.Count);

        // Search by folio, name, and document + contextual empty state + clear filters.
        vm.RequestSearchText = reqInc.FolioCode;
        Assert.Single(vm.AuthorizationRequests);
        Assert.Equal(reqInc.Id, vm.AuthorizationRequests[0].Id);
        Assert.True(vm.AuthorizationRequests[0].IsLimitIncrease);
        Assert.True(vm.ShowApprovalCurrentLimit);
        Assert.Contains("Día calendario siguiente", vm.ApprovalPreviewEffectiveDateLabel);

        vm.RequestSearchText = "10300001";
        Assert.Single(vm.AuthorizationRequests);
        Assert.Equal(reqInit.Id, vm.AuthorizationRequests[0].Id);
        Assert.False(vm.AuthorizationRequests[0].IsLimitIncrease);
        Assert.Contains("Inmediata", vm.ApprovalPreviewEffectiveDateLabel);

        vm.RequestSearchText = "inexistente-sol";
        Assert.Empty(vm.AuthorizationRequests);
        Assert.True(vm.HasActiveRequestFilters);
        vm.ClearRequestFiltersCommand.Execute(null);
        Assert.True(vm.IsRequestFilterAll);
        Assert.Equal(3, vm.AuthorizationRequests.Count);

        // Return to Pending and approve initial request with a custom amount ($450 instead of requested $600).
        vm.SelectRequestStatusFilterCommand.Execute("Pending");
        vm.SelectedAuthorizationRequest = vm.AuthorizationRequests.Single(r => r.Id == reqInit.Id);
        vm.OwnerApprovalLimitText = "450";
        vm.OwnerReviewNotes = "Aprobado con cupo inicial prudente";
        vm.OwnerApproveRequestCommand.Execute(null);

        Assert.Single(capturedConfirmations);
        Assert.Contains("Luis Inicial", capturedConfirmations[0]);
        Assert.Contains("$450.00", capturedConfirmations[0]);
        Assert.Contains("Inmediata", capturedConfirmations[0]);
        Assert.Equal(1, vm.PendingRequestsCount);
        Assert.Single(vm.AuthorizationRequests);
        Assert.Equal(450m, creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "10300001")!.ApprovedLimit);

        // Approve limit-increase request -> schedules next-day increase and empties Pending list cleanly.
        vm.SelectedAuthorizationRequest = vm.AuthorizationRequests.Single(r => r.Id == reqInc.Id);
        vm.OwnerApprovalLimitText = "850";
        vm.OwnerApproveRequestCommand.Execute(null);

        Assert.Equal(2, capturedConfirmations.Count);
        Assert.Contains("$400.00", capturedConfirmations[1]);
        Assert.Contains("$850.00", capturedConfirmations[1]);
        Assert.Contains("Día calendario siguiente", capturedConfirmations[1]);
        Assert.Equal(0, vm.PendingRequestsCount);
        Assert.Empty(vm.AuthorizationRequests);
        Assert.Equal("No hay solicitudes pendientes", vm.EmptyRequestsTitle);
        Assert.Equal(850m, creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "10300002")!.ScheduledLimit);

        // Inspect Approved & Rejected tabs -> resolved metadata present.
        vm.SelectRequestStatusFilterCommand.Execute("Approved");
        Assert.Equal(2, vm.AuthorizationRequests.Count);
        Assert.All(vm.AuthorizationRequests, r => Assert.True(r.IsResolved && r.HasApprovedLimit));

        vm.SelectRequestStatusFilterCommand.Execute("Rejected");
        Assert.Single(vm.AuthorizationRequests);
        Assert.Equal("Documentación incompleta", vm.AuthorizationRequests[0].ReviewNotes);

        // Employee can inspect requests across filters with zero owner decision actions.
        auth.Logout();
        auth.Login("emp_sol", "EmpSegura1!");
        vm.LoadData();
        vm.SelectRequestStatusFilterCommand.Execute("All");
        Assert.Equal(3, vm.AuthorizationRequests.Count);
        Assert.False(vm.CanOwnerApproveSelectedRequest);
    }

    [Fact]
    public async Task CreditSaleFormViewModel_InvalidatesOnDocumentChange_SearchesBySkuAndBarcode_AndConfirmsValidSale()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "DuenoSegura1!");
        await settings.UpdateSettingsAsync("Bodega Venta", "COP", 5);
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(2.0m, 29.27m, 0, "America/Bogota"));

        var rice = catalog.CreateProduct("Arroz Premium 25kg", "VTA-RICE", "Alimentos", null, 120_000m, 180_000m, 2);
        var oil = catalog.CreateProduct("Aceite Garrafa 5L", "VTA-OIL", "Alimentos", null, 80_000m, 120_000m, 2);
        inventory.RegisterInitialStock(rice.Id, 15);
        inventory.RegisterInitialStock(oil.Id, 15);

        var combo = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            "Combo Despensa", "VTA-CMB", "Combos", 260_000m, 5,
            [new MarketComboComponentRequest(rice.Id, 1), new MarketComboComponentRequest(oil.Id, 1)]));

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Camila Venta", CustomerDocumentType.Cc, "1040506070", "3112223344"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 700_000m));

        var comboIds = creditService.GetComboProductIds();
        var vm = new TiendaBodegas.UI.ViewModels.CreditSaleFormViewModel(
            creditService, catalog, inventory, "COP", comboIds, isOwner: false);

        // 1. Clean initial state: CC initialized, NO auto-selected product, neutral $0, Confirm disabled.
        Assert.Equal(CustomerDocumentType.Cc, vm.SelectedDocumentType);
        Assert.Null(vm.SelectedCatalogProduct);
        Assert.Equal("Neutral", vm.RemainingLimitTone);
        Assert.False(vm.ShowMinimumCommercialNotice);
        Assert.False(vm.CanConfirmSale);

        // 2. Lookup customer, then change document -> MUST immediately invalidate authorization!
        vm.DocumentNumberText = "1040506070";
        vm.LookupCustomerCommand.Execute(null);
        Assert.NotNull(vm.FoundCustomer);
        Assert.True(vm.CanAddItems);

        vm.DocumentNumberText = "1040506079";
        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.Preview);
        Assert.False(vm.CanAddItems);
        Assert.False(vm.CanConfirmSale);
        Assert.True(vm.HasDocumentStaleNotice);

        // Re-query valid customer.
        vm.DocumentNumberText = "1040506070";
        vm.LookupCustomerCommand.Execute(null);
        Assert.NotNull(vm.FoundCustomer);
        Assert.False(vm.HasDocumentStaleNotice);

        // 3. Search and add by StockFlow internal EAN-13 barcode and by combo SKU via Enter (SubmitProductSearch).
        var riceEan13 = BarcodeValueHelper.DeriveInternalEan13(rice.Id, rice.SKU);
        vm.ProductSearchText = riceEan13;
        vm.SubmitProductSearchCommand.Execute(null);
        Assert.Single(vm.CartItems);
        Assert.Equal(rice.Id, vm.CartItems[0].ProductId);
        Assert.Equal(string.Empty, vm.ProductSearchText);

        vm.ProductSearchText = "VTA-CMB";
        vm.SubmitProductSearchCommand.Execute(null);
        Assert.Equal(2, vm.CartItems.Count);
        Assert.Contains(vm.CartItems, i => i.ProductId == combo.ComboProductId && i.IsCombo);

        // Subtotal = 180.000 + 260.000 = 440.000; 3 monthly installments @ 2%/month = 6% -> financing 26.400 -> total 466.400.
        vm.SelectedInstallmentCount = 3;
        Assert.Equal("$440.000", vm.SubtotalFormatted);
        Assert.Equal("$26.400", vm.FinancingAmountFormatted);
        Assert.Equal("$466.400", vm.TotalFinancedFormatted);
        Assert.Equal(3, vm.InstallmentSchedule.Count);
        Assert.NotEqual("-", vm.FirstDueDateLabel);
        Assert.NotEqual("-", vm.FinalDueDateLabel);
        Assert.Equal("Success", vm.RemainingLimitTone);
        Assert.True(vm.CanConfirmSale);

        // Increment exceeds limit ($440.000 + $260.000 = $700.000 + 6% = $742.000 > $700.000 limit) -> blocks cleanly while keeping cart intact.
        var comboLine = vm.CartItems.Single(i => i.ProductId == combo.ComboProductId);
        vm.IncrementItemCommand.Execute(comboLine);
        Assert.True(vm.ExceedsAvailableCredit);
        Assert.Equal("Danger", vm.RemainingLimitTone);
        Assert.False(vm.CanConfirmSale);

        // Decrement back within limit and confirm successfully.
        vm.DecrementItemCommand.Execute(comboLine);
        Assert.True(vm.CanConfirmSale);
        vm.Notes = "Entrega confirmada en mostrador";

        bool? closed = null;
        vm.RequestClose += ok => closed = ok;
        vm.ConfirmSaleCommand.Execute(null);

        Assert.True(closed);
        Assert.NotNull(vm.CreatedAccount);
        Assert.Equal(466_400m, vm.CreatedAccount!.OriginalAmount);
        Assert.Equal(440_000m, vm.CreatedAccount.SubtotalAmount);
    }

    [Fact]
    public async Task CreateAuthorizedCreditSale_UsesBusinessTimeZone_SoPreviewAndPersistedDueDatesAlwaysMatch()
    {
        // 2026-06-15 03:30 UTC is 2026-06-14 22:30 in America/Bogota (UTC-5), regardless of host OS timezone.
        var clockUtc = new DateTime(2026, 6, 15, 3, 30, 0, DateTimeKind.Utc);
        using var provider = BuildProvider(() => clockUtc);

        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();

        auth.RegisterInitialAdministrator("duenotz", "Propietario TZ", "DuenoSegura1!");
        await settings.UpdateSettingsAsync("Tienda TZ", "COP", 5);
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(1.5m, 29.27m, 0, "America/Bogota"));

        var product = catalog.CreateProduct("Café Especial", "TZ-CAFE", "Alimentos", null, 30_000m, 50_000m, 2);
        inventory.RegisterInitialStock(product.Id, 10);

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Sofía Zona", CustomerDocumentType.Cc, "1077889900"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 500_000m));

        var preview = creditService.PreviewAuthorizedCreditSale(new CreditSalePreviewRequest(
            customer.CustomerId,
            [new CreditSaleItemRequest(product.Id, 2)],
            InstallmentCount: 3,
            InstallmentFrequency: InstallmentFrequency.Monthly));

        Assert.True(preview.CanConfirm);
        Assert.Equal(new DateTime(2026, 7, 14), preview.FirstDueDate);
        Assert.Equal(new DateTime(2026, 9, 14), preview.FinalDueDate);

        var created = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            customer.CustomerId,
            [new CreditSaleItemRequest(product.Id, 2)],
            InstallmentCount: 3,
            InstallmentFrequency: InstallmentFrequency.Monthly,
            OperationId: "OP-TZ-ALIGN"));

        Assert.Equal(new DateTime(2026, 6, 14), created.CreatedAt.Date);
        Assert.Equal(preview.FinalDueDate, created.DueDate!.Value.Date);
    }

    [Fact]
    public void Migrate_PopulatedV25ToV28_PreservesUsersLegacyCreditsAndScheduledIncreasesAcrossRestart()
    {
        var dbDir = Path.Combine(_tempDir, "populated-v25-upgrade");
        Directory.CreateDirectory(dbDir);

        var ownerGuid = Guid.NewGuid();
        var sellerGuid = Guid.NewGuid();
        var hasher = new Pbkdf2PasswordHasher();
        var ownerHash = hasher.Hash("DuenoLegacy1!");
        var sellerHash = hasher.Hash("VendedorLegacy1!");

        // 1. Build a genuine v25 database and seed a legacy Admin, a legacy Seller, and a legacy open StoreCreditAccount.
        using (var v25Context = new SqliteDataContext(dbDir))
        using (var conn = v25Context.CreateRawOpenConnection())
        {
            using (var createCmd = conn.CreateCommand())
            {
                createCmd.CommandText = """
                    CREATE TABLE IF NOT EXISTS SchemaVersions (
                        Version INTEGER PRIMARY KEY,
                        Description TEXT NOT NULL,
                        AppliedAtUtc TEXT NOT NULL
                    );
                    """;
                createCmd.ExecuteNonQuery();
            }

            for (var v = 26; v <= 29; v++)
            {
                using var skipCmd = conn.CreateCommand();
                skipCmd.CommandText = "INSERT INTO SchemaVersions (Version, Description, AppliedAtUtc) VALUES (@V, 'placeholder', '2026-01-01T00:00:00Z');";
                skipCmd.Parameters.AddWithValue("@V", v);
                skipCmd.ExecuteNonQuery();
            }

            SqliteSchemaMigrator.Migrate(conn);

            using (var cleanCmd = conn.CreateCommand())
            {
                cleanCmd.CommandText = "DELETE FROM SchemaVersions WHERE Version > 25;";
                cleanCmd.ExecuteNonQuery();
            }

            using (var seedCmd = conn.CreateCommand())
            {
                seedCmd.CommandText = """
                    INSERT INTO Users (
                        UserGuid, Username, DisplayName, PasswordHash, Role, IsActive, CreatedAtUtc,
                        RecoveryKeyHash, RecoveryFailedAttempts, RecoveryLockedUntilUtc, FailedLoginAttempts, LoginLockedUntilUtc
                    ) VALUES
                    (@OwnerGuid, 'dueno_v25', 'Propietario Histórico', @OwnerHash, 0, 1, '2026-01-10T08:00:00Z', '', 0, NULL, 0, NULL),
                    (@SellerGuid, 'empleado_v25', 'Empleado Histórico', @SellerHash, 1, 1, '2026-01-11T08:00:00Z', '', 0, NULL, 0, NULL);

                    INSERT INTO StoreCreditAccounts (
                        CustomerName, CustomerDocument, CustomerPhone, MovementId, DispatchId, ProductSummary,
                        OriginalAmount, PaidAmount, Status, CreatedAt, DueDate, UpdatedAt, Notes, CreatedByGuid, CreatedByName,
                        CurrencyCode, InstallmentCount, InstallmentFrequency, SettledAt, CustomerCreditBalance, Version
                    ) VALUES (
                        'Cliente Histórico V25', 'CC 77889900', '3005551122', NULL, NULL, 'Saldo migrado v25',
                        '450000', '150000', 0, '2026-02-01T10:00:00', '2026-05-01T10:00:00', '2026-02-15T10:00:00',
                        'Crédito anterior a v26', @OwnerGuid, 'Propietario Histórico',
                        'COP', 3, 1, '', '0', 1
                    );
                    """;
                seedCmd.Parameters.AddWithValue("@OwnerGuid", ownerGuid.ToString("D"));
                seedCmd.Parameters.AddWithValue("@SellerGuid", sellerGuid.ToString("D"));
                seedCmd.Parameters.AddWithValue("@OwnerHash", ownerHash);
                seedCmd.Parameters.AddWithValue("@SellerHash", sellerHash);
                seedCmd.ExecuteNonQuery();
            }
        }

        var fixedClockUtc = new DateTime(2026, 6, 10, 15, 0, 0, DateTimeKind.Utc);
        int createdCustomerId;
        int createdSaleId;

        // 2. First boot on v28: triggers real v26->v28 migrations, verifies legacy records, and creates new credit state.
        using (var provider1 = BuildProviderAtDir(dbDir, () => fixedClockUtc))
        {
            var dataContext = provider1.GetRequiredService<SqliteDataContext>();
            Assert.Equal(Enumerable.Range(1, 29).ToArray(), SqliteSchemaMigrator.GetAppliedVersions(dataContext).ToArray());

            var auth = provider1.GetRequiredService<IAuthService>();
            var userRepo = provider1.GetRequiredService<IUserRepository>();
            var storeCredits = provider1.GetRequiredService<IStoreCreditService>();
            var creditService = provider1.GetRequiredService<ICustomerCreditService>();
            var catalog = provider1.GetRequiredService<ICatalogService>();
            var inventory = provider1.GetRequiredService<IInventoryService>();

            var upgradedOwner = userRepo.GetByUsername("dueno_v25");
            var upgradedSeller = userRepo.GetByUsername("empleado_v25");
            Assert.NotNull(upgradedOwner);
            Assert.NotNull(upgradedSeller);
            Assert.True(upgradedOwner!.IsOwner);
            Assert.False(upgradedSeller!.IsOwner);

            // Original credentials must remain valid after migration.
            Assert.NotNull(auth.Login("empleado_v25", "VendedorLegacy1!"));
            auth.Logout();
            Assert.NotNull(auth.Login("dueno_v25", "DuenoLegacy1!"));

            // Legacy StoreCreditAccount preserved with IsLegacyManual == true and exact balance.
            var legacyAccount = Assert.Single(storeCredits.GetAccounts());
            Assert.True(legacyAccount.IsLegacyManual);
            Assert.Equal("Cliente Histórico V25", legacyAccount.CustomerName);
            Assert.Equal(450_000m, legacyAccount.OriginalAmount);
            Assert.Equal(150_000m, legacyAccount.PaidAmount);
            Assert.Equal(300_000m, legacyAccount.RemainingBalance);

            // Configure financing, register customer, authorize line, schedule next-day increase, and confirm a sale.
            creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(2.0m, 29.27m, 0, "America/Bogota"));
            var product = catalog.CreateProduct("Arroz Persistencia", "PERS-01", "Alimentos", null, 60_000m, 100_000m, 2);
            inventory.RegisterInitialStock(product.Id, 10);

            var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Diana Reinicio", CustomerDocumentType.Cc, "1099887766", "3120001122"));
            createdCustomerId = customer.CustomerId;
            creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(createdCustomerId, 600_000m));
            creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(createdCustomerId, 1_200_000m, "Aumento programado"));

            var sale = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
                createdCustomerId,
                [new CreditSaleItemRequest(product.Id, 2)],
                InstallmentCount: 2,
                InstallmentFrequency: InstallmentFrequency.Monthly,
                OperationId: "OP-RESTART-1"));
            createdSaleId = sale.Id;
        }

        // 3. Simulate full application restart by clearing SQLite pools and building a brand-new ServiceProvider.
        SqliteConnection.ClearAllPools();
        using (var provider2 = BuildProviderAtDir(dbDir, () => fixedClockUtc))
        {
            var auth = provider2.GetRequiredService<IAuthService>();
            var storeCredits = provider2.GetRequiredService<IStoreCreditService>();
            var creditService = provider2.GetRequiredService<ICustomerCreditService>();

            var loggedOwner = auth.Login("dueno_v25", "DuenoLegacy1!");
            Assert.NotNull(loggedOwner);
            Assert.True(loggedOwner!.IsOwner);

            var accounts = storeCredits.GetAccounts();
            Assert.Equal(2, accounts.Count);
            Assert.Contains(accounts, a => a.IsLegacyManual && a.RemainingBalance == 300_000m);
            Assert.Contains(accounts, a => a.Id == createdSaleId && !a.IsLegacyManual && a.OriginalAmount == 208_000m);

            var reloadedProfile = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "1099887766");
            Assert.NotNull(reloadedProfile);
            Assert.Equal(createdCustomerId, reloadedProfile!.CustomerId);
            Assert.Equal(600_000m, reloadedProfile.ApprovedLimit);
            Assert.Equal(1_200_000m, reloadedProfile.ScheduledLimit);
            Assert.Equal(new DateTime(2026, 6, 11), reloadedProfile.ScheduledEffectiveDate);
            Assert.Equal(208_000m, reloadedProfile.UsedCredit);
            Assert.Equal(392_000m, reloadedProfile.AvailableCredit);
        }
    }

    [Fact]
    public async Task CurrencyConversion_CopToUsd_ConvertsActiveLineScheduledLimitPendingRequestAndFinancedItems_WhileKeepingHistoricalEvidenceImmutable()
    {
        var fixedNowUtc = new DateTime(2026, 6, 10, 15, 0, 0, DateTimeKind.Utc);
        using var provider = BuildProvider(() => fixedNowUtc);
        var auth = provider.GetRequiredService<IAuthService>();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var creditRepo = provider.GetRequiredService<ICustomerCreditRepository>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();
        var cashClosures = provider.GetRequiredService<ICashClosureService>();

        var owner = auth.RegisterInitialAdministrator("dueno", "Propietario", "AdminSegura1!");
        await settingsService.UpdateSettingsAsync("Tienda COP", "COP", 5, allowFallbackRate: true);
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(2m, 29.27m, 0, "America/Bogota"));

        var product = new Product("Televisor 43", "SKU-CONV-1", "Electrónica", null, 600_000m, 800_000m, 2);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 10, "Stock inicial");

        // Customer 1: active line 2,000,000 COP + scheduled increase to 3,200,000 COP + financed sale (2 installments, 4% financing -> 832,000 COP).
        var c1 = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Activo", CustomerDocumentType.Cc, "10101010"));
        var req1 = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(c1.CustomerId, 2_000_000m, "Solicitud inicial"));
        creditService.ApproveRequest(new ApproveCreditRequestCommand(req1.Id, 2_000_000m, "Aprobado en COP"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(c1.CustomerId, 3_200_000m, "Aumento programado"));

        var financedSale = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            c1.CustomerId,
            [new CreditSaleItemRequest(product.Id, 1)],
            InstallmentCount: 2,
            InstallmentFrequency: InstallmentFrequency.Monthly));
        storeCredits.RegisterPayment(new RegisterStoreCreditPaymentRequest(financedSale.Id, 200_000m, PaymentMethodType.Cash));

        // Customer 2: pending authorization request for 1,000,000 COP.
        var c2 = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Pendiente", CustomerDocumentType.Cc, "20202020"));
        var pendingReq = creditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(c2.CustomerId, 1_000_000m, "Pendiente en COP"));

        // Record an immutable CashClosure in COP before switching currency.
        var closureBefore = cashClosures.RegisterClosure(new RegisterCashClosureRequest(
            owner.UserGuid,
            DateTime.Now.AddHours(-2),
            DateTime.Now.AddMinutes(1),
            OpeningFloat: 100_000m,
            CountedCash: 300_000m,
            Notes: "Cierre histórico COP"));

        // Convert COP -> USD using the offline fallback quote.
        var result = await settingsService.UpdateSettingsAsync("Tienda COP", "USD", 5, allowFallbackRate: true);
        Assert.True(result.CurrencyConverted);
        Assert.Equal("USD", result.Settings.CurrencyCode);
        var rate = result.AppliedQuote!.Rate;
        decimal ExpectedUsd(decimal cop) => Math.Round(cop * rate, 2, MidpointRounding.AwayFromZero);

        // 1. Active line + scheduled increase converted cleanly to USD, and customer can immediately purchase in USD.
        var c1Profile = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "10101010")!;
        Assert.Equal("USD", c1Profile.CurrencyCode);
        Assert.Equal(ExpectedUsd(2_000_000m), c1Profile.ApprovedLimit);
        Assert.Equal(ExpectedUsd(3_200_000m), c1Profile.ScheduledLimit);
        Assert.True(c1Profile.ScheduledLimit > c1Profile.ApprovedLimit);
        Assert.True(c1Profile.CanPurchaseOnCredit);

        var newUsdPreview = creditService.PreviewAuthorizedCreditSale(new CreditSalePreviewRequest(
            c1.CustomerId,
            [new CreditSaleItemRequest(product.Id, 1)],
            InstallmentCount: 1,
            InstallmentFrequency: InstallmentFrequency.Monthly));
        Assert.True(newUsdPreview.CanConfirm, newUsdPreview.BlockReason);

        // 2. Financed account preserves FinancingPercent and satisfies Subtotal + Financing == OriginalAmount in USD.
        var convertedAccount = storeCredits.GetAccounts().Single(a => a.Id == financedSale.Id);
        Assert.Equal("USD", convertedAccount.CurrencyCode);
        Assert.Equal(4m, convertedAccount.FinancingPercent);
        Assert.Equal(ExpectedUsd(832_000m), convertedAccount.OriginalAmount);
        Assert.Equal(ExpectedUsd(800_000m), convertedAccount.SubtotalAmount);
        Assert.Equal(convertedAccount.OriginalAmount - convertedAccount.SubtotalAmount!.Value, convertedAccount.FinancingAmount);
        Assert.Equal(ExpectedUsd(200_000m), convertedAccount.PaidAmount);

        var convertedItems = creditRepo.GetSaleItemsByAccountId(financedSale.Id);
        Assert.Single(convertedItems);
        Assert.Equal(ExpectedUsd(800_000m), convertedItems[0].UnitSalePrice);
        Assert.Equal(ExpectedUsd(800_000m), convertedItems[0].LineSubtotal);

        // 3. Pending request converted to USD; resolved (approved) request stayed immutable in COP.
        var reloadedPending = creditRepo.GetRequestById(pendingReq.Id)!;
        Assert.Equal("USD", reloadedPending.CurrencyCode);
        Assert.Equal(ExpectedUsd(1_000_000m), reloadedPending.RequestedLimit);

        var reloadedResolved = creditRepo.GetRequestById(req1.Id)!;
        Assert.Equal("COP", reloadedResolved.CurrencyCode);
        Assert.Equal(2_000_000m, reloadedResolved.ApprovedLimit);

        // 4. Historical CashClosure remained immutable in COP.
        var reloadedClosure = cashClosures.GetClosureById(closureBefore.Id)!;
        Assert.Equal("COP", reloadedClosure.CurrencyCode);
        Assert.Equal(100_000m, reloadedClosure.OpeningFloat);
        Assert.Equal(300_000m, reloadedClosure.CountedCash);
    }

    [Fact]
    public async Task CurrencyConversion_RollsBackAllCreditAndCatalogChanges_WhenMidTransactionFailureOccurs()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settingsRepo = provider.GetRequiredService<ISettingsRepository>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var dispatchRepo = provider.GetRequiredService<IDispatchRepository>();
        var storeCreditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var customerCreditRepo = provider.GetRequiredService<ICustomerCreditRepository>();
        var unitOfWork = provider.GetRequiredService<IUnitOfWork>();
        var exchangeRates = provider.GetRequiredService<IExchangeRateService>();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "AdminSegura1!");
        await settingsService.UpdateSettingsAsync("Tienda Rollback", "COP", 5, allowFallbackRate: true);

        var product = new Product("Licuadora", "SKU-RB-1", "Hogar", null, 120_000m, 200_000m, 2);
        productRepo.Add(product);
        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Rollback", CustomerDocumentType.Cc, "30303030"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 800_000m, "Cupo COP"));

        var failingManager = new SettingsManager(
            settingsRepo,
            productRepo,
            exchangeRates,
            unitOfWork,
            movementRepo,
            dispatchRepo,
            storeCreditRepo,
            auth,
            backupService: null,
            customerCreditRepository: new ThrowingCurrencyCustomerCreditRepository(customerCreditRepo));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failingManager.UpdateSettingsAsync("Tienda Rollback", "USD", 5, allowFallbackRate: true));

        // Verify full rollback across settings, catalog, and credit line.
        Assert.Equal("COP", settingsRepo.Get().CurrencyCode);
        Assert.Equal(200_000m, productRepo.GetById(product.Id)!.SalePrice);
        var line = customerCreditRepo.GetCreditLineByCustomerId(customer.CustomerId)!;
        Assert.Equal("COP", line.CurrencyCode);
        Assert.Equal(800_000m, line.ApprovedLimit);
    }

    [Fact]
    public void DelinquencyGracePeriod_IsConsistentAcrossAccountsCustomersKpisAndSales()
    {
        using var provider = BuildProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();
        var dbContext = provider.GetRequiredService<SqliteDataContext>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "AdminSegura1!");
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(0m, 29.27m, 3, "America/Bogota"));

        var product = new Product("Cafetera", "SKU-GRACE-1", "Hogar", null, 40m, 100m, 2);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 10, "Stock inicial");

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Gracia", CustomerDocumentType.Cc, "40404040"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 500m, "Cupo activo"));

        var sale = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            customer.CustomerId,
            [new CreditSaleItemRequest(product.Id, 1)],
            InstallmentCount: 1,
            InstallmentFrequency: InstallmentFrequency.Monthly));

        var businessToday = CreditPricingCalculator.ResolveBusinessDate("America/Bogota", DateTime.UtcNow);

        // Case 1: DueDate 2 days ago (within 3-day grace period) -> NOT overdue, InGracePeriod, allowed to buy.
        SetAccountDueDate(dbContext, sale.Id, businessToday.AddDays(-2));

        var graceAccount = storeCredits.GetAccounts().Single(a => a.Id == sale.Id);
        Assert.False(graceAccount.IsOverdue);
        Assert.True(graceAccount.IsInGracePeriod);
        Assert.Equal("InGracePeriod", graceAccount.DueDateUrgency);
        Assert.Contains("gracia", graceAccount.DueDateCountdownLabel, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(storeCredits.GetAccounts(new StoreCreditFilter(OverdueOnly: true)));
        Assert.Equal(0, storeCredits.GetSummary().OverdueAccountsCount);

        var profileInGrace = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "40404040")!;
        Assert.False(profileInGrace.IsDelinquent);
        Assert.True(creditService.PreviewAuthorizedCreditSale(new CreditSalePreviewRequest(
            customer.CustomerId, [new CreditSaleItemRequest(product.Id, 1)], 1, InstallmentFrequency.Monthly)).CanConfirm);

        // Case 2: DueDate 4 days ago (past 3-day grace period) -> Overdue everywhere and blocked from buying.
        SetAccountDueDate(dbContext, sale.Id, businessToday.AddDays(-4));

        var overdueAccount = storeCredits.GetAccounts().Single(a => a.Id == sale.Id);
        Assert.True(overdueAccount.IsOverdue);
        Assert.False(overdueAccount.IsInGracePeriod);
        Assert.Equal("Overdue", overdueAccount.DueDateUrgency);
        Assert.Single(storeCredits.GetAccounts(new StoreCreditFilter(OverdueOnly: true)));
        Assert.Equal(1, storeCredits.GetSummary().OverdueAccountsCount);

        var profileDelinquent = creditService.LookupCustomerByDocument(CustomerDocumentType.Cc, "40404040")!;
        Assert.True(profileDelinquent.IsDelinquent);
        Assert.False(creditService.PreviewAuthorizedCreditSale(new CreditSalePreviewRequest(
            customer.CustomerId, [new CreditSaleItemRequest(product.Id, 1)], 1, InstallmentFrequency.Monthly)).CanConfirm);
    }

    [Fact]
    public void CreateAuthorizedCreditSale_UsesConsistentBusinessTimestampAcrossAccountMovementAndAudit()
    {
        var fixedUtc = new DateTime(2026, 8, 15, 20, 45, 30, DateTimeKind.Utc);
        var expectedOperationNow = fixedUtc.ToLocalTime();
        var expectedBusinessToday = CreditPricingCalculator.ResolveBusinessDate("America/Bogota", fixedUtc);
        var expectedDueDate = InstallmentScheduleCatalog.CalculateDueDate(expectedBusinessToday, 1, InstallmentFrequency.Monthly);

        using var provider = BuildProvider(() => fixedUtc);
        var auth = provider.GetRequiredService<IAuthService>();
        var productRepo = provider.GetRequiredService<IProductRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        auth.RegisterInitialAdministrator("dueno", "Propietario", "AdminSegura1!");
        creditService.UpdateCreditFinancingSettings(new UpdateCreditFinancingSettingsCommand(0m, 29.27m, 0, "America/Bogota"));

        var product = new Product("Horno", "SKU-TZ-1", "Hogar", null, 50m, 120m, 2);
        productRepo.Add(product);
        inventory.RegisterEntry(product.Id, 5, "Stock inicial");

        var customer = creditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Cliente Reloj", CustomerDocumentType.Cc, "50505050"));
        creditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(customer.CustomerId, 500m, "Cupo"));

        var sale = creditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
            customer.CustomerId,
            [new CreditSaleItemRequest(product.Id, 1)],
            InstallmentCount: 1,
            InstallmentFrequency: InstallmentFrequency.Monthly));

        var exitMovement = movementRepo.GetByProductId(product.Id).Single(m => m.MovementType == MovementType.Exit);
        var creditAudit = storeCredits.GetAuditHistory(sale.Id).Single(e => e.EventType == "Creation");
        var govLog = creditService.GetGovernanceAuditLogs(customer.CustomerId).Single(l => l.EventType == "CreditSaleAuthorized");

        Assert.Equal(expectedOperationNow, sale.CreatedAt);
        Assert.Equal(expectedOperationNow, exitMovement.Date);
        Assert.Equal(expectedOperationNow, creditAudit.OccurredAt);
        Assert.Equal(expectedDueDate, sale.DueDate);
        Assert.Equal(fixedUtc, govLog.OccurredAtUtc);
    }

    private static void SetAccountDueDate(SqliteDataContext context, int accountId, DateTime dueDate)
    {
        using var conn = context.CreateOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE StoreCreditAccounts SET DueDate = @DueDate WHERE Id = @Id;";
        cmd.Parameters.AddWithValue("@DueDate", dueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@Id", accountId);
        cmd.ExecuteNonQuery();
    }

    private sealed class ThrowingCurrencyCustomerCreditRepository(ICustomerCreditRepository inner) : ICustomerCreditRepository
    {
        public IEnumerable<Customer> GetAllCustomers() => inner.GetAllCustomers();
        public Customer? GetCustomerById(int id) => inner.GetCustomerById(id);
        public Customer? GetCustomerByCanonicalDocument(string canonicalDocument) => inner.GetCustomerByCanonicalDocument(canonicalDocument);
        public void AddCustomer(Customer customer) => inner.AddCustomer(customer);
        public void UpdateCustomer(Customer customer) => inner.UpdateCustomer(customer);
        public IEnumerable<CustomerCreditLine> GetAllCreditLines() => inner.GetAllCreditLines();
        public CustomerCreditLine? GetCreditLineByCustomerId(int customerId) => inner.GetCreditLineByCustomerId(customerId);
        public CustomerCreditLine? GetCreditLineById(int id) => inner.GetCreditLineById(id);
        public void AddCreditLine(CustomerCreditLine line) => inner.AddCreditLine(line);
        public void UpdateCreditLine(CustomerCreditLine line) => inner.UpdateCreditLine(line);
        public IEnumerable<CreditAuthorizationRequest> GetRequests(CreditRequestStatus? status = null, int? customerId = null) => inner.GetRequests(status, customerId);
        public CreditAuthorizationRequest? GetRequestById(int id) => inner.GetRequestById(id);
        public CreditAuthorizationRequest? GetPendingRequestByCustomerId(int customerId) => inner.GetPendingRequestByCustomerId(customerId);
        public void AddRequest(CreditAuthorizationRequest request) => inner.AddRequest(request);
        public void UpdateRequest(CreditAuthorizationRequest request) => inner.UpdateRequest(request);
        public void AddSaleItems(IEnumerable<StoreCreditSaleItem> items) => inner.AddSaleItems(items);
        public IReadOnlyList<StoreCreditSaleItem> GetSaleItemsByAccountId(int storeCreditAccountId) => inner.GetSaleItemsByAccountId(storeCreditAccountId);
        public IReadOnlyList<StoreCreditSaleItem> GetAllSaleItems() => inner.GetAllSaleItems();
        public void AddGovernanceAuditLog(CreditGovernanceAuditLog log) => inner.AddGovernanceAuditLog(log);
        public IReadOnlyList<CreditGovernanceAuditLog> GetGovernanceAuditLogs(int? customerId = null, DateTime? fromUtc = null, DateTime? toUtc = null) => inner.GetGovernanceAuditLogs(customerId, fromUtc, toUtc);
        public void UpdateCurrencyAmountsRange(
            IEnumerable<CustomerCreditLine> creditLines,
            IEnumerable<CreditAuthorizationRequest> pendingRequests,
            IEnumerable<StoreCreditSaleItem> saleItems) =>
            throw new InvalidOperationException("Fallo simulado durante conversión de líneas de crédito.");
    }

    private ServiceProvider BuildProvider(Func<DateTime>? utcNow = null) =>
        BuildProviderAtDir(_tempDir, utcNow);

    private static ServiceProvider BuildProviderAtDir(string dbDir, Func<DateTime>? utcNow = null)
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(dbDir);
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

    private sealed class NoOpDialogService : TiendaBodegas.UI.Services.IDialogService
    {
        public bool ShowProductForm(TiendaBodegas.UI.ViewModels.ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(TiendaBodegas.UI.ViewModels.SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(TiendaBodegas.UI.ViewModels.MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }

    private sealed class CustomerModalDialogStub(
        string fullName,
        CustomerDocumentType docType,
        string docNumber,
        string phone) : TiendaBodegas.UI.Services.IDialogService
    {
        public bool ShowProductForm(TiendaBodegas.UI.ViewModels.ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(TiendaBodegas.UI.ViewModels.SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(TiendaBodegas.UI.ViewModels.MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;

        public bool ShowCustomerForm(TiendaBodegas.UI.ViewModels.CustomerFormViewModel viewModel)
        {
            viewModel.FullName = fullName;
            viewModel.SelectedDocumentType = docType;
            viewModel.DocumentNumber = docNumber;
            viewModel.Phone = phone;
            viewModel.SaveCommand.Execute(null);
            return viewModel.CreatedCustomer != null;
        }
    }

    private sealed class CapturingConfirmDialogStub(Action<string> onConfirm) : TiendaBodegas.UI.Services.IDialogService
    {
        public bool ShowProductForm(TiendaBodegas.UI.ViewModels.ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(TiendaBodegas.UI.ViewModels.SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(TiendaBodegas.UI.ViewModels.MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title)
        {
            onConfirm(message);
            return true;
        }
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }
}
