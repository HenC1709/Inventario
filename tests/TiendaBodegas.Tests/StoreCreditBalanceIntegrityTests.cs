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
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests for PR 3 covering verified customer identity and currency enforcement on credit balance transfers,
/// non-cash accounting provenance, atomic reversal restoration, blocking reversals after excess consumption,
/// multicurrency Tendered/Excess conversion, idempotency, optimistic concurrency, rollback, and v24 migration.
/// </summary>
public class StoreCreditBalanceIntegrityTests : IDisposable
{
    private readonly string _tempDirectory;

    public StoreCreditBalanceIntegrityTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasBalanceIntegrityTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void ApplyCreditBalance_RejectsDifferentCustomersEvenWithSameName_AndFiltersViewModelCandidatesStrictly()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();

        var source = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Laura Gómez", 100m, "Compra 1", CustomerDocument: "CC 1010101010"));
        var sameCustomerTarget = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Laura Gómez", 80m, "Compra 2", CustomerDocument: "1010101010"));
        var differentCustomerSameName = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Laura Gómez", 90m, "Compra otra cliente", CustomerDocument: "CC 2020202020"));

        // Hydrate a legacy account with blank document directly in repository.
        var legacyNoDoc = StoreCreditAccount.Hydrate(
            id: 0,
            customerName: "Laura Gómez",
            customerDocument: "",
            customerPhone: "",
            movementId: null,
            dispatchId: null,
            productSummary: "Legado sin doc",
            originalAmount: 70m,
            paidAmount: 0m,
            status: StoreCreditStatus.Open,
            createdAt: DateTime.Now,
            dueDate: null,
            updatedAt: DateTime.Now,
            notes: "",
            createdByGuid: null,
            createdByName: "Sistema",
            currencyCode: "USD");
        creditRepo.AddAccount(legacyNoDoc);

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            source.Id, 150m, PaymentMethodType.Transfer, "TRF-ID-1",
            OperationId: "OP-ID-OVER", OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        // Different document (same name) must be rejected.
        Assert.Throws<InvalidOperationException>(() =>
            credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
                source.Id, differentCustomerSameName.Id, 30m, OperationId: "OP-DIFF-CUST")));

        // Blank legacy document must also be rejected.
        Assert.Throws<InvalidOperationException>(() =>
            credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
                source.Id, legacyNoDoc.Id, 30m, OperationId: "OP-BLANK-DOC")));

        Assert.Equal(50m, creditRepo.GetAccountById(source.Id)!.CustomerCreditBalance);
        Assert.Equal(90m, creditRepo.GetAccountById(differentCustomerSameName.Id)!.RemainingBalance);

        // ViewModel only exposes open accounts belonging to the same verified document.
        using var vm = new StoreCreditsViewModel(credits, new ConfirmingDialogStub(), settings, auth);
        vm.ShowSettledHistory();
        vm.SelectedAccount = vm.Accounts.Single(a => a.Id == source.Id);

        var candidate = Assert.Single(vm.AvailableTargetCreditsForBalance);
        Assert.Equal(sameCustomerTarget.Id, candidate.Id);
    }

    [Fact]
    public void ApplyCreditBalance_RejectsIncompatibleCurrencies_AndFiltersViewModelCandidates()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();

        var sourceUsd = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Mateo Moneda", 100m, "Compra USD", CustomerDocument: "CC 1020304050"));
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            sourceUsd.Id, 140m, PaymentMethodType.Transfer, "TRF-CUR-1",
            OperationId: "OP-CUR-OVER", OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        var targetCop = StoreCreditAccount.Hydrate(
            id: 0,
            customerName: "Mateo Moneda",
            customerDocument: "CC 1020304050",
            customerPhone: "",
            movementId: null,
            dispatchId: null,
            productSummary: "Crédito COP",
            originalAmount: 400000m,
            paidAmount: 0m,
            status: StoreCreditStatus.Open,
            createdAt: DateTime.Now,
            dueDate: null,
            updatedAt: DateTime.Now,
            notes: "",
            createdByGuid: null,
            createdByName: "Sistema",
            currencyCode: "COP");
        creditRepo.AddAccount(targetCop);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
                sourceUsd.Id, targetCop.Id, 40m, OperationId: "OP-CUR-MISMATCH")));

        Assert.Contains("monedas distintas", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(40m, creditRepo.GetAccountById(sourceUsd.Id)!.CustomerCreditBalance);
        Assert.Equal(400000m, creditRepo.GetAccountById(targetCop.Id)!.RemainingBalance);

        using var vm = new StoreCreditsViewModel(credits, new ConfirmingDialogStub(), settings, auth);
        vm.ShowSettledHistory();
        vm.SelectedAccount = vm.Accounts.Single(a => a.Id == sourceUsd.Id);
        Assert.Empty(vm.AvailableTargetCreditsForBalance);
    }

    [Fact]
    public void ApplyCreditBalance_TracksProvenance_DoesNotCountAsCash_AndReversalRestoresSourceBalance()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();

        var source = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Daniela Cruz", 100m, "Compra 1", CustomerDocument: "CC 1055443322"));
        var target = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Daniela Cruz", 50m, "Compra 2", CustomerDocument: "CC 1055443322"));

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            source.Id, 150m, PaymentMethodType.Transfer, "TRF-PROV-1",
            OperationId: "OP-PROV-OVER", OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        var applied = credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
            source.Id, target.Id, 50m, "Aplicación total", OperationId: "OP-PROV-APPLY"));

        // Provenance tracked and never labeled as Cash.
        Assert.Equal(source.Id, applied.SourceStoreCreditAccountId);
        Assert.True(applied.IsCreditBalanceTransfer);
        Assert.Contains("Saldo a favor", applied.PaymentMethodLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Efectivo", applied.PaymentMethodLabel, StringComparison.OrdinalIgnoreCase);

        // Settlement receipt reflects Saldo a favor rather than Efectivo.
        var receipt = credits.GetSettlementReceipt(target.Id);
        Assert.NotNull(receipt);
        Assert.Contains("Saldo a favor", receipt!.PaymentMethodLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Efectivo", receipt.PaymentMethodLabel, StringComparison.OrdinalIgnoreCase);

        // Employee audit summary must NOT count the internal credit balance transfer as a new cash collection.
        var adminSummary = Assert.Single(audit.GetEmployeeAuditSummaries(), s => s.UserGuid == auth.CurrentUser!.UserGuid);
        Assert.Equal(1, adminSummary.CreditPaymentsCount);
        Assert.Equal(100m, adminSummary.CreditCollectedAmount);

        var targetAuditEvent = Assert.Single(
            audit.GetEmployeeAuditEvents(category: "Cartera"),
            e => e.StoreCreditAccountId == target.Id && e.EventType == "Settlement");
        Assert.Equal("Saldo a favor", targetAuditEvent.PaymentMethodLabel);
        Assert.DoesNotContain("Efectivo", targetAuditEvent.ActionLabel, StringComparison.OrdinalIgnoreCase);

        // Reversing the applied payment reactivates target AND restores 50 back to source's CustomerCreditBalance.
        var reversal = credits.ReversePayment(new ReverseStoreCreditPaymentRequest(
            target.Id, applied.Id, "Aplicación errónea", OperationId: "OP-PROV-REV"));

        Assert.Equal(source.Id, reversal.SourceStoreCreditAccountId);
        Assert.True(reversal.IsCreditBalanceTransfer);
        Assert.Contains("Saldo a favor", reversal.PaymentMethodLabel, StringComparison.OrdinalIgnoreCase);

        var reloadedSource = creditRepo.GetAccountById(source.Id)!;
        var reloadedTarget = creditRepo.GetAccountById(target.Id)!;
        Assert.Equal(50m, reloadedSource.CustomerCreditBalance);
        Assert.Equal(StoreCreditStatus.Open, reloadedTarget.Status);
        Assert.Equal(50m, reloadedTarget.RemainingBalance);

        Assert.Contains(
            credits.GetAuditHistory(source.Id),
            e => e.EventType == "CreditBalanceRestored" && e.PreviousBalance == 0m && e.NewBalance == 50m && e.Amount == 50m);
    }

    [Fact]
    public void ReversePayment_BlocksWhenOverpaymentCreditBalanceWasAlreadyConsumed_AndDomainNeverMasksWithMathMax()
    {
        using var provider = BuildAuthenticatedProvider();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();

        var account = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Andrés Saldo", 100m, "Compra 1", CustomerDocument: "CC 1066554433"));

        var overPayment = credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            account.Id, 150m, PaymentMethodType.Transfer, "TRF-EXC-1",
            OperationId: "OP-EXC-OVER", OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        // Refund 20 of the 50 credit balance -> only 30 remains.
        credits.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
            account.Id, 20m, PaymentMethodType.Cash, Notes: "Devolución parcial", OperationId: "OP-EXC-REF"));

        // Reversing the original overpayment must be rejected instead of clamping balance to 0.
        var ex = Assert.Throws<InvalidOperationException>(() =>
            credits.ReversePayment(new ReverseStoreCreditPaymentRequest(
                account.Id, overPayment.Id, "Intento reversión tras reembolso", OperationId: "OP-EXC-REV")));
        Assert.Contains("utilizado o devuelto", ex.Message, StringComparison.OrdinalIgnoreCase);

        var persisted = creditRepo.GetAccountById(account.Id)!;
        Assert.Equal(StoreCreditStatus.Paid, persisted.Status);
        Assert.Equal(30m, persisted.CustomerCreditBalance);
        Assert.Single(credits.GetPayments(account.Id));

        // Direct domain check: ApplyLedgerRecalculation never masks negative CustomerCreditBalance with Math.Max.
        Assert.Throws<InvalidOperationException>(() =>
            persisted.ApplyLedgerRecalculation(netPaidAmount: 0m, creditBalanceDelta: -50m));

        // Direct domain check: Hydrate rejects negative CustomerCreditBalance.
        Assert.Throws<ArgumentOutOfRangeException>(() => StoreCreditAccount.Hydrate(
            id: 99,
            customerName: "Test",
            customerDocument: "CC 101010",
            customerPhone: "",
            movementId: null,
            dispatchId: null,
            productSummary: "",
            originalAmount: 100m,
            paidAmount: 0m,
            status: StoreCreditStatus.Open,
            createdAt: DateTime.Now,
            dueDate: null,
            updatedAt: DateTime.Now,
            notes: "",
            createdByGuid: null,
            createdByName: "Sistema",
            customerCreditBalance: -1m));
    }

    [Fact]
    public async Task CurrencyConversion_ConvertsAmountTenderedAndExcess_AndKeepsHistoricalReceiptConsistent()
    {
        using var provider = BuildAuthenticatedProvider(fixedExchangeRate: 4000m);
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var settings = provider.GetRequiredService<ISettingsService>();

        var account = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Multimoneda", 100m, "Compra USD", CustomerDocument: "CC 1077665544"));

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            account.Id, 150m, PaymentMethodType.Transfer, "TRF-FX-1",
            OperationId: "OP-FX-OVER", OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        await settings.UpdateSettingsAsync("Bodega COP", "COP", 5);

        var convertedPayment = Assert.Single(creditRepo.GetPaymentsByAccountId(account.Id));
        Assert.Equal("COP", convertedPayment.CurrencyCode);
        Assert.Equal(400000m, convertedPayment.Amount);
        Assert.Equal(200000m, convertedPayment.ExcessAmount);
        Assert.Equal(600000m, convertedPayment.TenderedAmount);

        var receipt = credits.GetSettlementReceipt(account.Id);
        Assert.NotNull(receipt);
        Assert.Equal("COP", receipt!.CurrencyCode);
        Assert.Equal(400000m, receipt.OriginalAmount);
        Assert.Equal(0m, receipt.PreviousPaymentsTotal);
        Assert.Equal(400000m, receipt.LastPaymentAmount);
        Assert.Equal(600000m, receipt.TenderedAmount);
        Assert.Equal(200000m, receipt.ExcessAmount);
        Assert.Equal(400000m, receipt.TotalPaid);
        Assert.Equal(0m, receipt.RemainingBalance);
        Assert.Equal(200000m, receipt.CustomerCreditBalance);
    }

    [Fact]
    public void DuplicateOperations_OptimisticConcurrency_AndRollback_ProtectTransfersAndRefunds()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();
        var unitOfWork = provider.GetRequiredService<IUnitOfWork>();

        var source = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Lucía Concurrencia", 100m, "Compra 1", CustomerDocument: "CC 1088776655"));
        var target = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Lucía Concurrencia", 200m, "Compra 2", CustomerDocument: "CC 1088776655"));

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            source.Id, 200m, PaymentMethodType.Transfer, "TRF-CONC",
            OperationId: "OP-CONC-OVER", OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        // 1. Immediate duplicate refund without OperationId is blocked.
        credits.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
            source.Id, 10m, PaymentMethodType.Cash, Notes: "Devolución 1"));
        Assert.Throws<InvalidOperationException>(() =>
            credits.RefundCustomerCreditBalance(new RefundCustomerCreditBalanceRequest(
                source.Id, 10m, PaymentMethodType.Cash, Notes: "Devolución 1")));

        // 2. Immediate duplicate application without OperationId is blocked.
        credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
            source.Id, target.Id, 20m, Notes: "Cruce 1"));
        Assert.Throws<InvalidOperationException>(() =>
            credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
                source.Id, target.Id, 20m, Notes: "Cruce 1")));

        // 3. Optimistic concurrency rejects stale account Version update.
        var snapshotA = creditRepo.GetAccountById(source.Id)!;
        var snapshotB = creditRepo.GetAccountById(source.Id)!;
        snapshotA.ConsumeCustomerCreditBalance(5m);
        creditRepo.UpdateAccount(snapshotA);
        snapshotB.ConsumeCustomerCreditBalance(5m);
        Assert.Throws<InvalidOperationException>(() => creditRepo.UpdateAccount(snapshotB));

        // 4. Atomic rollback on ApplyCustomerCreditBalanceToCredit when target persistence fails.
        var sourceBalanceBeforeRollback = creditRepo.GetAccountById(source.Id)!.CustomerCreditBalance;
        var targetRemainingBeforeRollback = creditRepo.GetAccountById(target.Id)!.RemainingBalance;
        var targetPaymentsBeforeRollback = creditRepo.GetPaymentsByAccountId(target.Id).Count();

        var failingRepo = new FailingOnTargetUpdateCreditRepository(creditRepo, target.Id);
        var failingManager = new StoreCreditManager(failingRepo, auth, unitOfWork, settings);

        Assert.Throws<IOException>(() =>
            failingManager.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
                source.Id, target.Id, 15m, OperationId: "OP-RB-APPLY")));

        Assert.Equal(sourceBalanceBeforeRollback, creditRepo.GetAccountById(source.Id)!.CustomerCreditBalance);
        Assert.Equal(targetRemainingBeforeRollback, creditRepo.GetAccountById(target.Id)!.RemainingBalance);
        Assert.Equal(targetPaymentsBeforeRollback, creditRepo.GetPaymentsByAccountId(target.Id).Count());
    }

    [Fact]
    public void MigrationV24_BackfillsLegacyFavCrSourceAccountId_Idempotently()
    {
        using var provider = BuildAuthenticatedProvider();
        var sqliteContext = provider.GetRequiredService<SqliteDataContext>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var creditRepo = provider.GetRequiredService<IStoreCreditRepository>();

        var source = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente V24", 100m, "Compra 1", CustomerDocument: "CC 1099887766"));
        var target = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente V24", 60m, "Compra 2", CustomerDocument: "CC 1099887766"));

        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            source.Id, 140m, PaymentMethodType.Cash, OperationId: "OP-V24-OVER",
            OverpaymentHandling: OverpaymentHandlingMode.CreditBalance));

        var applied = credits.ApplyCustomerCreditBalanceToCredit(new ApplyCustomerCreditBalanceRequest(
            source.Id, target.Id, 30m, OperationId: "OP-V24-APPLY"));

        // Simulate a pre-v24 StoreCreditPayments table without SourceStoreCreditAccountId.
        using (var conn = sqliteContext.CreateRawOpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                PRAGMA foreign_keys = OFF;
                CREATE TABLE StoreCreditPayments_Legacy (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    StoreCreditAccountId INTEGER NOT NULL,
                    Date TEXT NOT NULL,
                    Amount TEXT NOT NULL,
                    PaymentMethod INTEGER NOT NULL DEFAULT 0 CHECK (PaymentMethod IN (0, 1, 2, 3, 4)),
                    ReferenceCode TEXT NOT NULL DEFAULT '',
                    Notes TEXT NOT NULL DEFAULT '',
                    ReceivedByGuid TEXT NOT NULL DEFAULT '',
                    ReceivedByName TEXT NOT NULL DEFAULT 'Sistema',
                    CurrencyCode TEXT NOT NULL DEFAULT '',
                    EntryKind INTEGER NOT NULL DEFAULT 0,
                    OperationId TEXT NOT NULL DEFAULT '',
                    ReversedPaymentId INTEGER NULL,
                    ReceiptCode TEXT NOT NULL DEFAULT '',
                    TenderedAmount TEXT NOT NULL DEFAULT '',
                    ExcessAmount TEXT NOT NULL DEFAULT '0',
                    OverpaymentMode INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (StoreCreditAccountId) REFERENCES StoreCreditAccounts (Id) ON DELETE CASCADE
                );
                INSERT INTO StoreCreditPayments_Legacy (
                    Id, StoreCreditAccountId, Date, Amount, PaymentMethod, ReferenceCode, Notes,
                    ReceivedByGuid, ReceivedByName, CurrencyCode, EntryKind, OperationId, ReversedPaymentId,
                    ReceiptCode, TenderedAmount, ExcessAmount, OverpaymentMode
                )
                SELECT
                    Id, StoreCreditAccountId, Date, Amount, PaymentMethod, ReferenceCode, Notes,
                    ReceivedByGuid, ReceivedByName, CurrencyCode, EntryKind, OperationId, ReversedPaymentId,
                    ReceiptCode, TenderedAmount, ExcessAmount, OverpaymentMode
                FROM StoreCreditPayments;
                DROP TABLE StoreCreditPayments;
                ALTER TABLE StoreCreditPayments_Legacy RENAME TO StoreCreditPayments;
                CREATE INDEX IX_StoreCreditPayments_AccountId ON StoreCreditPayments (StoreCreditAccountId);
                CREATE INDEX IX_StoreCreditPayments_Date ON StoreCreditPayments (Date);
                CREATE UNIQUE INDEX UX_StoreCreditPayments_OperationId ON StoreCreditPayments (OperationId) WHERE OperationId <> '';
                CREATE UNIQUE INDEX UX_StoreCreditPayments_ReversedPaymentId ON StoreCreditPayments (ReversedPaymentId) WHERE ReversedPaymentId IS NOT NULL;
                DELETE FROM SchemaVersions WHERE Version = 24;
                PRAGMA foreign_keys = ON;
                """;
            cmd.ExecuteNonQuery();
        }

        SqliteSchemaMigrator.Migrate(sqliteContext);
        SqliteSchemaMigrator.Migrate(sqliteContext);

        var migratedPayment = creditRepo.GetPaymentById(applied.Id);
        Assert.NotNull(migratedPayment);
        Assert.Equal(source.Id, migratedPayment!.SourceStoreCreditAccountId);
        Assert.True(migratedPayment.IsCreditBalanceTransfer);
    }

    private ServiceProvider BuildAuthenticatedProvider(decimal? fixedExchangeRate = null)
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        if (fixedExchangeRate.HasValue)
            services.AddSingleton<IExchangeRateService>(new FixedExchangeRateStub(fixedExchangeRate.Value));
        else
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

    private sealed class FixedExchangeRateStub(decimal rate) : IExchangeRateService
    {
        public Task<ExchangeRateQuote> GetExchangeRateAsync(
            string fromCurrency,
            string toCurrency,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExchangeRateQuote(
                fromCurrency,
                toCurrency,
                rate,
                DateOnly.FromDateTime(DateTime.UtcNow),
                "TestStub",
                IsFallback: false));
    }

    private sealed class FailingOnTargetUpdateCreditRepository(IStoreCreditRepository inner, int failAccountId) : IStoreCreditRepository
    {
        public IEnumerable<StoreCreditAccount> GetAllAccounts() => inner.GetAllAccounts();
        public int CountAccountsByStatus(StoreCreditStatus status) => inner.CountAccountsByStatus(status);
        public StoreCreditAccount? GetAccountById(int id) => inner.GetAccountById(id);
        public StoreCreditAccount? GetAccountByDispatchId(int dispatchId) => inner.GetAccountByDispatchId(dispatchId);
        public bool ExistsAccountByMovementId(int movementId) => inner.ExistsAccountByMovementId(movementId);
        public void AddAccount(StoreCreditAccount account) => inner.AddAccount(account);

        public void UpdateAccount(StoreCreditAccount account)
        {
            if (account.Id == failAccountId)
                throw new IOException("Fallo simulado al actualizar cuenta destino.");

            inner.UpdateAccount(account);
        }

        public IEnumerable<StoreCreditPayment> GetPaymentsByAccountId(int accountId) => inner.GetPaymentsByAccountId(accountId);
        public IEnumerable<StoreCreditPayment> GetAllPayments() => inner.GetAllPayments();
        public void AddPayment(StoreCreditPayment payment) => inner.AddPayment(payment);
        public StoreCreditPayment? GetPaymentById(int paymentId) => inner.GetPaymentById(paymentId);
        public StoreCreditPayment? GetPaymentByOperationId(string operationId) => inner.GetPaymentByOperationId(operationId);
        public bool HasReversalForPayment(int paymentId) => inner.HasReversalForPayment(paymentId);
        public void AddAuditEntry(StoreCreditAuditEntry entry) => inner.AddAuditEntry(entry);
        public IEnumerable<StoreCreditAuditEntry> GetAuditEntriesByAccountId(int accountId) => inner.GetAuditEntriesByAccountId(accountId);
        public IEnumerable<StoreCreditAuditEntry> GetAllAuditEntries() => inner.GetAllAuditEntries();
        public StoreCreditAuditEntry? GetAuditEntryByTransactionId(string transactionId) => inner.GetAuditEntryByTransactionId(transactionId);
        public void AddStockMovementLink(int storeCreditAccountId, int exitMovementId, int productId, int quantity) =>
            inner.AddStockMovementLink(storeCreditAccountId, exitMovementId, productId, quantity);
        public IReadOnlyList<StoreCreditStockMovementLink> GetStockMovementLinksByAccountId(int storeCreditAccountId) =>
            inner.GetStockMovementLinksByAccountId(storeCreditAccountId);
        public bool TryMarkStockMovementRestored(int linkId, int restoredMovementId, DateTime restoredAt) =>
            inner.TryMarkStockMovementRestored(linkId, restoredMovementId, restoredAt);
        public void UpdateCurrencyAmountsRange(IEnumerable<StoreCreditAccount> accounts, IEnumerable<StoreCreditPayment> payments) =>
            inner.UpdateCurrencyAmountsRange(accounts, payments);
    }
}
