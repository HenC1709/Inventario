using System.ComponentModel;
using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests for <see cref="ReportsViewModel"/> covering session reset, invalid date-range blocking,
/// unified RBAC error handling, combo and Cartera filters, live currency sync, and low-rotation export coherence.
/// </summary>
public class ReportsViewModelValidationTests : IDisposable
{
    private readonly string _tempDirectory;

    public ReportsViewModelValidationTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasReportsFixTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void ResetSessionState_ClearsAllFlagsFiltersSummariesCollectionsAndEmitsNotifications()
    {
        using var provider = BuildAuthenticatedProvider();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 10);
        inventory.AdjustStockQuick(product.ProductId, -1, "Ajuste prueba");
        inventory.RegisterExit(product.ProductId, 1, "Venta prueba");

        var dialog = new CapturingDialogService();
        var vm = CreateReportsViewModel(provider, dialog);
        vm.LoadData();

        vm.GenerateLowRotationReportCommand.Execute(null);
        vm.GenerateModificationsReportCommand.Execute(null);
        vm.GenerateEmployeeAuditReportCommand.Execute(null);

        vm.EmployeeAuditFromDate = DateTime.Today.AddDays(-7);
        vm.EmployeeAuditToDate = DateTime.Today;
        vm.SelectedModificationActionFilter = vm.ModificationActionFilters.First(f => f.Value == "Reducción rápida");
        vm.SelectedEmployeeAuditCategoryFilter = vm.EmployeeAuditCategoryFilters.First(f => f.Value == "Venta");
        vm.SelectedEmployeeAuditSummary = vm.EmployeeAuditSummaries.FirstOrDefault();

        Assert.True(vm.HasGeneratedAudit);
        Assert.True(vm.HasGeneratedModificationsReport);
        Assert.True(vm.HasGeneratedEmployeeAudit);
        Assert.True(vm.ShowEmployeeAuditPreview);
        Assert.NotEmpty(vm.EmployeeAuditEvents);

        var notified = new HashSet<string>(StringComparer.Ordinal);
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!string.IsNullOrEmpty(args.PropertyName))
                notified.Add(args.PropertyName);
        };
        vm.PropertyChanged += handler;

        vm.ResetSessionState();
        vm.PropertyChanged -= handler;

        Assert.False(vm.HasGeneratedAudit);
        Assert.False(vm.HasGeneratedModificationsReport);
        Assert.False(vm.HasGeneratedEmployeeAudit);
        Assert.False(vm.IsShowingModificationsReport);
        Assert.False(vm.IsShowingEmployeeAudit);
        Assert.False(vm.ShowLowRotationPreview);
        Assert.False(vm.ShowModificationsPreview);
        Assert.False(vm.ShowEmployeeAuditPreview);

        Assert.Equal(string.Empty, vm.AuditSummaryText);
        Assert.Equal(string.Empty, vm.ModificationsSummaryText);
        Assert.Equal(string.Empty, vm.EmployeeAuditSummaryText);
        Assert.Null(vm.EmployeeAuditFromDate);
        Assert.Null(vm.EmployeeAuditToDate);
        Assert.Equal(vm.ModificationActionFilters[0], vm.SelectedModificationActionFilter);
        Assert.Null(vm.SelectedModificationEmployeeFilter);
        Assert.Null(vm.SelectedEmployeeAuditFilter);
        Assert.Equal(vm.EmployeeAuditCategoryFilters[0], vm.SelectedEmployeeAuditCategoryFilter);
        Assert.Null(vm.SelectedEmployeeAuditSummary);

        Assert.Empty(vm.LowRotationItems);
        Assert.Empty(vm.ModificationItems);
        Assert.Empty(vm.EmployeeAuditSummaries);
        Assert.Empty(vm.EmployeeAuditEvents);
        Assert.Empty(vm.EmployeeAuditFilters);
        Assert.True(vm.HasNoLowRotationItems);
        Assert.True(vm.HasNoModificationItems);
        Assert.True(vm.HasNoEmployeeAuditEvents);

        Assert.Contains(nameof(ReportsViewModel.HasNoLowRotationItems), notified);
        Assert.Contains(nameof(ReportsViewModel.HasNoModificationItems), notified);
        Assert.Contains(nameof(ReportsViewModel.HasNoEmployeeAuditEvents), notified);
        Assert.Contains(nameof(ReportsViewModel.ShowEmployeeAuditPreview), notified);
    }

    [Fact]
    public void InvalidDateRange_BlocksAllEmployeeAuditExportsAndPreviewWithoutOpeningSaveDialog()
    {
        using var provider = BuildAuthenticatedProvider();
        var dialog = new CapturingDialogService
        {
            SaveFilePathResult = Path.Combine(_tempDirectory, "no_debe_crearse.tmp")
        };
        var vm = CreateReportsViewModel(provider, dialog);
        vm.LoadData();

        vm.EmployeeAuditFromDate = new DateTime(2026, 6, 15);
        vm.EmployeeAuditToDate = new DateTime(2026, 6, 1);

        var commands = new Action[]
        {
            () => vm.GenerateEmployeeAuditReportCommand.Execute(null),
            () => vm.ExportEmployeeAuditCsvCommand.Execute(null),
            () => vm.ExportEmployeeAuditExcelCommand.Execute(null),
            () => vm.ExportEmployeeAuditPdfCommand.Execute(null),
            () => vm.ExportAuditPackageJsonCommand.Execute(null)
        };

        foreach (var run in commands)
        {
            run();
            Assert.True(vm.IsErrorMessage);
            Assert.Contains("Desde", vm.StatusMessage);
            Assert.Equal(0, dialog.SaveDialogCallCount);
            Assert.False(File.Exists(dialog.SaveFilePathResult!));
        }

        Assert.False(vm.HasGeneratedEmployeeAudit);
    }

    [Fact]
    public void RbacEnforcement_HandlesUnauthorizedCommandsWithoutThrowingOrOpeningDialog()
    {
        using var provider = BuildAuthenticatedProvider();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        users.CreateUser("vendedor1", "Vendedor Uno", "clave123", UserRole.Seller);

        auth.Logout();
        auth.Login("vendedor1", "clave123");

        var dialog = new CapturingDialogService
        {
            SaveFilePathResult = Path.Combine(_tempDirectory, "bloqueado.tmp")
        };
        var vm = CreateReportsViewModel(provider, dialog);

        var restrictedCommands = new Action[]
        {
            () => vm.GenerateLowRotationReportCommand.Execute(null),
            () => vm.GenerateModificationsReportCommand.Execute(null),
            () => vm.GenerateEmployeeAuditReportCommand.Execute(null),
            () => vm.ExportValuationCsvCommand.Execute(null),
            () => vm.ExportValuationPdfCommand.Execute(null),
            () => vm.ExportValuationExcelCommand.Execute(null),
            () => vm.ExportLowRotationCsvCommand.Execute(null),
            () => vm.ExportLowRotationPdfCommand.Execute(null),
            () => vm.ExportLowRotationExcelCommand.Execute(null),
            () => vm.ExportModificationsCsvCommand.Execute(null),
            () => vm.ExportModificationsExcelCommand.Execute(null),
            () => vm.ExportModificationsPdfCommand.Execute(null),
            () => vm.ExportEmployeeAuditCsvCommand.Execute(null),
            () => vm.ExportEmployeeAuditExcelCommand.Execute(null),
            () => vm.ExportEmployeeAuditPdfCommand.Execute(null),
            () => vm.ExportAuditPackageJsonCommand.Execute(null)
        };

        foreach (var run in restrictedCommands)
        {
            run();
            Assert.True(vm.IsErrorMessage);
            Assert.False(string.IsNullOrWhiteSpace(vm.StatusMessage));
            Assert.Equal(0, dialog.SaveDialogCallCount);
        }

        Assert.Empty(vm.LowRotationItems);
        Assert.Empty(vm.ModificationItems);
        Assert.Empty(vm.EmployeeAuditEvents);
        Assert.False(vm.HasGeneratedAudit);
        Assert.False(vm.HasGeneratedModificationsReport);
        Assert.False(vm.HasGeneratedEmployeeAudit);
    }

    [Fact]
    public void Filters_IncludeComboActionsAndCarteraCategory_MatchingRealPersistedRecords()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var storeCredit = provider.GetRequiredService<IStoreCreditService>();

        var rice = catalog.CreateProduct("Arroz Combo Rep", "REP-ARR", "Alimentos", null, 2m, 4m);
        var water = catalog.CreateProduct("Agua Combo Rep", "REP-AGU", "Bebidas", null, 1m, 2m);
        var pepsi = catalog.CreateProduct("Pepsi Combo Rep", "REP-PEP", "Bebidas", null, 1.5m, 3m);
        inventory.RegisterInitialStock(rice.Id, 10);
        inventory.RegisterInitialStock(water.Id, 5);
        inventory.RegisterInitialStock(pepsi.Id, 5);

        // 1. Armado de combo
        var combo = inventory.AssembleMarketCombo(new AssembleMarketComboRequest(
            "Combo Reporte",
            "CMB-REP-01",
            "Combos",
            8m,
            2,
            [new MarketComboComponentRequest(rice.Id, 1), new MarketComboComponentRequest(water.Id, 1)]));

        // 2. Edición de combo
        inventory.UpdateMarketCombo(new UpdateMarketComboRequest(
            combo.ComboProductId,
            "Combo Reporte Editado",
            "CMB-REP-01",
            "Combos",
            9m,
            2,
            [new MarketComboComponentRequest(rice.Id, 1), new MarketComboComponentRequest(pepsi.Id, 1)]));

        // 3. Desarme de combo
        inventory.AdjustStockQuick(combo.ComboProductId, -1, "Desarme prueba");

        // 4. Cartera (abono de crédito propio)
        var creditAccount = storeCredit.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Cliente Cartera",
            OriginalAmount: 100m,
            ProductSummary: "Mercado prueba",
            CustomerDocument: "CC 1020304050"));
        storeCredit.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            StoreCreditAccountId: creditAccount.Id,
            Amount: 40m,
            PaymentMethod: PaymentMethodType.Cash,
            Notes: "Abono prueba reporte"));

        var vm = CreateReportsViewModel(provider, new CapturingDialogService());
        vm.LoadData();
        vm.GenerateModificationsReportCommand.Execute(null);

        foreach (var action in new[] { "Armado de combo", "Edición de combo", "Desarme de combo" })
        {
            var option = Assert.Single(vm.ModificationActionFilters, f => f.Value == action);
            vm.SelectedModificationActionFilter = option;
            Assert.NotEmpty(vm.ModificationItems);
            Assert.All(vm.ModificationItems, item => Assert.Equal(action, item.ActionType));
        }

        vm.GenerateEmployeeAuditReportCommand.Execute(null);
        var carteraOption = Assert.Single(vm.EmployeeAuditCategoryFilters, f => f.Value == "Cartera");
        vm.SelectedEmployeeAuditCategoryFilter = carteraOption;
        Assert.NotEmpty(vm.EmployeeAuditEvents);
        Assert.All(vm.EmployeeAuditEvents, ev => Assert.Equal("Cartera", ev.Category));
    }

    [Fact]
    public async Task CurrencyCode_SyncsOnSettingsChanged_DoesNotRepopulateAfterReset_AndDisposeUnsubscribes()
    {
        using var provider = BuildAuthenticatedProvider();
        var settings = provider.GetRequiredService<ISettingsService>();
        var vm = CreateReportsViewModel(provider, new CapturingDialogService());
        vm.LoadData();
        vm.GenerateEmployeeAuditReportCommand.Execute(null);

        Assert.Equal("USD", vm.CurrencyCode);

        await settings.UpdateSettingsAsync("Bodega Reportes", "EUR", 10);
        Assert.Equal("EUR", vm.CurrencyCode);

        vm.ResetSessionState();
        await settings.UpdateSettingsAsync("Bodega Reportes", "COP", 10);
        Assert.Equal("COP", vm.CurrencyCode);
        Assert.False(vm.HasGeneratedEmployeeAudit);
        Assert.Empty(vm.EmployeeAuditSummaries);

        vm.Dispose();
        await settings.UpdateSettingsAsync("Bodega Reportes", "USD", 10);
        Assert.Equal("COP", vm.CurrencyCode);
    }

    [Fact]
    public void ExportLowRotationCsv_RefreshesPreviewAndExportsCoherentLiveData()
    {
        using var provider = BuildAuthenticatedProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        // Product created with 0 movements appears in 30-day low-rotation audit.
        var stagnant = catalog.CreateProduct("Producto Sin Movimiento", "STAG-001", "Pruebas", null, 3m, 6m);

        var exportPath = Path.Combine(_tempDirectory, "rotacion_coherente.csv");
        var dialog = new CapturingDialogService { SaveFilePathResult = exportPath };
        var vm = CreateReportsViewModel(provider, dialog);
        vm.LoadData();

        vm.GenerateLowRotationReportCommand.Execute(null);
        Assert.Contains(vm.LowRotationItems, item => item.ProductId == stagnant.Id);

        // Register a fresh movement on the product; exporting without re-clicking Generate must stay coherent.
        inventory.RegisterEntry(stagnant.Id, 5, "Compra fresca");

        vm.ExportLowRotationCsvCommand.Execute(null);

        Assert.False(vm.IsErrorMessage);
        Assert.True(File.Exists(exportPath));
        Assert.DoesNotContain(vm.LowRotationItems, item => item.ProductId == stagnant.Id);
        var csv = File.ReadAllText(exportPath);
        Assert.DoesNotContain("STAG-001", csv);
    }

    private ServiceProvider BuildAuthenticatedProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Administrador", "admin1234");
        return provider;
    }

    private static ReportsViewModel CreateReportsViewModel(ServiceProvider provider, IDialogService dialog) =>
        new(
            provider.GetRequiredService<IInventoryService>(),
            provider.GetRequiredService<IInventoryExportService>(),
            dialog,
            provider.GetRequiredService<IPdfExportService>(),
            provider.GetRequiredService<IPrinterService>(),
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<IExcelExportService>(),
            provider.GetRequiredService<IEmployeeAuditService>(),
            provider.GetRequiredService<IUserService>());

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class CapturingDialogService : IDialogService
    {
        public string? SaveFilePathResult { get; set; }
        public int SaveDialogCallCount { get; private set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;

        public string? ShowSaveFileDialog(string defaultFileName, string filter)
        {
            SaveDialogCallCount++;
            return SaveFilePathResult;
        }
    }
}
