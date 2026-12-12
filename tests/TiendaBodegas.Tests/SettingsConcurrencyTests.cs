using System.IO;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Concurrency regression tests for AUD-013 verifying mutual exclusion and cancellation between
/// async currency conversion in settings and backup/restore, theme toggle, or sign-out actions.
/// </summary>
public class SettingsConcurrencyTests : IDisposable
{
    private readonly string _tempDirectory;

    public SettingsConcurrencyTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud013Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public async Task SaveSettingsAsync_WhileAwaitingExchangeRate_BlocksBackupRestoreAndDuplicateSaves()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var settingsRepo = new SqliteSettingsRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var unitOfWork = new SqliteUnitOfWork(context);
        var exchangeRate = new ControlledExchangeRateService();
        var backupService = new FakeBackupService(_tempDirectory);
        var dialogService = new RecordingDialogService();
        var settingsManager = new SettingsManager(
            settingsRepo,
            productRepo,
            exchangeRate,
            unitOfWork,
            backupService: backupService);

        productRepo.Add(new Product("Café 500g", "CAF-01", "Bebidas", null, 5m, 10m, 2));

        var vm = new SettingsViewModel(settingsManager, exchangeRateService: null, backupService, dialogService);
        vm.SelectedCurrencyCode = "COP";

        // Release any preview request so only the explicit save awaits.
        var saveTask = vm.SaveSettingsAsync();
        await exchangeRate.WaitForCallAsync();

        Assert.True(vm.IsBusy);
        Assert.False(vm.IsNotBusy);
        Assert.False(vm.CanUseBackupActions);
        Assert.False(vm.SaveSettingsCommand.CanExecute(null));
        Assert.False(vm.CreateBackupCommand.CanExecute(null));
        Assert.False(vm.RestoreBackupCommand.CanExecute(null));

        // Direct invocations while busy must be ignored.
        vm.CreateBackup();
        vm.RestoreBackup();
        await vm.SaveSettingsAsync();

        Assert.Equal(0, backupService.CreateCalls);
        Assert.Equal(0, backupService.RestoreCalls);
        Assert.Equal(0, dialogService.DialogCalls);

        exchangeRate.CompleteCurrent(4000m);
        await saveTask;

        Assert.False(vm.IsBusy);
        Assert.True(vm.CanUseBackupActions);
        Assert.True(vm.SaveSettingsCommand.CanExecute(null));
        Assert.True(vm.CreateBackupCommand.CanExecute(null));
        Assert.True(vm.RestoreBackupCommand.CanExecute(null));
        Assert.Equal("COP", settingsRepo.Get().CurrencyCode);
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenThemeToggledDuringHttpAwait_PreservesNewTheme()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var settingsRepo = new SqliteSettingsRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var unitOfWork = new SqliteUnitOfWork(context);
        var exchangeRate = new ControlledExchangeRateService();
        var settingsManager = new SettingsManager(settingsRepo, productRepo, exchangeRate, unitOfWork);

        productRepo.Add(new Product("Arroz 1kg", "ARR-01", "Alimentos", null, 2m, 4m, 3));

        var vm = new SettingsViewModel(settingsManager, exchangeRateService: null);
        vm.SelectedCurrencyCode = "COP";

        var saveTask = vm.SaveSettingsAsync();
        await exchangeRate.WaitForCallAsync();

        // Simulate user clicking ToggleTheme in the top bar while currency conversion awaits HTTP.
        settingsManager.UpdateThemeMode(ThemeModes.Dark);
        Assert.Equal(ThemeModes.Dark, settingsRepo.Get().ThemeMode);

        exchangeRate.CompleteCurrent(4000m);
        await saveTask;

        var finalSettings = settingsRepo.Get();
        Assert.Equal("COP", finalSettings.CurrencyCode);
        Assert.Equal(ThemeModes.Dark, finalSettings.ThemeMode);
        Assert.Equal(ThemeModes.Dark, vm.SelectedThemeMode);
    }

    [Fact]
    public async Task UpdateSettingsAsync_WhenDatabaseRestoredDuringHttpAwait_CancelsWithoutCorruptingRestoredData()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var settingsRepo = new SqliteSettingsRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var unitOfWork = new SqliteUnitOfWork(context);
        var exchangeRate = new ControlledExchangeRateService();
        var backupService = new FakeBackupService(_tempDirectory);
        var settingsManager = new SettingsManager(
            settingsRepo,
            productRepo,
            exchangeRate,
            unitOfWork,
            backupService: backupService);

        var product = new Product("Azúcar 1kg", "AZU-01", "Alimentos", null, 3m, 6m, 2);
        productRepo.Add(product);

        var saveTask = settingsManager.UpdateSettingsAsync("Nuevo Nombre", "COP", 10, ThemeModes.Dark);
        await exchangeRate.WaitForCallAsync();

        // Simulate a restore firing while HTTP is in flight.
        backupService.RaiseRestored();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saveTask);

        // Restored DB settings and product prices must remain untouched.
        Assert.Equal("USD", settingsRepo.Get().CurrencyCode);
        Assert.Equal(6m, productRepo.GetById(product.Id)!.SalePrice);
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenCancelledOnLogoutDuringHttpAwait_AbortsCleanlyWithoutSaving()
    {
        using var context = new SqliteDataContext(_tempDirectory);
        var settingsRepo = new SqliteSettingsRepository(context);
        var productRepo = new SqliteProductRepository(context);
        var userRepo = new SqliteUserRepository(context);
        var auth = new AuthManager(userRepo, new Pbkdf2PasswordHasher(), _tempDirectory);
        auth.RegisterInitialAdministrator("admin", "Administrador", "AdminPass123!");

        var unitOfWork = new SqliteUnitOfWork(context);
        var exchangeRate = new ControlledExchangeRateService();
        var settingsManager = new SettingsManager(
            settingsRepo,
            productRepo,
            exchangeRate,
            unitOfWork,
            authService: auth);

        var product = new Product("Sal 1kg", "SAL-01", "Alimentos", null, 1m, 2m, 1);
        productRepo.Add(product);

        var vm = new SettingsViewModel(settingsManager, exchangeRateService: null);
        vm.SelectedCurrencyCode = "COP";

        var saveTask = vm.SaveSettingsAsync();
        await exchangeRate.WaitForCallAsync();

        vm.CancelPendingOperations();
        auth.Logout();

        await saveTask;

        Assert.False(vm.IsBusy);
        Assert.False(vm.IsErrorMessage);
        Assert.Equal("USD", settingsRepo.Get().CurrencyCode);
        Assert.Equal(2m, productRepo.GetById(product.Id)!.SalePrice);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class ControlledExchangeRateService : IExchangeRateService
    {
        private readonly object _sync = new();
        private TaskCompletionSource<bool> _called = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource<decimal>? _pendingRate;
        private string _from = "USD";
        private string _to = "COP";

        public async Task<ExchangeRateQuote> GetExchangeRateAsync(
            string fromCurrency,
            string toCurrency,
            CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<decimal> tcs;
            lock (_sync)
            {
                _from = fromCurrency;
                _to = toCurrency;
                tcs = new TaskCompletionSource<decimal>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingRate = tcs;
                _called.TrySetResult(true);
            }

            using var reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
            var rate = await tcs.Task;
            return new ExchangeRateQuote(_from, _to, rate, DateOnly.FromDateTime(DateTime.UtcNow), "test", false);
        }

        public async Task WaitForCallAsync()
        {
            await _called.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        public void CompleteCurrent(decimal rate)
        {
            lock (_sync)
            {
                _pendingRate?.TrySetResult(rate);
                _called = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }

    private sealed class FakeBackupService : IDatabaseBackupService
    {
        public FakeBackupService(string dir) => ActiveDataDirectory = dir;

        public string ActiveDataDirectory { get; }
        public string ActiveDatabasePath => Path.Combine(ActiveDataDirectory, "tiendabodegas.db");
        public int CreateCalls { get; private set; }
        public int RestoreCalls { get; private set; }

        public event Action? DatabaseRestored;

        public void CreateBackup(string destinationFilePath) => CreateCalls++;

        public void RestoreBackup(string sourceFilePath)
        {
            RestoreCalls++;
            DatabaseRestored?.Invoke();
        }

        public void RaiseRestored() => DatabaseRestored?.Invoke();
    }

    private sealed class RecordingDialogService : IDialogService
    {
        public int DialogCalls { get; private set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) { DialogCalls++; return true; }
        public string? ShowSaveFileDialog(string defaultFileName, string filter) { DialogCalls++; return "backup.db"; }
        public string? ShowOpenFileDialog(string filter) { DialogCalls++; return "backup.db"; }
    }
}
