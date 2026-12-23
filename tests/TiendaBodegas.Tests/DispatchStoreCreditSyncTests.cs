using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests verifying AUD-007: synchronized lifecycle between DispatchOrder and StoreCreditAccount,
/// automatic refund ledger entries on partial or fully paid dispatch returns/stops, and prevention of
/// unrefunded or decoupled manual credit cancellations.
/// </summary>
public sealed class DispatchStoreCreditSyncTests : IDisposable
{
    private readonly string _tempDirectory;

    public DispatchStoreCreditSyncTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud007Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void ReturnDispatch_WithPartialPayment_RecordsSignedRefundReconcilesKpisAndAudits()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();

        auth.RegisterInitialAdministrator("admin", "Admin", "admin123");
        var product = catalog.GetAllProducts().First();

        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 1020304050", "Cliente Parcial", 10_000m);
        var order = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            2,
            "Cliente Parcial",
            "Calle 45 #10-20",
            DispatchPaymentMethod.Prepaid,
            CustomShippingFee: 5m,
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "1020304050"));

        var account = Assert.Single(credits.GetAccounts());
        var partialAmount = Math.Round(account.OriginalAmount / 2m, 2, MidpointRounding.AwayFromZero);

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            account.Id,
            partialAmount,
            PaymentMethodType.Transfer,
            "TRF-001"));

        dispatches.ApproveDispatch(order.Id);
        dispatches.MarkDispatched(order.Id);
        dispatches.ReturnDispatch(order.Id, "Producto devuelto por talla");

        var updatedAccount = credits.GetAccounts().Single(a => a.Id == account.Id);
        Assert.Equal(StoreCreditStatus.Cancelled, updatedAccount.Status);
        Assert.Equal(0m, updatedAccount.PaidAmount);
        Assert.Equal(0m, updatedAccount.RemainingBalance);
        Assert.Contains("reembolso", updatedAccount.Notes, StringComparison.OrdinalIgnoreCase);

        // Payments ledger must contain original +partial and refund -partial summing to exactly 0.
        var payments = credits.GetPayments(account.Id);
        Assert.Equal(2, payments.Count);
        Assert.Contains(payments, p => p.Amount == partialAmount && !p.IsRefund);
        Assert.Contains(payments, p => p.Amount == -partialAmount && p.IsRefund);
        Assert.Equal(0m, payments.Sum(p => p.Amount));

        // Portfolio KPI TotalCollectedAmount matches payments sum (0).
        var summary = credits.GetSummary();
        Assert.Equal(0m, summary.TotalCollectedAmount);
        Assert.Equal(0m, summary.TotalReceivableBalance);

        // Employee audit includes both the installment and the refund entry.
        var carteraEvents = audit.GetEmployeeAuditEvents(category: "Cartera");
        Assert.Contains(carteraEvents, e => e.MonetaryAmount == partialAmount && e.ActionLabel.Contains("Abono", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(carteraEvents, e => e.MonetaryAmount == -partialAmount && e.ActionLabel.Contains("Reembolso", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReturnDispatch_WhenStoreCreditAlreadyFullyPaid_RefundsAndCancelsPaidAccount()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        auth.RegisterInitialAdministrator("admin", "Admin", "admin123");
        var product = catalog.GetAllProducts().First();
        var initialStock = inventory.GetTotalStockByProduct(product.Id);

        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "PPT 7654321", "Cliente Pagado", 10_000m);
        var order = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Cliente Pagado",
            "Carrera 15 #80-10",
            DispatchPaymentMethod.Prepaid,
            CustomShippingFee: 4m,
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "PPT 7654321"));

        var account = Assert.Single(credits.GetAccounts());
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            account.Id,
            account.OriginalAmount,
            PaymentMethodType.Cash));

        Assert.Equal(StoreCreditStatus.Paid, credits.GetAccounts().Single().Status);

        dispatches.ApproveDispatch(order.Id);
        dispatches.MarkDispatched(order.Id);
        dispatches.ReturnDispatch(order.Id, "Devolución total con garantía");

        Assert.Equal(initialStock, inventory.GetTotalStockByProduct(product.Id));
        var refunded = credits.GetAccounts().Single(a => a.Id == account.Id);
        Assert.Equal(StoreCreditStatus.Cancelled, refunded.Status);
        Assert.Equal(0m, refunded.PaidAmount);

        var payments = credits.GetPayments(account.Id);
        Assert.Equal(2, payments.Count);
        Assert.Equal(0m, payments.Sum(p => p.Amount));
        Assert.Equal(0m, credits.GetSummary().TotalCollectedAmount);
    }

    [Fact]
    public void ManualCancelCredit_BlocksActiveLinkedDispatchesAndUnrefundedPartialPayments()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var dispatches = provider.GetRequiredService<IDispatchService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();

        auth.RegisterInitialAdministrator("admin", "Admin", "admin123");
        var product = catalog.GetAllProducts().First();

        // 1. Cannot manually cancel a credit linked to an active (non-stopped/non-returned) dispatch.
        CreditLineTestHelper.AuthorizeCustomerCredit(provider, "CC 1020304050", "Cliente Envío Activo", 10_000m);
        var order = dispatches.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Cliente Envío Activo",
            "Av. 9 #12-34",
            DispatchPaymentMethod.Prepaid,
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "1020304050"));

        var linkedCredit = Assert.Single(credits.GetAccounts());
        Assert.Throws<InvalidOperationException>(() =>
            credits.CancelCredit(linkedCredit.Id, "Intento anulación desacoplada"));

        // 2. Cannot silently cancel a manual credit that already has partial payments collected.
        var manual = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Con Abono",
            100m,
            "Saldo manual",
            CustomerDocument: "1098765432"));
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(manual.Id, 30m, PaymentMethodType.Cash));

        Assert.Throws<InvalidOperationException>(() =>
            credits.CancelCredit(manual.Id, "Anulación sin reembolso"));

        var stillOpen = credits.GetAccounts().Single(a => a.Id == manual.Id);
        Assert.Equal(StoreCreditStatus.Open, stillOpen.Status);
        Assert.Equal(30m, stillOpen.PaidAmount);
    }

    private ServiceProvider BuildServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);
        return provider;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempDirectory))
                Directory.Delete(_tempDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
