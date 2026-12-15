using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views.Controls;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Tests for WPF controls, animation/reduced-motion helpers, shell location context,
/// and <see cref="ToastService"/> queue and Dispatcher shutdown safety.
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class UiControlsAndToastTests : IDisposable
{
    private readonly string _tempDirectory;

    public UiControlsAndToastTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasUiControlsTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies <see cref="ModernDateSelector"/> loads cleanly on an STA thread, selects dates, and clears to null.
    /// </summary>
    [Fact]
    public void ModernDateSelector_LoadsSelectsAndClearsOnStaThread()
    {
        Exception? threadException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                WpfTestResources.EnsurePackAndResourceAssembly();

                var selector = new ModernDateSelector { Placeholder = "Seleccionar" };
                Assert.Null(selector.SelectedDate);

                var target = new DateTime(2026, 11, 15);
                selector.SelectedDate = target;
                Assert.Equal(target, selector.SelectedDate);

                selector.SelectedDate = null;
                Assert.Null(selector.SelectedDate);
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (threadException != null)
            throw threadException;
    }

    /// <summary>
    /// Verifies <see cref="AnimationHelper"/> executes entrance, directional, feedback,
    /// scale, and exit helpers cleanly in both full-motion and reduced-motion modes.
    /// </summary>
    [Fact]
    public void AnimationHelper_ExecutesTransitionsAndRespectsReducedMotionOnStaThread()
    {
        Exception? threadException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                var panel = new Border();
                var icon = new System.Windows.Shapes.Path();
                var bar = new Border();

                AnimationHelper.ReducedMotionOverride = false;
                AnimationHelper.PlayStaggeredEntrance(panel, delayMs: 40, offsetX: -8, offsetY: 6, durationMs: 120);
                AnimationHelper.PlayDirectionalTransition(panel, offsetX: 12, offsetY: 0, fromOpacity: 0.1, durationMs: 120);
                AnimationHelper.PlayBannerReveal(panel, durationMs: 100);
                AnimationHelper.PlayErrorShake(panel, durationMs: 120);
                AnimationHelper.PlayMicroSwap(icon, fromAngle: -24, durationMs: 100);
                AnimationHelper.AnimateScaleX(bar, 1.0, durationMs: 100);

                var exitCalledWhenHidden = false;
                AnimationHelper.PlayExitTransition(panel, () => exitCalledWhenHidden = true, durationMs: 80);
                Assert.True(exitCalledWhenHidden);

                AnimationHelper.ReducedMotionOverride = true;
                Assert.True(AnimationHelper.ShouldReduceMotion);

                AnimationHelper.PlayStaggeredEntrance(panel, delayMs: 40, offsetX: -8, offsetY: 6, durationMs: 120);
                Assert.Equal(1.0, panel.Opacity);
                var translate = Assert.IsType<TranslateTransform>(panel.RenderTransform);
                Assert.Equal(0.0, translate.X);
                Assert.Equal(0.0, translate.Y);

                AnimationHelper.PlayErrorShake(panel, durationMs: 120);
                Assert.Equal(0.0, translate.X);

                AnimationHelper.PlayMicroSwap(icon, fromAngle: -24, durationMs: 100);
                Assert.Equal(1.0, icon.Opacity);
                var rotate = Assert.IsType<RotateTransform>(icon.RenderTransform);
                Assert.Equal(0.0, rotate.Angle);

                AnimationHelper.AnimateScaleX(bar, 1.0, durationMs: 100);
                var scale = Assert.IsType<ScaleTransform>(bar.RenderTransform);
                Assert.Equal(1.0, scale.ScaleX);

                var exitCalledInReduced = false;
                AnimationHelper.PlayExitTransition(panel, () => exitCalledInReduced = true, durationMs: 80);
                Assert.True(exitCalledInReduced);
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
            finally
            {
                AnimationHelper.ReducedMotionOverride = null;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (threadException != null)
            throw threadException;
    }

    /// <summary>
    /// Verifies <see cref="ToastService"/> caps simultaneous items at 3, supports manual dismissal,
    /// and auto-dismisses notifications after their configured duration.
    /// </summary>
    [Fact]
    public async Task ToastService_ShowsAutoDismissesAndCapsActiveQueue()
    {
        using var service = new ToastService();

        var first = service.Show("Primero", ToastKind.Success, duration: TimeSpan.FromSeconds(10));
        service.Show("Segundo", ToastKind.Info, duration: TimeSpan.FromSeconds(10));
        service.Show("Tercero", ToastKind.Error, duration: TimeSpan.FromSeconds(10));
        var fourth = service.Show("Cuarto", ToastKind.Success, duration: TimeSpan.FromSeconds(10));

        Assert.Equal(3, service.Toasts.Count);
        Assert.DoesNotContain(first, service.Toasts);
        Assert.Contains(fourth, service.Toasts);
        Assert.Equal("Operación completada", fourth.Title);

        service.Dismiss(fourth);
        Assert.Equal(2, service.Toasts.Count);

        var dismissed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ToastItem? transient = null;
        service.Toasts.CollectionChanged += (_, args) =>
        {
            if (transient != null
                && args.OldItems != null
                && args.OldItems.Contains(transient))
            {
                dismissed.TrySetResult();
            }
        };

        transient = service.Show("Temporal", ToastKind.Success, duration: TimeSpan.FromMilliseconds(40));
        Assert.Contains(transient, service.Toasts);

        var completed = await Task.WhenAny(dismissed.Task, Task.Delay(TimeSpan.FromSeconds(3)));
        Assert.Same(dismissed.Task, completed);
        Assert.DoesNotContain(transient, service.Toasts);
    }

    /// <summary>
    /// Regression test for AUD-029: ToastService must never mutate Toasts from a ThreadPool thread
    /// once its WPF Dispatcher has started or finished shutting down.
    /// </summary>
    [Fact]
    public async Task ToastService_DoesNotMutateToastsOffUiThread_WhenDispatcherIsShuttingDown()
    {
        var ready = new ManualResetEventSlim(false);
        System.Windows.Threading.Dispatcher? staDispatcher = null;
        var staThreadId = 0;

        var staThread = new Thread(() =>
        {
            staThreadId = Environment.CurrentManagedThreadId;
            staDispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        ready.Wait();

        var crossThreadMutationDetected = false;
        using var service = new ToastService(() => staDispatcher);
        service.Toasts.CollectionChanged += (_, _) =>
        {
            if (Environment.CurrentManagedThreadId != staThreadId)
                crossThreadMutationDetected = true;
        };

        ToastItem? shown = null;
        staDispatcher!.Invoke(() =>
        {
            shown = service.Show("Cierre seguro", ToastKind.Info, duration: TimeSpan.FromMilliseconds(60));
        });

        Assert.NotNull(shown);
        Assert.Single(service.Toasts);

        // Shut down the STA dispatcher before the 60 ms auto-dismiss timer elapses.
        staDispatcher.InvokeShutdown();
        staThread.Join();

        // Wait past timer expiration and also invoke Dismiss/Clear from a non-UI thread.
        await Task.Delay(180);
        service.Dismiss(shown);
        service.Clear();

        Assert.False(crossThreadMutationDetected);
    }

    /// <summary>
    /// Verifies <see cref="MainViewModel"/> exposes location context (business, section, description, currency)
    /// and forwards section status messages and theme toggles as floating toast notifications.
    /// </summary>
    [Fact]
    public void MainViewModel_LocationContextAndStatusToasts_UpdateAcrossNavigationAndActions()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var main = provider.GetRequiredService<MainViewModel>();
        var settingsVm = provider.GetRequiredService<SettingsViewModel>();
        var reportsVm = provider.GetRequiredService<ReportsViewModel>();

        Assert.Equal("Inventario", main.CurrentSectionTitle);
        Assert.Contains("Catálogo", main.CurrentSectionDescription);
        Assert.Equal("Almacén Central", main.CurrentBusinessName);
        Assert.Equal("USD", main.CurrentCurrencyCode);

        main.ShowDashboardCommand.Execute(null);
        Assert.Equal("Dashboard", main.CurrentSectionTitle);
        Assert.Contains("Resumen", main.CurrentSectionDescription);

        main.ShowSalesCommand.Execute(null);
        Assert.Equal("Ventas", main.CurrentSectionTitle);
        Assert.Contains("Historial", main.CurrentSectionDescription);

        main.ToggleThemeCommand.Execute(null);
        Assert.Contains(main.Toasts, t => t.IsInfo && t.Message.Contains("Modo oscuro"));

        reportsVm.GenerateLowRotationReportCommand.Execute(null);
        Assert.Contains(main.Toasts, t => t.IsSuccess && t.Title == "Reportes");

        settingsVm.BusinessName = "Tienda Norte";
        settingsVm.SaveSettingsCommand.Execute(null);
        Assert.Equal("Tienda Norte", main.CurrentBusinessName);
        Assert.Contains(main.Toasts, t => t.IsSuccess && t.Title == "Ajustes");
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
