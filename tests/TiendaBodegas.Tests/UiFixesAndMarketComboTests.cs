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

    [Fact]
    public void ManualStoreCreditForm_SupportsProductTypeaheadDropdown_MultiItemAppend_AndFreeTextWithoutConflict()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var creditService = provider.GetRequiredService<IStoreCreditService>();
        var catalogService = provider.GetRequiredService<ICatalogService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var auth = provider.GetRequiredService<IAuthService>();

        ManualStoreCreditFormViewModel? capturedForm = null;
        var dialog = new ManualCreditDialogStub(form =>
        {
            capturedForm = form;
            Assert.True(form.HasCatalogProducts);

            // 1. Accent-insensitive substring search opens suggestions and disambiguates colliding Arroz names.
            Assert.Equal("Arroz 1kg", ManualStoreCreditFormViewModel.BuildCompactProductLabel("Arroz Integral Grano Largo 1kg"));
            form.ProductSummary = "arroz";
            Assert.True(form.IsProductDropdownOpen);
            var riceSuggestion = Assert.Single(form.FilteredProductSuggestions, s => s.Name.Contains("Arroz Integral", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Arroz Integral 1kg", riceSuggestion.CompactName);

            // 2. Selecting fills compact label with (x1) and sets initial amount.
            form.SelectProductSuggestion(riceSuggestion);
            Assert.False(form.IsProductDropdownOpen);
            Assert.Equal("Arroz Integral 1kg (x1)", form.ProductSummary);
            Assert.Equal("3,1", form.AmountText);

            // 3. Picking repeated and distinct products via dropdown groups quantities as (x1)/(x2) and sums prices.
            form.ToggleProductDropdown();
            Assert.True(form.IsProductDropdownOpen);
            var oilSuggestion = Assert.Single(form.FilteredProductSuggestions, s => s.Name.Contains("Aceite de Oliva", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Aceite de Oliva", oilSuggestion.CompactName);

            form.SelectProductSuggestion(oilSuggestion);
            Assert.True(form.IsProductDropdownOpen);
            Assert.Equal("Arroz Integral 1kg (x1) + Aceite de Oliva (x1)", form.ProductSummary);
            Assert.Equal("21,6", form.AmountText);

            // Picking the same product again increments its (xN) counter instead of repeating text.
            form.SelectProductSuggestion(oilSuggestion);
            Assert.True(form.IsProductDropdownOpen);
            Assert.Equal("Arroz Integral 1kg (x1) + Aceite de Oliva (x2)", form.ProductSummary);
            Assert.Equal("40,1", form.AmountText);

            // Second toggle closes the browse dropdown.
            form.ToggleProductDropdown();
            Assert.False(form.IsProductDropdownOpen);

            // 4. Typing a partial product after '+' replaces the partial token and increments existing (xN).
            form.ProductSummary = "Arroz Integral 1kg (x1) + Aceite de Oliva (x2) + aceit";
            Assert.True(form.IsProductDropdownOpen);
            var typedOil = Assert.Single(form.FilteredProductSuggestions, s => s.Name.Contains("Aceite de Oliva", StringComparison.OrdinalIgnoreCase));
            form.SelectProductSuggestion(typedOil);
            Assert.False(form.IsProductDropdownOpen);
            Assert.Equal("Arroz Integral 1kg (x1) + Aceite de Oliva (x3)", form.ProductSummary);
            Assert.Equal("58,6", form.AmountText);

            // 5. Completely custom free text closes dropdown and saves without any conflict.
            form.ProductSummary = "Mercado semanal especial";
            Assert.False(form.IsProductDropdownOpen);
            form.AmountText = "45";
            form.CustomerName = "Carlos Vega";
            form.CustomerDocument = "1045678901";
            form.SaveCommand.Execute(null);
            Assert.NotNull(form.CreatedAccount);
            Assert.Equal("Mercado semanal especial", form.CreatedAccount!.ProductSummary);
            Assert.Equal(45m, form.CreatedAccount.OriginalAmount);
            return true;
        });

        var creditsVm = new StoreCreditsViewModel(creditService, dialog, settings, auth, catalogService: catalogService);
        creditsVm.OpenManualCreditWindow();
        Assert.NotNull(capturedForm);
    }

    [Fact]
    public void ManualStoreCredit_DeductsStockAtomically_RecordsExitMovementsInSalidas_AndBlocksInsufficientStock()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<IStoreCreditService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var auth = provider.GetRequiredService<IAuthService>();
        var movementsVm = provider.GetRequiredService<MovementsViewModel>();

        var milk = catalog.CreateProduct("Leche Fresca Especial 1L", "SKU-TEST-MILK", "Alimentos", 1, 2.00m, 4.50m, minStock: 5);
        var bread = catalog.CreateProduct("Pan Artesanal Integral 500g", "SKU-TEST-BREAD", "Alimentos", 1, 1.50m, 3.00m, minStock: 5);
        inventory.RegisterEntry(milk.Id, 2, "Stock inicial prueba");
        inventory.RegisterEntry(bread.Id, 5, "Stock inicial prueba");

        var dialog = new ManualCreditDialogStub(form =>
        {
            // 1. Dropdown exposes available stock and blocks selecting beyond 2 units.
            form.ProductSummary = "Leche Fresca Especial";
            var milkOption = Assert.Single(form.FilteredProductSuggestions, s => s.ProductId == milk.Id);
            Assert.Equal(2, milkOption.AvailableStock);
            Assert.Contains("Stock: 2", milkOption.MetaLabel);

            form.SelectProductSuggestion(milkOption);
            form.SelectProductSuggestion(milkOption);
            Assert.Equal("Leche Fresca 1L (x2)", form.ProductSummary);
            Assert.Equal("9", form.AmountText);

            // 3rd click exceeds available stock (2) and must be blocked without mutating summary or amount.
            form.SelectProductSuggestion(milkOption);
            Assert.True(form.HasGeneralError);
            Assert.Contains("Stock insuficiente", form.GeneralError);
            Assert.Equal("Leche Fresca 1L (x2)", form.ProductSummary);
            Assert.Equal("9", form.AmountText);

            // 2. Manually editing the quantity to 500 when only 2 exist must also be blocked on Save.
            form.CustomerName = "Pedro Rojas";
            form.CustomerDocument = "1023456789";
            form.ProductSummary = "Leche Fresca 1L (x500)";
            form.AmountText = "2250";
            form.SaveCommand.Execute(null);
            Assert.Null(form.CreatedAccount);
            Assert.Contains("Disponible: 2, solicitado: 500", form.GeneralError);
            Assert.Equal(2, inventory.GetTotalStockByProduct(milk.Id));
            Assert.Empty(creditService.GetAccounts());

            // 3. Valid multi-product selection (2 milk + 3 bread) saves credit, deducts stock, and logs Salidas.
            form.ProductSummary = string.Empty;
            form.AmountText = string.Empty;
            form.ProductSummary = "Leche Fresca Especial";
            form.SelectProductSuggestion(Assert.Single(form.FilteredProductSuggestions, s => s.ProductId == milk.Id));
            form.SelectProductSuggestion(milkOption);

            form.ProductSummary += " + Pan Artesanal";
            var breadOption = Assert.Single(form.FilteredProductSuggestions, s => s.ProductId == bread.Id);
            form.SelectProductSuggestion(breadOption);
            form.SelectProductSuggestion(breadOption);
            form.SelectProductSuggestion(breadOption);

            form.SaveCommand.Execute(null);
            Assert.NotNull(form.CreatedAccount);
            Assert.Equal(18m, form.CreatedAccount!.OriginalAmount);
            return true;
        });

        var creditsVm = new StoreCreditsViewModel(
            creditService,
            dialog,
            settings,
            auth,
            catalogService: catalog,
            inventoryService: inventory);

        creditsVm.OpenManualCreditWindow();

        Assert.Equal(0, inventory.GetTotalStockByProduct(milk.Id));
        Assert.Equal(2, inventory.GetTotalStockByProduct(bread.Id));

        // Verify both credit product exits appear under Salidas in MovementsViewModel.
        movementsVm.SelectedMovementTypeFilter = movementsVm.MovementTypeFilters.First(f => f.Type == MovementType.Exit);
        movementsVm.LoadData();

        var createdAccount = Assert.Single(creditService.GetAccounts());
        var milkExit = Assert.Single(movementsVm.Movements, m => m.ProductId == milk.Id && m.MovementType == MovementType.Exit);
        var breadExit = Assert.Single(movementsVm.Movements, m => m.ProductId == bread.Id && m.MovementType == MovementType.Exit);

        Assert.Equal(2, milkExit.Quantity);
        Assert.Equal(PaymentMethodType.StoreCredit, milkExit.PaymentMethod);
        Assert.Contains(createdAccount.FolioCode, milkExit.Notes);
        Assert.Equal("Pedro Rojas", milkExit.CustomerName);

        Assert.Equal(3, breadExit.Quantity);
        Assert.Equal(PaymentMethodType.StoreCredit, breadExit.PaymentMethod);
        Assert.Contains(createdAccount.FolioCode, breadExit.Notes);
    }

    [Fact]
    public void StoreCreditManager_CreateManualCredit_RollsBackAtomicallyOnInsufficientStock_AndAggregatesDuplicateLines()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        using var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var creditService = provider.GetRequiredService<IStoreCreditService>();

        var milk = catalog.CreateProduct("Leche Atomica 1L", "SKU-ATOM-MILK", "Alimentos", 1, 2.00m, 4.00m, minStock: 5);
        var sugar = catalog.CreateProduct("Azucar Atomica 1kg", "SKU-ATOM-SUGAR", "Alimentos", 1, 1.00m, 2.50m, minStock: 5);
        inventory.RegisterEntry(milk.Id, 2, "Stock inicial");
        inventory.RegisterEntry(sugar.Id, 10, "Stock inicial");

        // Item 1 (sugar: 3 of 10) is valid, Item 2 (milk: 500 of 2) fails -> entire transaction rolls back.
        var ex = Assert.Throws<InvalidOperationException>(() =>
            creditService.CreateManualCredit(new CreateStoreCreditRequest(
                CustomerName: "Cliente Rollback",
                OriginalAmount: 2007.50m,
                ProductSummary: "Azucar 1kg (x3) + Leche 1L (x500)",
                CustomerDocument: "1010101010",
                Items: new[]
                {
                    new StoreCreditProductItem(sugar.Id, 3),
                    new StoreCreditProductItem(milk.Id, 500)
                })));

        Assert.Contains("Disponible: 2, solicitado: 500", ex.Message);
        Assert.Equal(10, inventory.GetTotalStockByProduct(sugar.Id));
        Assert.Equal(2, inventory.GetTotalStockByProduct(milk.Id));
        Assert.Empty(creditService.GetAccounts());
        Assert.DoesNotContain(inventory.GetMovementDetails(), m => m.ProductId == sugar.Id && m.MovementType == MovementType.Exit);

        // Duplicate lines for the same product must be summed before checking stock (2 + 1 = 3 > 2).
        var dupEx = Assert.Throws<InvalidOperationException>(() =>
            creditService.CreateManualCredit(new CreateStoreCreditRequest(
                CustomerName: "Cliente Duplicado",
                OriginalAmount: 12m,
                ProductSummary: "Leche 1L (x3)",
                CustomerDocument: "1010101010",
                Items: new[]
                {
                    new StoreCreditProductItem(milk.Id, 2),
                    new StoreCreditProductItem(milk.Id, 1)
                })));

        Assert.Contains("Disponible: 2, solicitado: 3", dupEx.Message);
        Assert.Equal(2, inventory.GetTotalStockByProduct(milk.Id));
        Assert.Empty(creditService.GetAccounts());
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
