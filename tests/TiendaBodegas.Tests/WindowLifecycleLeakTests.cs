using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests for AUD-014 verifying that LoginViewModel detaches singleton
/// SettingsChanged subscriptions on dispose and is eligible for GC after a scoped login cycle.
/// </summary>
public class WindowLifecycleLeakTests : IDisposable
{
    private readonly string _tempDirectory;

    public WindowLifecycleLeakTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud014Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void LoginViewModel_Dispose_DetachesSettingsChangedAndAllowsCollectionFromScopedDi()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        using var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var settings = provider.GetRequiredService<ISettingsService>();
        var weakVm = CreateAndDisposeScopedLoginViewModel(provider, settings);

        var settingsChangedField = typeof(SettingsManager).GetField("SettingsChanged", BindingFlags.Instance | BindingFlags.NonPublic);
        var subscribers = (settingsChangedField?.GetValue(settings) as Delegate)?.GetInvocationList() ?? [];
        Assert.DoesNotContain(subscribers, d => d.Target is LoginViewModel);

        // Collect before inspecting IsAlive so Debug-build local slots cannot re-root the target.
        for (var i = 0; i < 4; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            if (!weakVm.IsAlive)
                break;
        }

        Assert.False(weakVm.IsAlive);
        GC.KeepAlive(settings);
        GC.KeepAlive(provider);
    }

    [Fact]
    public void LoginViewModel_Dispose_IsIdempotentAndStopsReceivingThemeChanges()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        using var provider = services.BuildServiceProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var vm = new LoginViewModel(auth, settings);

        settings.UpdateThemeMode(ThemeModes.Dark);
        Assert.True(vm.IsDarkTheme);

        vm.Dispose();
        vm.Dispose();

        settings.UpdateThemeMode(ThemeModes.Light);
        Assert.True(vm.IsDarkTheme);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndDisposeScopedLoginViewModel(
        ServiceProvider provider,
        ISettingsService settings)
    {
        LoginViewModel vm;
        using (var scope = provider.CreateScope())
        {
            vm = scope.ServiceProvider.GetRequiredService<LoginViewModel>();
            settings.UpdateThemeMode(ThemeModes.Dark);
            Assert.True(vm.IsDarkTheme);
        }

        settings.UpdateThemeMode(ThemeModes.Light);
        Assert.True(vm.IsDarkTheme);

        return new WeakReference(vm);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
