using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Tests for light/dark theme persistence, quick theme toggle synchronization,
/// and in-place WPF resource palette switching.
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class ThemeTests : IDisposable
{
    private readonly string _tempDirectory;

    public ThemeTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasThemeTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies quick dark/light theme toggles in both <see cref="MainViewModel"/> and <see cref="LoginViewModel"/>
    /// persist changes and keep <see cref="SettingsViewModel"/> synchronized.
    /// </summary>
    [Fact]
    public void QuickThemeToggle_UpdatesPersistedThemeAndSyncsSettingsViewModel()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var settings = provider.GetRequiredService<ISettingsService>();
        var main = provider.GetRequiredService<MainViewModel>();
        var settingsVm = provider.GetRequiredService<SettingsViewModel>();
        var loginVm = provider.GetRequiredService<LoginViewModel>();

        Assert.False(main.IsDarkTheme);
        Assert.Equal("Modo oscuro", main.ThemeToggleText);
        Assert.Equal("Cambiar a modo oscuro", main.ThemeToggleTooltip);
        Assert.Equal(ThemeModes.Light, settingsVm.SelectedThemeMode);

        main.ToggleThemeCommand.Execute(null);
        Assert.True(main.IsDarkTheme);
        Assert.Equal("Modo claro", main.ThemeToggleText);
        Assert.Equal("Cambiar a modo claro", main.ThemeToggleTooltip);
        Assert.True(loginVm.IsDarkTheme);
        Assert.Equal(ThemeModes.Dark, settings.GetSettings().ThemeMode);
        Assert.Equal(ThemeModes.Dark, settingsVm.SelectedThemeMode);

        loginVm.ToggleThemeCommand.Execute(null);
        Assert.False(main.IsDarkTheme);
        Assert.Equal(ThemeModes.Light, settings.GetSettings().ThemeMode);
        Assert.Equal(ThemeModes.Light, settingsVm.SelectedThemeMode);
    }

    /// <summary>
    /// Verifies the theme preference persists, validates, and resolves dark mode correctly.
    /// </summary>
    [Fact]
    public void Settings_PersistThemeModeAndResolveDarkMode()
    {
        using var provider = BuildProvider();
        var settings = provider.GetRequiredService<ISettingsService>();

        Assert.Equal(ThemeModes.Light, settings.GetSettings().ThemeMode);

        settings.UpdateSettings("Negocio", "USD", 10, "Dark");
        Assert.Equal(ThemeModes.Dark, settings.GetSettings().ThemeMode);

        settings.UpdateSettings("Negocio Renombrado", "USD", 12);
        Assert.Equal(ThemeModes.Dark, settings.GetSettings().ThemeMode);

        Assert.Throws<ArgumentException>(() => settings.UpdateSettings("Negocio", "USD", 10, "Neon"));

        Assert.False(ThemeService.ResolveIsDark("Light"));
        Assert.True(ThemeService.ResolveIsDark("Dark"));
        Assert.True(ThemeService.ResolveIsDark("System", () => true));
        Assert.False(ThemeService.ResolveIsDark("System", () => false));
        Assert.False(ThemeService.ResolveIsDark("???"));
    }

    /// <summary>
    /// Verifies the palette swap mutates brushes in place (even after styles were instantiated) and restores light mode.
    /// </summary>
    [Fact]
    public void ThemeService_ApplyPalette_SwitchesBrushesInPlaceBetweenLightAndDark()
    {
        Exception? threadException = null;

        var staThread = new Thread(() =>
        {
            try
            {
                WpfTestResources.EnsurePackAndResourceAssembly();

                var resources = new ResourceDictionary();
                resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Colors.xaml", UriKind.Absolute)
                });
                resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Controls.xaml", UriKind.Absolute)
                });

                var button = new Button { Style = (Style)resources["PrimaryButtonStyle"], Content = "Prueba" };
                Assert.True(button.ApplyTemplate());
                var textBox = new TextBox { Style = (Style)resources["ModernTextBoxStyle"] };
                Assert.True(textBox.ApplyTemplate());
                var password = new PasswordBox { Style = (Style)resources["ModernPasswordBoxStyle"] };
                Assert.True(password.ApplyTemplate());

                static Color Brush(ResourceDictionary r, string key) => Assert.IsType<SolidColorBrush>(r[key]).Color;

                ThemeService.ApplyPalette(resources, isDark: true);
                Assert.Equal(Color.FromRgb(0x16, 0x20, 0x36), Brush(resources, "SurfaceWhiteBrush"));
                Assert.Equal(Color.FromRgb(0x0E, 0x17, 0x2B), Brush(resources, "Pearl100Brush"));
                Assert.Equal(Color.FromRgb(0x25, 0x63, 0xEB), Brush(resources, "PrimaryActionBrush"));
                Assert.Equal(Color.FromRgb(0xF9, 0x73, 0x16), Brush(resources, "Warm500Brush"));
                var darkGradient = Assert.IsType<LinearGradientBrush>(resources["AppBackgroundBrush"]);
                Assert.Equal(Color.FromRgb(0x09, 0x0F, 0x1D), darkGradient.GradientStops[0].Color);
                Assert.Equal(Color.FromRgb(0xFF, 0xFF, 0xFF), Brush(resources, "OnAccentBrush"));
                Assert.Equal(Color.FromRgb(0x16, 0x20, 0x36), (Color)resources["SurfaceWhiteColor"]);

                ThemeService.ApplyPalette(resources, isDark: false);
                Assert.Equal(Color.FromRgb(0xFA, 0xF9, 0xF6), Brush(resources, "SurfaceWhiteBrush"));
                Assert.Equal(Color.FromRgb(0xEC, 0xEA, 0xE4), Brush(resources, "Pearl100Brush"));
                var lightGradient = Assert.IsType<LinearGradientBrush>(resources["AppBackgroundBrush"]);
                Assert.Equal(Color.FromRgb(0xF1, 0xEF, 0xEA), lightGradient.GradientStops[0].Color);

                // Live elements must follow the palette change through DynamicResource.
                var live = new Border();
                live.SetResourceReference(Border.BackgroundProperty, "SurfaceWhiteBrush");
                live.Resources.MergedDictionaries.Add(resources);
                Assert.Equal(Color.FromRgb(0xFA, 0xF9, 0xF6), ((SolidColorBrush)live.Background).Color);
                ThemeService.ApplyPalette(resources, isDark: true);
                Assert.Equal(Color.FromRgb(0x16, 0x20, 0x36), ((SolidColorBrush)live.Background).Color);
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
