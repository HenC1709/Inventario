using System.IO.Packaging;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.UI;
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

    public static void EnsurePackAndResourceAssembly()
    {
        lock (Sync)
        {
            if (!UriParser.IsKnownScheme("pack"))
                _ = PackUriHelper.UriSchemePack;

            System.Windows.Application.ResourceAssembly ??= typeof(App).Assembly;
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
