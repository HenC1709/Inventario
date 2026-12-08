using System.Diagnostics;
using System.IO;
using System.IO.Packaging;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Verification tests for the refactored Audit module UI, semantic theme tokens,
/// structured detail drawer projections, tabs, search/date filters, and runtime WPF binding hygiene.
/// </summary>
public class AuditViewRefactorTests : IDisposable
{
    private readonly string _tempDirectory;

    public AuditViewRefactorTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAuditRefactorTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void AuditSemanticTokens_LoadAndSwitchBetweenLightAndDarkThemes()
    {
        Exception? staException = null;

        var thread = new Thread(() =>
        {
            try
            {
                if (!UriParser.IsKnownScheme("pack"))
                    _ = PackUriHelper.UriSchemePack;

                System.Windows.Application.ResourceAssembly ??= typeof(App).Assembly;

                var colors = new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Colors.xaml", UriKind.Absolute)
                };

                // Light defaults loaded from Colors.xaml
                Assert.Equal(Color.FromRgb(0x9A, 0x34, 0x12), Assert.IsType<SolidColorBrush>(colors["AuditTextBrush"]).Color);
                Assert.Equal(Color.FromRgb(0x0E, 0x66, 0x48), Assert.IsType<SolidColorBrush>(colors["AuditSaleTextBrush"]).Color);

                // Dark theme palette switch via ThemeService
                ThemeService.ApplyPalette(colors, isDark: true);
                Assert.Equal(Color.FromRgb(0xF4, 0xA3, 0x5E), Assert.IsType<SolidColorBrush>(colors["AuditAccentBrush"]).Color);
                Assert.Equal(Color.FromRgb(0x70, 0xCF, 0xAA), Assert.IsType<SolidColorBrush>(colors["AuditSaleTextBrush"]).Color);
                Assert.Equal(Color.FromRgb(0x8B, 0xB9, 0xFA), Assert.IsType<SolidColorBrush>(colors["AuditInventoryTextBrush"]).Color);
                Assert.Equal(Color.FromRgb(0xC4, 0xA4, 0xEF), Assert.IsType<SolidColorBrush>(colors["AuditCreditTextBrush"]).Color);
                Assert.Equal(Color.FromRgb(0x67, 0xCB, 0xD4), Assert.IsType<SolidColorBrush>(colors["AuditDispatchTextBrush"]).Color);
                Assert.Equal(Color.FromRgb(0xF0, 0xBA, 0x74), Assert.IsType<SolidColorBrush>(colors["AuditReversalTextBrush"]).Color);
                Assert.Equal(Color.FromRgb(0xF1, 0x8E, 0x95), Assert.IsType<SolidColorBrush>(colors["AuditCancelTextBrush"]).Color);
                Assert.Equal(Color.FromRgb(0x12, 0x3C, 0x32), Assert.IsType<SolidColorBrush>(colors["AuditSaleRowBgBrush"]).Color);
                Assert.Equal(Color.FromRgb(0x2F, 0x21, 0x57), Assert.IsType<SolidColorBrush>(colors["AuditCreditRowBgBrush"]).Color);
                Assert.Equal(Color.FromRgb(0x4A, 0x1D, 0x2C), Assert.IsType<SolidColorBrush>(colors["AuditCancelRowBgBrush"]).Color);

                // Switch back to Light mode cleanly
                ThemeService.ApplyPalette(colors, isDark: false);
                Assert.Equal(Color.FromRgb(0xB4, 0x4B, 0x12), Assert.IsType<SolidColorBrush>(colors["AuditAccentBrush"]).Color);
                Assert.Equal(Color.FromRgb(0xD5, 0xF5, 0xE7), Assert.IsType<SolidColorBrush>(colors["AuditSaleRowBgBrush"]).Color);
            }
            catch (Exception ex)
            {
                staException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (staException != null)
            throw staException;
    }

    [Fact]
    public void AuditViewModel_SupportsTabsSearchPresetsFilterChipsCriticalOpsAndStructuredDrawer()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var storeCredits = provider.GetRequiredService<IStoreCreditService>();

        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        var seller = users.CreateUser("camila", "Camila", "emp123", UserRole.Seller);
        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 15);

        // Seller records a sale with customer & reference plus a manual stock adjustment
        auth.Logout();
        auth.Login("camila", "emp123");
        inventory.RegisterMovement(new StockMovementRequest(
            ProductId: product.ProductId,
            MovementType: MovementType.Exit,
            Quantity: 2,
            Notes: "Venta mostrador",
            PaymentMethod: PaymentMethodType.Transfer,
            PaymentReference: "TRF-9901",
            CustomerName: "Distribuidora Sol"));
        inventory.AdjustStockQuick(product.ProductId, -1, "Merma empaque");

        // Admin creates a manual credit and settles it to generate structured StoreCreditAuditEntry transitions
        auth.Logout();
        auth.Login("admin", "clave123");
        var credit = storeCredits.CreateManualCredit(new CreateStoreCreditRequest(
            CustomerName: "Laura Gómez",
            OriginalAmount: 100m,
            CustomerDocument: "CC 1020304050",
            DueDate: DateTime.Today.AddDays(15),
            Notes: "Crédito de prueba"));
        storeCredits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            credit.Id,
            100m,
            PaymentMethodType.Cash,
            "REC-100",
            "Liquidación total"));

        var dialogStub = new AuditDialogStub();
        var vm = new AuditViewModel(
            provider.GetRequiredService<IEmployeeAuditService>(),
            users,
            provider.GetRequiredService<IInventoryExportService>(),
            dialogStub,
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<IExcelExportService>(),
            provider.GetRequiredService<IPdfExportService>(),
            storeCredits,
            provider.GetRequiredService<IPrinterService>());

        vm.LoadData();

        // Default tab is Activity Log
        Assert.Equal(AuditTab.ActivityLog, vm.ActiveTab);
        Assert.True(vm.IsActivityLogTab);
        Assert.True(vm.AuditEvents.Count >= 3);

        // Critical operations isolate the manual adjustment and credit settlement
        Assert.True(vm.CriticalEvents.Count >= 2);
        Assert.Contains(vm.CriticalEvents, e => e.CriticalReasonLabel == "Ajuste manual");
        Assert.Contains(vm.CriticalEvents, e => e.CriticalReasonLabel == "Liquidación");

        // Structured detail drawer exposes exact before/after balance, role, and status from StoreCreditAuditEntry
        var settlementEvent = vm.CriticalEvents.First(e => e.CriticalReasonLabel == "Liquidación");
        vm.SelectedAuditEvent = settlementEvent;
        Assert.True(vm.IsDetailDrawerOpen);
        Assert.Equal("Administrador", vm.SelectedEventActorRoleDisplay);
        Assert.True(vm.SelectedEventHasBalanceComparison);
        Assert.True(vm.SelectedEventHasStatusComparison);
        Assert.Equal("Activo", settlementEvent.PreviousStatus);
        Assert.Equal("Liquidado", settlementEvent.NewStatus);
        Assert.Equal(100m, settlementEvent.PreviousBalance);
        Assert.Equal(0m, settlementEvent.NewBalance);
        Assert.True(vm.CanPrintSelectedReceipt);

        // Stock modification exposes structured diff table and honest "No disponible" for monetary fields
        var adjustmentEvent = vm.CriticalEvents.First(e => e.CriticalReasonLabel == "Ajuste manual");
        vm.SelectedAuditEvent = adjustmentEvent;
        Assert.True(vm.SelectedEventHasStockComparison);
        Assert.True(vm.SelectedEventHasDiffTable);
        Assert.Single(vm.SelectedEventDiffRows);
        Assert.Equal("Stock", vm.SelectedEventDiffRows[0].FieldName);
        Assert.Equal("No disponible", vm.SelectedEventAmountFormatted);
        Assert.Equal("No disponible", vm.SelectedEventPaymentMethodDisplay);

        // Search filters by customer, SKU, reference, credit ID, and employee GUID
        vm.SearchQuery = "TRF-9901";
        Assert.Single(vm.AuditEvents);
        Assert.True(vm.HasActiveFilters);
        Assert.Contains(vm.ActiveFilterChips, c => c.Key == "Search");

        var searchChip = vm.ActiveFilterChips.Single(c => c.Key == "Search");
        vm.RemoveFilterChipCommand.Execute(searchChip);
        Assert.Equal(string.Empty, vm.SearchQuery);
        Assert.True(vm.AuditEvents.Count >= 3);

        // Search by credit ID (#CR-...)
        vm.SearchQuery = $"#CR-{credit.Id:0000}";
        Assert.Single(vm.AuditEvents);
        Assert.Equal("Cartera", vm.AuditEvents[0].Category);
        vm.ClearSearchCommand.Execute(null);

        // Quick date presets and toggle off
        vm.ApplyDatePresetCommand.Execute("Today");
        Assert.Equal(AuditDatePreset.Today, vm.SelectedDatePreset);
        Assert.Equal(DateTime.Today, vm.FromDate);
        Assert.Equal(DateTime.Today, vm.ToDate);
        Assert.Contains(vm.ActiveFilterChips, c => c.Key == "DateRange");

        vm.ApplyDatePresetCommand.Execute("Today");
        Assert.Equal(AuditDatePreset.All, vm.SelectedDatePreset);
        Assert.Null(vm.FromDate);
        Assert.Null(vm.ToDate);

        // Inspect employee switches tab to ActivityLog and filters to that employee
        vm.SelectByEmployeeTabCommand.Execute(null);
        Assert.True(vm.IsByEmployeeTab);
        var sellerSummary = vm.EmployeeSummaries.Single(s => s.UserGuid == seller.UserGuid);
        vm.InspectEmployeeActivityCommand.Execute(sellerSummary);
        Assert.True(vm.IsActivityLogTab);
        Assert.All(vm.AuditEvents, e => Assert.Equal(seller.UserGuid, e.ActorGuid));

        // JSON export preserves schema v1 without leaking presentation-only JsonIgnore fields
        Directory.CreateDirectory(_tempDirectory);
        var jsonPath = Path.Combine(_tempDirectory, "audit_refactor_check.json");
        dialogStub.NextSavePath = jsonPath;
        vm.ExportAuditPackageJsonCommand.Execute(null);
        Assert.True(File.Exists(jsonPath));

        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        var firstEvent = doc.RootElement.GetProperty("events")[0];
        Assert.False(firstEvent.TryGetProperty("semanticTone", out _));
        Assert.False(firstEvent.TryGetProperty("isCriticalOperation", out _));
    }

    [Fact]
    public void AuditView_RendersAcrossResolutionsAndThemes_WithZeroBindingErrors()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 10);
        inventory.RegisterExit(product.ProductId, 1, "Venta verificación UI");
        inventory.AdjustStockQuick(product.ProductId, -1, "Ajuste verificación UI");

        var vm = new AuditViewModel(
            provider.GetRequiredService<IEmployeeAuditService>(),
            users,
            provider.GetRequiredService<IInventoryExportService>(),
            new AuditDialogStub(),
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<IExcelExportService>(),
            provider.GetRequiredService<IPdfExportService>(),
            provider.GetRequiredService<IStoreCreditService>(),
            provider.GetRequiredService<IPrinterService>());
        vm.LoadData();

        Exception? staException = null;
        var bindingErrors = new List<string>();

        var thread = new Thread(() =>
        {
            var listener = new CapturingTraceListener(bindingErrors);
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

            try
            {
                if (!UriParser.IsKnownScheme("pack"))
                    _ = PackUriHelper.UriSchemePack;

                System.Windows.Application.ResourceAssembly ??= typeof(App).Assembly;

                var appResources = new ResourceDictionary();
                appResources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Colors.xaml", UriKind.Absolute)
                });
                appResources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Controls.xaml", UriKind.Absolute)
                });

                var view = new AuditView(appResources)
                {
                    DataContext = vm
                };

                // Exercise target resolutions and DPI logical sizes: 1366x768, 1920x1080, 2560x1440, 125% & 150%
                var testViewports = new[]
                {
                    new Size(1078, 660),  // 1366x768 content area
                    new Size(1632, 960),  // 1920x1080 content area
                    new Size(2272, 1320), // 2560x1440 content area
                    new Size(804, 520),   // 1366x768 @ 125% scaling
                    new Size(622, 430)    // 1366x768 @ 150% scaling
                };

                foreach (var isDark in new[] { false, true })
                {
                    ThemeService.ApplyPalette(appResources, isDark);
                    foreach (var tab in new[] { AuditTab.ActivityLog, AuditTab.ByEmployee, AuditTab.CriticalOperations })
                    {
                        vm.ActiveTab = tab;
                        vm.SelectedAuditEvent = vm.AuditEvents.FirstOrDefault();

                        foreach (var viewport in testViewports)
                        {
                            view.Measure(viewport);
                            view.Arrange(new Rect(viewport));
                            view.UpdateLayout();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                staException = ex;
            }
            finally
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (staException != null)
            throw staException;

        Assert.Empty(bindingErrors);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class CapturingTraceListener(List<string> errors) : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
                errors.Add(message);
        }
    }

    private sealed class AuditDialogStub : IDialogService
    {
        public string? NextSavePath { get; set; }
        public string? LastCopiedText { get; private set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => NextSavePath;
        public void CopyTextToClipboard(string text) => LastCopiedText = text;
    }
}
