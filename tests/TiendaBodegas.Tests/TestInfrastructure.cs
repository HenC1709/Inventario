using System.IO.Packaging;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Non-parallel xUnit collection for tests that touch process-wide WPF static state
/// (<see cref="System.Windows.Application.ResourceAssembly"/> or <see cref="UI.Behaviors.AnimationHelper.ReducedMotionOverride"/>).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfStaticStateCollection
{
    public const string Name = "WpfStaticState";
}

/// <summary>
/// Thread-safe helper for initializing WPF Pack URI scheme and <see cref="System.Windows.Application.ResourceAssembly"/> once.
/// </summary>
internal static class WpfTestResources
{
    private static readonly object Sync = new();
    private static readonly object AppStaSync = new();
    private static Dispatcher? _appStaDispatcher;

    public static void EnsurePackAndResourceAssembly()
    {
        lock (Sync)
        {
            if (!UriParser.IsKnownScheme("pack"))
                _ = PackUriHelper.UriSchemePack;

            System.Windows.Application.ResourceAssembly ??= typeof(App).Assembly;
        }
    }

    /// <summary>
    /// Executes <paramref name="action"/> synchronously on a dedicated pumping STA thread hosting
    /// a single WPF <see cref="System.Windows.Application"/> with global <c>Colors.xaml</c> and <c>Controls.xaml</c>.
    /// </summary>
    public static void RunOnAppSta(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var dispatcher = EnsureAppStaDispatcher();
        Exception? captured = null;

        dispatcher.Invoke(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });

        if (captured != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
    }

    private static Dispatcher EnsureAppStaDispatcher()
    {
        lock (AppStaSync)
        {
            if (_appStaDispatcher != null && !_appStaDispatcher.HasShutdownStarted)
                return _appStaDispatcher;

            EnsurePackAndResourceAssembly();

            using var ready = new ManualResetEventSlim(false);
            Exception? startupException = null;

            var thread = new Thread(() =>
            {
                try
                {
                    var app = System.Windows.Application.Current;
                    if (app == null)
                    {
                        app = new System.Windows.Application
                        {
                            ShutdownMode = ShutdownMode.OnExplicitShutdown
                        };
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary
                        {
                            Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Colors.xaml", UriKind.Absolute)
                        });
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary
                        {
                            Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Controls.xaml", UriKind.Absolute)
                        });
                    }

                    _appStaDispatcher = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    Dispatcher.Run();
                }
                catch (Exception ex)
                {
                    startupException = ex;
                    ready.Set();
                }
            })
            {
                IsBackground = true,
                Name = "StockFlow-WpfTest-STA"
            };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();

            if (startupException != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(startupException).Throw();

            return _appStaDispatcher!;
        }
    }
}

/// <summary>
/// Deterministic offline <see cref="IExchangeRateService"/> stub preventing real HTTPS requests in automated tests.
/// </summary>
internal sealed class StubExchangeRateService : IExchangeRateService
{
    private static readonly IReadOnlyDictionary<string, decimal> UsdRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = 1m,
        ["COP"] = 4200m,
        ["EUR"] = 0.92m
    };

    public Task<ExchangeRateQuote> GetExchangeRateAsync(
        string fromCurrency,
        string toCurrency,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var from = (fromCurrency ?? "USD").Trim().ToUpperInvariant();
        var to = (toCurrency ?? "USD").Trim().ToUpperInvariant();

        var rate = string.Equals(from, to, StringComparison.OrdinalIgnoreCase)
            ? 1m
            : UsdRates.GetValueOrDefault(to, 1m) / UsdRates.GetValueOrDefault(from, 1m);

        return Task.FromResult(new ExchangeRateQuote(
            from,
            to,
            rate,
            new DateOnly(2026, 12, 1),
            "offline-test-stub",
            IsFallback: false));
    }
}

internal static class TestServiceCollectionExtensions
{
    /// <summary>
    /// Replaces the live HTTP <see cref="IExchangeRateService"/> with <see cref="StubExchangeRateService"/>.
    /// </summary>
    public static IServiceCollection AddOfflineTestExchangeRates(this IServiceCollection services)
    {
        services.AddSingleton<IExchangeRateService, StubExchangeRateService>();
        return services;
    }
}

internal static class CreditLineTestHelper
{
    /// <summary>
    /// Registers or updates a customer and authorizes an active credit line using the signed-in owner account.
    /// </summary>
    public static CustomerCreditProfileDto AuthorizeCustomerCredit(
        IServiceProvider provider,
        string document,
        string fullName,
        decimal limit = 5_000_000m,
        string phone = "")
    {
        var creditService = provider.GetRequiredService<ICustomerCreditService>();
        if (!CustomerDocumentId.TryParse(document, out var parsed, out var error))
            throw new ArgumentException($"Documento inválido para helper de prueba: {document} ({error})", nameof(document));

        var customer = creditService.RegisterOrUpdateCustomer(
            new RegisterCustomerRequest(fullName, parsed.Type, parsed.Number, phone, string.Empty));
        return creditService.OwnerSetCreditLimit(
            new OwnerSetCreditLimitCommand(customer.CustomerId, limit, "Cupo autorizado en prueba"));
    }
}
