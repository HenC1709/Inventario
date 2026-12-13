using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Verifies complete session reset, pending search debounce cancellation, RBAC isolation across user switches,
/// and SettingsChanged lifecycle management in <see cref="AuditViewModel"/>.
/// </summary>
public class AuditViewModelSessionTests : IDisposable
{
    private readonly string _tempDirectory;

    public AuditViewModelSessionTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasAuditResetTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void ResetSessionState_ClearsAllStateCachesKpisMenusAndEmitsPropertyNotifications()
    {
        using var provider = BuildSeededProviderWithAdminActivity();
        var vm = CreateAuditViewModel(provider);
        vm.LoadData();

        Assert.NotEmpty(vm.EmployeeSummaries);
        Assert.NotEmpty(vm.AuditEvents);
        Assert.True(vm.AuditedUsersCount > 0);
        Assert.True(vm.TotalSalesCount > 0);
        Assert.True(vm.TotalSalesAmount > 0m);
        Assert.True(vm.TotalEventsCount > 0);

        // Mutate every surface: tab, filters, chips, drawer selection, and export menu.
        vm.ActiveTab = AuditTab.CriticalOperations;
        vm.ApplyDatePresetCommand.Execute(nameof(AuditDatePreset.Today));
        vm.SelectedCategoryFilter = vm.CategoryFilters.First(c => c.Value == "Inventario");
        vm.SearchQuery = "Ajuste";
        vm.SelectedAuditEvent = vm.AuditEvents.FirstOrDefault();
        vm.IsExportMenuOpen = true;

        Assert.True(vm.HasActiveFilters);
        Assert.True(vm.IsCriticalOperationsTab);
        Assert.True(vm.IsDetailDrawerOpen);
        Assert.True(vm.IsExportMenuOpen);

        var notified = new HashSet<string>(StringComparer.Ordinal);
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!string.IsNullOrEmpty(args.PropertyName))
                notified.Add(args.PropertyName);
        };
        vm.PropertyChanged += handler;

        vm.ResetSessionState();
        vm.PropertyChanged -= handler;

        // Visible collections and selections cleared.
        Assert.Empty(vm.EmployeeSummaries);
        Assert.Empty(vm.AuditEvents);
        Assert.Empty(vm.CriticalEvents);
        Assert.Empty(vm.ActiveFilterChips);
        Assert.Empty(vm.SelectedEventDiffRows);
        Assert.Empty(vm.EmployeeFilters);
        Assert.Null(vm.SelectedEmployeeFilter);
        Assert.Null(vm.SelectedEmployeeSummary);
        Assert.Null(vm.SelectedAuditEvent);

        // KPIs, summaries, tabs, menus, and filter state reset.
        Assert.Equal(AuditTab.ActivityLog, vm.ActiveTab);
        Assert.True(vm.IsActivityLogTab);
        Assert.False(vm.IsCriticalOperationsTab);
        Assert.False(vm.IsExportMenuOpen);
        Assert.False(vm.IsLoading);
        Assert.False(vm.IsDetailDrawerOpen);
        Assert.False(vm.CanPrintSelectedReceipt);
        Assert.False(vm.HasActiveFilters);
        Assert.False(vm.HasCriticalEvents);
        Assert.True(vm.HasNoAuditEvents);
        Assert.True(vm.HasNoEmployeeSummaries);
        Assert.True(vm.HasNoCriticalEvents);
        Assert.Equal(AuditDatePreset.All, vm.SelectedDatePreset);
        Assert.Null(vm.FromDate);
        Assert.Null(vm.ToDate);
        Assert.Equal(string.Empty, vm.SearchQuery);
        Assert.Equal(vm.CategoryFilters[0], vm.SelectedCategoryFilter);
        Assert.Equal(0, vm.AuditedUsersCount);
        Assert.Equal(0, vm.TotalSalesCount);
        Assert.Equal(0m, vm.TotalSalesAmount);
        Assert.Equal(0, vm.TotalAdjustmentsCount);
        Assert.Equal(0, vm.TotalEventsCount);
        Assert.Equal(0, vm.CriticalEventsCount);
        Assert.Equal(string.Empty, vm.SummaryLineText);
        Assert.Equal(string.Empty, vm.CriticalSummaryLineText);
        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.False(vm.IsErrorMessage);

        // Key UI synchronization notifications emitted.
        Assert.Contains(nameof(AuditViewModel.HasNoAuditEvents), notified);
        Assert.Contains(nameof(AuditViewModel.HasNoEmployeeSummaries), notified);
        Assert.Contains(nameof(AuditViewModel.HasNoCriticalEvents), notified);
        Assert.Contains(nameof(AuditViewModel.HasCriticalEvents), notified);
        Assert.Contains(nameof(AuditViewModel.HasActiveFilters), notified);
        Assert.Contains(nameof(AuditViewModel.ActiveTab), notified);
        Assert.Contains(nameof(AuditViewModel.IsActivityLogTab), notified);
        Assert.Contains(nameof(AuditViewModel.IsExportMenuOpen), notified);
        Assert.Contains(nameof(AuditViewModel.AuditedUsersCount), notified);
        Assert.Contains(nameof(AuditViewModel.TotalSalesCount), notified);
        Assert.Contains(nameof(AuditViewModel.TotalSalesAmount), notified);
        Assert.Contains(nameof(AuditViewModel.FormattedTotalSalesAmount), notified);
        Assert.Contains(nameof(AuditViewModel.TotalEventsCount), notified);
        Assert.Contains(nameof(AuditViewModel.CriticalEventsCount), notified);
        Assert.Contains(nameof(AuditViewModel.IsDetailDrawerOpen), notified);
        Assert.Contains(nameof(AuditViewModel.CanPrintSelectedReceipt), notified);
        Assert.Contains(nameof(AuditViewModel.SelectedEventHasDiffTable), notified);

        // Private caches (_allScopeSummaries / _allScopeEvents) must be empty so searching after logout leaks nothing.
        vm.SearchQuery = "a";
        Assert.Empty(vm.AuditEvents);
        Assert.Empty(vm.EmployeeSummaries);
        Assert.Equal(0, vm.AuditedUsersCount);
        Assert.Equal(0, vm.TotalSalesCount);
        Assert.Equal(0m, vm.TotalSalesAmount);
    }

    [Fact]
    public void ResetSessionState_StopsPendingSearchDebounceTimer_AndPreventsPostLogoutRepopulation()
    {
        using var provider = BuildSeededProviderWithAdminActivity();
        var vm = CreateAuditViewModel(provider);
        vm.LoadData();
        Assert.NotEmpty(vm.AuditEvents);

        Exception? staException = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            try
            {
                vm.SearchDispatcherOverride = dispatcher;

                // Typing schedules the 220 ms DispatcherTimer without executing immediately.
                vm.SearchQuery = "Venta";

                // Logout / session reset occurs before the debounce timer fires.
                vm.ResetSessionState();

                // Pump the WPF dispatcher past the 220 ms interval to ensure no pending tick repopulates state.
                var frame = new DispatcherFrame();
                var sentinel = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(350)
                };
                sentinel.Tick += (_, _) =>
                {
                    sentinel.Stop();
                    frame.Continue = false;
                };
                sentinel.Start();
                Dispatcher.PushFrame(frame);

                Assert.Empty(vm.AuditEvents);
                Assert.Empty(vm.EmployeeSummaries);
                Assert.Empty(vm.CriticalEvents);
                Assert.Empty(vm.ActiveFilterChips);
                Assert.Equal(0, vm.AuditedUsersCount);
                Assert.Equal(0, vm.TotalSalesCount);
                Assert.Equal(0m, vm.TotalSalesAmount);
                Assert.Equal(0, vm.TotalEventsCount);
                Assert.Equal(string.Empty, vm.SummaryLineText);
                Assert.Equal(string.Empty, vm.CriticalSummaryLineText);
                Assert.True(vm.HasNoAuditEvents);
            }
            catch (Exception ex)
            {
                staException = ex;
            }
            finally
            {
                dispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (staException != null)
            throw new InvalidOperationException("STA debounce test failed.", staException);
    }

    [Fact]
    public void UserSwitch_AdminToSellerAndBack_IsolatesSessionsAndEnforcesRbac()
    {
        using var provider = BuildSeededProviderWithAdminActivity();
        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        users.CreateUser("vendedor1", "Vendedor Uno", "clave123", UserRole.Seller);

        var vm = CreateAuditViewModel(provider);

        // Session 1: Administrator loads full audit data.
        vm.LoadData();
        var adminEventCount = vm.AuditEvents.Count;
        Assert.True(adminEventCount > 0);
        vm.ActiveTab = AuditTab.ByEmployee;
        vm.SelectedAuditEvent = vm.AuditEvents[0];

        // Logout admin -> reset session state.
        auth.Logout();
        vm.ResetSessionState();

        Assert.Empty(vm.AuditEvents);
        Assert.Empty(vm.EmployeeSummaries);
        Assert.Equal(0, vm.TotalEventsCount);
        Assert.Equal(AuditTab.ActivityLog, vm.ActiveTab);
        Assert.Null(vm.SelectedAuditEvent);

        // Session 2: Seller logs in -> attempting to load audit must be rejected by RBAC with zero leaked admin rows.
        auth.Login("vendedor1", "clave123");
        vm.LoadData();

        Assert.True(vm.IsErrorMessage);
        Assert.Empty(vm.AuditEvents);
        Assert.Empty(vm.EmployeeSummaries);
        Assert.Empty(vm.CriticalEvents);
        Assert.Equal(0, vm.AuditedUsersCount);
        Assert.Equal(0, vm.TotalSalesCount);
        Assert.Equal(0m, vm.TotalSalesAmount);
        Assert.Equal(0, vm.TotalEventsCount);

        // Logout seller -> reset -> Session 3: Admin logs back in cleanly.
        auth.Logout();
        vm.ResetSessionState();
        Assert.False(vm.IsErrorMessage);
        Assert.Equal(string.Empty, vm.StatusMessage);

        auth.Login("admin", "admin1234");
        vm.LoadData();

        Assert.False(vm.IsErrorMessage);
        Assert.Equal(adminEventCount, vm.AuditEvents.Count);
        Assert.NotEmpty(vm.EmployeeSummaries);
    }

    [Fact]
    public async Task SettingsChanged_DoesNotRepopulateAfterReset_AndDisposeUnsubscribes()
    {
        using var provider = BuildSeededProviderWithAdminActivity();
        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();

        var vm = CreateAuditViewModel(provider);
        vm.LoadData();
        Assert.NotEmpty(vm.AuditEvents);

        // Reset session (simulating logout). Changing currency while cleared must NOT repopulate audit data.
        vm.ResetSessionState();
        await settings.UpdateSettingsAsync("Bodega Prueba", "EUR", 10);

        Assert.Equal("EUR", vm.CurrencyCode);
        Assert.Empty(vm.AuditEvents);
        Assert.Empty(vm.EmployeeSummaries);
        Assert.Equal(0, vm.TotalEventsCount);

        // After Dispose, SettingsChanged handler is detached and no longer mutates the disposed ViewModel.
        vm.Dispose();
        await settings.UpdateSettingsAsync("Bodega Prueba", "USD", 10);
        Assert.Equal("EUR", vm.CurrencyCode);

        // Calling Dispose again is idempotent.
        vm.Dispose();
        Assert.NotNull(auth.CurrentUser);
    }

    private ServiceProvider BuildSeededProviderWithAdminActivity()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Administrador", "admin1234");

        var inventory = provider.GetRequiredService<IInventoryService>();
        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 10);
        inventory.RegisterExit(product.ProductId, 2, "Venta sesion 1");
        inventory.AdjustStockQuick(product.ProductId, -1, "Ajuste sesion 1");
        return provider;
    }

    private static AuditViewModel CreateAuditViewModel(ServiceProvider provider) =>
        new(
            provider.GetRequiredService<IEmployeeAuditService>(),
            provider.GetRequiredService<IUserService>(),
            provider.GetRequiredService<IInventoryExportService>(),
            new StubDialogService(),
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<IExcelExportService>(),
            provider.GetRequiredService<IPdfExportService>(),
            provider.GetRequiredService<IStoreCreditService>(),
            provider.GetRequiredService<IPrinterService>());

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class StubDialogService : IDialogService
    {
        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
    }
}
