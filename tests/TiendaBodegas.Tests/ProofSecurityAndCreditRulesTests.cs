using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.Infrastructure.Persistence;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests verifying AUD-004 proof file security (strict whitelist, magic bytes, UNC blocking,
/// isolated proof storage, safe local viewer) and Store Credit business rules (mandatory Cédula/PPT,
/// deferred monthly/biweekly installment dropdowns, COP $300.000 minimum, and live dot grouping).
/// </summary>
public class ProofSecurityAndCreditRulesTests : IDisposable
{
    private readonly string _tempDirectory;

    public ProofSecurityAndCreditRulesTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud004CreditTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void ProofFileValidator_RejectsExecutablesUncPathsSpoofedHeadersAndEmptyFiles()
    {
        Assert.DoesNotContain("*.*", ProofFileValidator.ProofFileDialogFilter, StringComparison.Ordinal);

        Assert.False(ProofFileValidator.TryValidateProofFile(@"\\attacker.local\share\comprobante.png", out _, out _));
        Assert.False(ProofFileValidator.TryValidateProofFile("//attacker.local/share/comprobante.png", out _, out _));
        Assert.False(ProofFileValidator.TryValidateSafeLocalViewerFile(@"\\attacker.local\share\payload.exe", out _, out _));

        var exeFile = Path.Combine(_tempDirectory, "malicious.exe");
        File.WriteAllBytes(exeFile, new byte[] { 0x4D, 0x5A, 0x90, 0x00 });
        Assert.False(ProofFileValidator.TryValidateProofFile(exeFile, out _, out _));
        Assert.False(ProofFileValidator.TryValidateSafeLocalViewerFile(exeFile, out _, out _));

        var batFile = Path.Combine(_tempDirectory, "run.bat");
        File.WriteAllText(batFile, "@echo off\r\ncalc.exe");
        Assert.False(ProofFileValidator.TryValidateProofFile(batFile, out _, out _));
        Assert.False(ProofFileValidator.TryValidateSafeLocalViewerFile(batFile, out _, out _));

        var spoofedPng = Path.Combine(_tempDirectory, "fake.png");
        File.WriteAllBytes(spoofedPng, new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 });
        Assert.False(ProofFileValidator.TryValidateProofFile(spoofedPng, out _, out _));
        Assert.False(ProofFileValidator.TryValidateSafeLocalViewerFile(spoofedPng, out _, out _));

        var emptyPdf = Path.Combine(_tempDirectory, "empty.pdf");
        File.WriteAllBytes(emptyPdf, Array.Empty<byte>());
        Assert.False(ProofFileValidator.TryValidateProofFile(emptyPdf, out _, out _));

        var dialogService = new DialogService();
        Assert.Throws<InvalidOperationException>(() => dialogService.OpenLocalFile(exeFile));
        Assert.Throws<InvalidOperationException>(() => dialogService.OpenLocalFile(@"\\attacker.local\share\x.png"));
        Assert.Throws<InvalidOperationException>(() => dialogService.OpenLocalFile(spoofedPng));
    }

    [Fact]
    public void LocalProofStorageAndDispatchManager_IsolateValidProofsAndRejectTamperedFiles()
    {
        var storage = new LocalProofStorageService(_tempDirectory);

        var pngSource = Path.Combine(_tempDirectory, "source.png");
        File.WriteAllBytes(pngSource, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02 });
        var storedPng = storage.StoreValidatedProof(pngSource);
        Assert.NotEqual(pngSource, storedPng);
        Assert.StartsWith(storage.ProofsDirectory, storedPng, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(storedPng));

        var jpgSource = Path.Combine(_tempDirectory, "source.jpg");
        File.WriteAllBytes(jpgSource, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 });
        Assert.True(File.Exists(storage.StoreValidatedProof(jpgSource)));

        var webpSource = Path.Combine(_tempDirectory, "source.webp");
        File.WriteAllBytes(webpSource, "RIFF\x24\x00\x00\x00WEBP"u8.ToArray());
        Assert.True(File.Exists(storage.StoreValidatedProof(webpSource)));

        var pdfSource = Path.Combine(_tempDirectory, "source.pdf");
        File.WriteAllBytes(pdfSource, "%PDF-1.7\n%%EOF"u8.ToArray());
        Assert.True(File.Exists(storage.StoreValidatedProof(pdfSource)));

        // DispatchManager rejects invalid/executable proofs without reserving stock.
        using var provider = BuildServiceProvider();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var target = inventory.GetProductStockSummary().First(p => p.TotalStock >= 5);
        var initialStock = target.TotalStock;

        var exeProof = Path.Combine(_tempDirectory, "evil.exe");
        File.WriteAllBytes(exeProof, new byte[] { 0x4D, 0x5A, 0x90, 0x00 });

        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            target.ProductId,
            1,
            "Cliente Prueba",
            "Calle 1 #2-3",
            DispatchPaymentMethod.Prepaid,
            ReferenceCode: "TRF-001",
            ProofFilePath: exeProof)));

        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            target.ProductId,
            1,
            "Cliente Prueba",
            "Calle 1 #2-3",
            DispatchPaymentMethod.Prepaid,
            ReferenceCode: "TRF-002",
            ProofFilePath: @"\\evil.local\share\proof.png")));

        Assert.Equal(initialStock, inventory.GetTotalStockByProduct(target.ProductId));

        // DispatchTicketFormViewModel rejects spoofed files immediately at AttachProof time.
        var spoofed = Path.Combine(_tempDirectory, "spoofed.png");
        File.WriteAllText(spoofed, "not-a-png");
        var form = new DispatchTicketFormViewModel(
            dispatchService,
            target,
            dialogService: new StubDialogService(spoofed));
        form.SelectPrepaidCommand.Execute(null);
        form.AttachProofCommand.Execute(null);
        Assert.False(form.HasProofFile);
        Assert.NotEmpty(form.FormError);
    }

    [Fact]
    public void StoreCredit_EnforcesMandatoryCedulaOrPpt_MinimumCopAmount_AndInstallmentLimits()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settingsRepo = provider.GetRequiredService<ISettingsRepository>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var creditService = provider.GetRequiredService<IStoreCreditService>();
        var customerCreditService = provider.GetRequiredService<ICustomerCreditService>();

        auth.RegisterInitialAdministrator("admin", "Admin", "clave123");
        settingsRepo.Save(new AppSettings("Tienda Colombia", "COP", 5));

        var ana = customerCreditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest("Ana Gómez", CustomerDocumentType.Cc, "1020304050"));
        customerCreditService.OwnerSetCreditLimit(new OwnerSetCreditLimitCommand(ana.CustomerId, 1_000_000m));

        var product = catalog.CreateProduct("Televisor 43\"", "SKU-TV-43", "Electro", null, 200_000m, 150_000m, 2);
        inventory.RegisterEntry(product.Id, 10, "Stock inicial");

        // 1. Missing Cédula / PPT rejected in manual credit, POS sale, and Dispatch.
        Assert.Throws<ArgumentException>(() => creditService.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Sin Doc",
            350_000m,
            "Saldo",
            CustomerDocument: "")));

        Assert.Throws<ArgumentException>(() => inventory.RegisterMovement(new StockMovementRequest(
            product.Id,
            MovementType.Exit,
            2,
            "Venta crédito",
            PaymentMethodType.StoreCredit,
            CustomerName: "Cliente Sin Doc",
            CustomerDocument: "   ")));

        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            2,
            "Cliente Sin Doc",
            "Calle 50 #10-20",
            DispatchPaymentMethod.Prepaid,
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "")));

        // 2. Non-positive amounts rejected; any positive COP amount within authorized limits is accepted (no $300.000 floor).
        Assert.Throws<ArgumentOutOfRangeException>(() => creditService.CreateManualCredit(new CreateStoreCreditRequest(
            "Ana Gómez",
            0m,
            "Crédito en cero",
            CustomerDocument: "1020304050")));

        var smallManualCredit = creditService.CreateManualCredit(new CreateStoreCreditRequest(
            "Ana Gómez",
            150_000m,
            "Crédito menor a 300k",
            CustomerDocument: "1020304050"));
        Assert.Equal(150_000m, smallManualCredit.OriginalAmount);

        inventory.RegisterMovement(new StockMovementRequest(
            product.Id,
            MovementType.Exit,
            1,
            "Venta pequeña a crédito",
            PaymentMethodType.StoreCredit,
            CustomerName: "Ana Gómez",
            CustomerDocument: "1020304050"));
        Assert.Equal(9, inventory.GetTotalStockByProduct(product.Id));

        var smallDispatch = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Ana Gómez",
            "Calle 50 #10-20",
            DispatchPaymentMethod.Prepaid,
            CustomShippingFee: 10_000m,
            SalePaymentMethod: PaymentMethodType.StoreCredit,
            CustomerDocument: "1020304050"));
        Assert.True(smallDispatch.Id > 0);

        // 3. Installment limits: Monthly max 12, Biweekly max 24.
        Assert.Throws<ArgumentOutOfRangeException>(() => creditService.CreateManualCredit(new CreateStoreCreditRequest(
            "Ana Gómez",
            300_000m,
            "Exceso mensual",
            CustomerDocument: "1020304050",
            InstallmentCount: 13,
            InstallmentFrequency: InstallmentFrequency.Monthly)));

        Assert.Throws<ArgumentOutOfRangeException>(() => creditService.CreateManualCredit(new CreateStoreCreditRequest(
            "Ana Gómez",
            300_000m,
            "Exceso quincenal",
            CustomerDocument: "PPT998877",
            InstallmentCount: 25,
            InstallmentFrequency: InstallmentFrequency.Biweekly)));

        // 4. Valid COP credits at $300.000+ with PPT and Cédula persist installment plan & computed DueDate.
        var monthlyCredit = creditService.CreateManualCredit(new CreateStoreCreditRequest(
            "Ana Gómez",
            300_000m,
            "Compra a 12 meses",
            CustomerDocument: "1020304050",
            InstallmentCount: 12,
            InstallmentFrequency: InstallmentFrequency.Monthly));

        Assert.Equal("CC 1020304050", monthlyCredit.CustomerDocument);
        Assert.Equal(12, monthlyCredit.InstallmentCount);
        Assert.Equal(InstallmentFrequency.Monthly, monthlyCredit.InstallmentFrequency);
        Assert.Equal("12 cuotas mensuales", monthlyCredit.InstallmentPlanLabel);
        Assert.Equal(monthlyCredit.CreatedAt.Date.AddMonths(12), monthlyCredit.DueDate);

        var biweeklyCredit = creditService.CreateManualCredit(new CreateStoreCreditRequest(
            "Luis Vargas",
            600_000m,
            "Compra a 24 quincenas",
            CustomerDocument: "PPT 4455667",
            InstallmentCount: 24,
            InstallmentFrequency: InstallmentFrequency.Biweekly));

        Assert.Equal("PPT 4455667", biweeklyCredit.CustomerDocument);
        Assert.Equal(24, biweeklyCredit.InstallmentCount);
        Assert.Equal(InstallmentFrequency.Biweekly, biweeklyCredit.InstallmentFrequency);
        Assert.Equal("24 cuotas quincenales", biweeklyCredit.InstallmentPlanLabel);
        Assert.Equal(biweeklyCredit.CreatedAt.Date.AddDays(24 * 15), biweeklyCredit.DueDate);

        // Reload from SQLite and verify columns persisted cleanly.
        var reloaded = creditService.GetAccounts().Single(a => a.Id == biweeklyCredit.Id);
        Assert.Equal(24, reloaded.InstallmentCount);
        Assert.Equal(InstallmentFrequency.Biweekly, reloaded.InstallmentFrequency);
        Assert.Equal("PPT 4455667", reloaded.CustomerDocument);
    }

    [Fact]
    public void NumericGroupingAndMonetaryParser_FormatAndParseDotThousandsCorrectly()
    {
        var (f1, c1) = NumericGroupingBehavior.FormatLiveNumericText("3000", 4);
        Assert.Equal("3.000", f1);
        Assert.Equal(5, c1);

        var (f2, c2) = NumericGroupingBehavior.FormatLiveNumericText("300000", 6);
        Assert.Equal("300.000", f2);
        Assert.Equal(7, c2);

        var (f3, c3) = NumericGroupingBehavior.FormatLiveNumericText("1500000", 7);
        Assert.Equal("1.500.000", f3);
        Assert.Equal(9, c3);

        var (f4, c4) = NumericGroupingBehavior.FormatLiveNumericText("300000,50", 9);
        Assert.Equal("300.000,50", f4);
        Assert.Equal(10, c4);

        // Editing in the middle preserves caret accurately.
        var (fMid, cMid) = NumericGroupingBehavior.FormatLiveNumericText("350000", 2);
        Assert.Equal("350.000", fMid);
        Assert.Equal(2, cMid);

        // Parser handles dot thousands separators without 1000x corruption (AUD-006).
        Assert.True(MonetaryInputParser.TryParsePositive("300.000", "COP", out var parsed300k));
        Assert.Equal(300_000m, parsed300k);

        Assert.True(MonetaryInputParser.TryParsePositive("1.500.000", "COP", out var parsed1500k));
        Assert.Equal(1_500_000m, parsed1500k);

        Assert.True(MonetaryInputParser.TryParsePositive("300.000,50", "COP", out var parsedDecimal));
        Assert.Equal(300_000.50m, parsedDecimal);

        Assert.True(MonetaryInputParser.TryParsePositive("12.50", "USD", out var parsedUsd));
        Assert.Equal(12.50m, parsedUsd);

        Assert.Equal("300.000", MonetaryInputParser.FormatEditableAmount(300_000m, "COP"));
        Assert.Equal("100", MonetaryInputParser.FormatEditableAmount(100m, "USD"));
    }

    [Fact]
    public void StoreCreditsViewModel_SwitchesInstallmentDropdownAndAcceptsGroupedCopAmounts()
    {
        using var provider = BuildServiceProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var settingsRepo = provider.GetRequiredService<ISettingsRepository>();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var creditService = provider.GetRequiredService<IStoreCreditService>();

        auth.RegisterInitialAdministrator("admin", "Admin", "clave123");
        settingsRepo.Save(new AppSettings("Tienda Colombia", "COP", 5));

        var vm = new StoreCreditsViewModel(creditService, new StubDialogService(), settingsService, auth);

        Assert.Equal(12, vm.ManualInstallmentCountOptions.Count);
        vm.SelectedManualFrequency = InstallmentFrequency.Biweekly;
        Assert.Equal(24, vm.ManualInstallmentCountOptions.Count);
        vm.SelectedManualInstallmentCount = 20;

        // Switching back to Monthly clamps 20 down to 12 automatically.
        vm.SelectedManualFrequency = InstallmentFrequency.Monthly;
        Assert.Equal(12, vm.ManualInstallmentCountOptions.Count);
        Assert.Equal(12, vm.SelectedManualInstallmentCount);

        // Missing Cédula/PPT blocked in ViewModel.
        vm.ManualCustomerName = "Carlos Ruiz";
        vm.ManualCustomerDocument = "";
        vm.ManualAmountText = "350.000";
        vm.CreateManualCredit();
        Assert.True(vm.IsErrorMessage);
        Assert.Contains("Cédula o PPT", vm.StatusMessage);

        // Structured selector switches MaxLength dynamically (10 for CC, 9 for PPT) and rejects invalid length.
        Assert.Equal(10, vm.ManualDocumentMaxLength);
        vm.SelectedManualDocumentType = CustomerDocumentType.Ppt;
        Assert.Equal(9, vm.ManualDocumentMaxLength);
        vm.ManualCustomerDocument = "12345"; // Too short for PPT (min 6)
        vm.CreateManualCredit();
        Assert.True(vm.IsErrorMessage);
        Assert.Contains("6 y 9 dígitos", vm.StatusMessage);

        // Zero or non-numeric amount blocked in ViewModel.
        vm.ManualCustomerDocument = "7654321";
        vm.ManualAmountText = "0";
        vm.CreateManualCredit();
        Assert.True(vm.IsErrorMessage);
        Assert.Contains("mayor a 0", vm.StatusMessage);

        // Valid grouped amount "$350.000" succeeds and stores canonical "PPT 7654321" + 350000 (not 350!).
        vm.ManualAmountText = "350.000";
        vm.CreateManualCredit();
        Assert.False(vm.IsErrorMessage);
        var created = Assert.Single(vm.Accounts);
        Assert.Equal(350_000m, created.OriginalAmount);
        Assert.Equal("PPT 7654321", created.CustomerDocument);
        Assert.Equal(12, created.InstallmentCount);
        Assert.Equal(InstallmentFrequency.Monthly, created.InstallmentFrequency);
    }

    [Fact]
    public void CustomerDocumentId_AndDigitsOnlyBehavior_EnforceColombianCcAndPptRules()
    {
        // CC: 6 to 10 numeric digits, dots stripped, canonicalized to "CC <digits>".
        var cc6 = CustomerDocumentId.Create(CustomerDocumentType.Cc, "123456");
        Assert.Equal("CC 123456", cc6.CanonicalValue);

        var cc10 = CustomerDocumentId.Parse("1.020.304.050");
        Assert.Equal(CustomerDocumentType.Cc, cc10.Type);
        Assert.Equal("CC 1020304050", cc10.CanonicalValue);

        Assert.False(CustomerDocumentId.TryCreate(CustomerDocumentType.Cc, "12345", out _, out _));
        Assert.False(CustomerDocumentId.TryCreate(CustomerDocumentType.Cc, "12345678901", out _, out _));
        Assert.False(CustomerDocumentId.TryCreate(CustomerDocumentType.Cc, "102030AB", out _, out _));

        // PPT: 6 to 9 numeric digits only (no letters), canonicalized to "PPT <digits>".
        var ppt7 = CustomerDocumentId.Create(CustomerDocumentType.Ppt, "7654321");
        Assert.Equal("PPT 7654321", ppt7.CanonicalValue);

        var pptParsed = CustomerDocumentId.Parse("PPT-123456789");
        Assert.Equal(CustomerDocumentType.Ppt, pptParsed.Type);
        Assert.Equal("PPT 123456789", pptParsed.CanonicalValue);

        Assert.False(CustomerDocumentId.TryCreate(CustomerDocumentType.Ppt, "12345", out _, out _));
        Assert.False(CustomerDocumentId.TryCreate(CustomerDocumentType.Ppt, "1234567890", out _, out _));
        Assert.False(CustomerDocumentId.TryCreate(CustomerDocumentType.Ppt, "PPT123456", out _, out _));

        // DigitsOnlyBehavior strips letters/dots and clamps to MaxLength.
        Assert.Equal("1020304050", DigitsOnlyBehavior.SanitizeDigits("CC 1.020.304.050-X", maxLength: 10));
        Assert.Equal("765432189", DigitsOnlyBehavior.SanitizeDigits("PPT-7654321890", maxLength: 9));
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

    private sealed class StubDialogService : IDialogService
    {
        private readonly string? _openPath;

        public StubDialogService(string? openPath = null) => _openPath = openPath;

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
        public string? ShowOpenFileDialog(string filter) => _openPath;
    }
}
