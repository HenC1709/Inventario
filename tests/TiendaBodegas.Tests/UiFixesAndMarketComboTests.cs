using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Services;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests covering proprietary LICENSE.txt update, market combo barcode label generation
/// (Code 128 and GS1 prefix-21 EAN-13), and the modal ManualStoreCreditFormViewModel workflow.
/// </summary>
public class UiFixesAndMarketComboTests : IDisposable
{
    private readonly string _tempDirectory;

    public UiFixesAndMarketComboTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowUiFixesTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void ProprietaryLicense_UsesLicenseTxtAndRemovesMitFromViewModels()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var licenseTxt = Path.Combine(repoRoot, "LICENSE.txt");
        Assert.True(File.Exists(licenseTxt));

        var licenseContent = File.ReadAllText(licenseTxt);
        Assert.Contains("Todos los derechos reservados", licenseContent);
        Assert.DoesNotContain("MIT License", licenseContent, StringComparison.OrdinalIgnoreCase);

        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var loginVm = provider.GetRequiredService<LoginViewModel>();
        var settingsVm = provider.GetRequiredService<SettingsViewModel>();
        Assert.DoesNotContain("MIT", loginVm.CopyrightPrimaryText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MIT", loginVm.CopyrightSecondaryText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MIT", settingsVm.AppVersionText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BarcodeLabelViewModel_MarketCombo_CombinesProductsAppliesDiscountAndGeneratesCode128AndEan13()
    {
        var barcodeService = new ZXingBarcodeService();
        var dialog = new FakeDialogService();
        var products = new[]
        {
            new ProductStockSummaryDto(1, "ARR-001", "Arroz 1kg", "Alimentos", 1, "Prov", 2000m, 4000m, 5, 50, false, false, "En Stock"),
            new ProductStockSummaryDto(2, "ACE-002", "Aceite 1L", "Alimentos", 1, "Prov", 6000m, 12000m, 5, 20, false, false, "En Stock")
        };

        var vm = new BarcodeLabelViewModel(
            barcodeService,
            dialog,
            product: null,
            currencyCode: "COP",
            batchProducts: products);

        vm.SelectComboMode();
        Assert.True(vm.IsComboMode);
        Assert.True(vm.HasNoComboItems);

        vm.SelectedComboProduct = products[0];
        vm.ComboItemQuantityText = "2";
        vm.AddComboItem();

        vm.SelectedComboProduct = products[1];
        vm.ComboItemQuantityText = "1";
        vm.AddComboItem();

        // Adding Arroz again merges quantity (2 + 1 = 3)
        vm.SelectedComboProduct = products[0];
        vm.ComboItemQuantityText = "1";
        vm.AddComboItem();

        Assert.Equal(2, vm.ComboItems.Count);
        Assert.Equal(4, vm.ComboTotalUnits);
        Assert.Equal(24000m, vm.ComboRegularTotal);

        vm.ComboName = "Combo Mercado Familiar";
        vm.ApplyComboDiscount("10");

        Assert.True(vm.HasArtifact);
        Assert.Equal("Combo Mercado Familiar", vm.LabelTitle);
        Assert.Contains("3x Arroz 1kg", vm.LabelSubtitle);
        Assert.Contains("1x Aceite 1L", vm.LabelSubtitle);
        Assert.StartsWith("CMB-", vm.EncodedValue);
        Assert.Contains("Ahorro", vm.ComboSavingsText);

        // Switching to EAN-13 derives a valid GS1 internal prefix-21 13-digit code
        vm.SelectEan13();
        Assert.True(vm.HasArtifact);
        Assert.StartsWith("21", vm.EncodedValue);
        Assert.Equal(13, vm.EncodedValue.Length);
        Assert.True(BarcodeValueHelper.TryNormalizeEan13(vm.EncodedValue, out var normalized, out _));
        Assert.Equal(vm.EncodedValue, normalized);
    }

    [Fact]
    public void ManualStoreCreditFormViewModel_ValidatesAndCreatesAccountViaStoreCreditsWindowFlow()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Admin", "Admin123!");
        var creditService = provider.GetRequiredService<IStoreCreditService>();

        var dialog = new ManualCreditDialogStub(form =>
        {
            // First try invalid save -> must trigger ValidationFailed and keep modal open
            var validationTriggered = false;
            form.ValidationFailed += () => validationTriggered = true;
            form.Save();
            Assert.True(validationTriggered);
            Assert.NotEmpty(form.CustomerNameError);
            Assert.NotEmpty(form.CustomerDocumentError);
            Assert.NotEmpty(form.AmountError);

            // Below COP minimum ($300,000)
            form.CustomerName = "Laura Gómez";
            form.SelectedDocumentType = CustomerDocumentType.Cc;
            form.CustomerDocument = "1020304050";
            form.AmountText = "100.000";
            form.Save();
            Assert.Contains("300.000", form.AmountError);

            // Valid COP manual credit
            bool? closedWith = null;
            form.RequestClose += result => closedWith = result;
            form.AmountText = "450.000";
            form.ProductSummary = "Mercado mensual";
            form.SelectedFrequency = InstallmentFrequency.Biweekly;
            form.SelectedInstallmentCount = 3;
            form.Notes = "Acuerdo quincenal";
            form.Save();

            Assert.True(closedWith);
            Assert.NotNull(form.CreatedAccount);
            return true;
        });

        var settings = provider.GetRequiredService<ISettingsService>();
        settings.UpdateSettings("Bodega", "USD", 10);
        // Set COP directly for minimum-amount check
        var creditsVm = new StoreCreditsViewModel(creditService, dialog, settings, auth);
        creditsVm.CurrencyCode = "COP";

        var creditsChangedCount = 0;
        creditsVm.CreditsChanged += () => creditsChangedCount++;

        creditsVm.OpenManualCreditWindow();

        Assert.Equal(1, creditsChangedCount);
        Assert.NotNull(creditsVm.SelectedAccount);
        Assert.Equal("Laura Gómez", creditsVm.SelectedAccount!.CustomerName);
        Assert.Equal(450000m, creditsVm.SelectedAccount.OriginalAmount);
        Assert.Contains("Laura Gómez", creditsVm.StatusMessage);
        Assert.False(creditsVm.IsErrorMessage);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class FakeDialogService : IDialogService
    {
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }

    private sealed class ManualCreditDialogStub(Func<ManualStoreCreditFormViewModel, bool> handler) : IDialogService
    {
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
        public bool ShowManualStoreCreditForm(ManualStoreCreditFormViewModel viewModel) => handler(viewModel);
    }
}
