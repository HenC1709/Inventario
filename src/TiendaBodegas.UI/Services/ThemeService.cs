using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// Applies the persisted Light/Dark/System palette by replacing the global brush tokens,
/// so every <c>DynamicResource</c> reference refreshes without recreating windows.
/// </summary>
public sealed class ThemeService
{
    private sealed record Token(string Name, string Light, string Dark);

    private static readonly Token[] Tokens =
    [
        new("Pearl50", "#FDFCFB", "#1B1917"),
        new("Pearl100", "#F9F7F4", "#171513"),
        new("Pearl200", "#F2EEE9", "#2E2A27"),
        new("Pearl300", "#E5DFD7", "#3D3834"),
        new("SurfaceWhite", "#FFFFFF", "#23201E"),
        new("WindowChrome", "#F6F3EF", "#1B1917"),
        new("OnAccent", "#FFFFFF", "#FFFFFF"),
        new("GlassSurface", "#CCFFFFFF", "#B3262220"),
        new("TextPrimary", "#1C1917", "#F5F2EE"),
        new("Stone800", "#292524", "#E7E2DC"),
        new("TextSecondary", "#44403C", "#D6D0C8"),
        new("Stone600", "#57534E", "#B5ADA3"),
        new("TextMuted", "#78716C", "#A39B91"),
        new("TextSubtle", "#A8A29E", "#7A7269"),
        new("Warm50", "#FFF6F0", "#2A1E17"),
        new("Warm100", "#FDE8D8", "#3A2619"),
        new("Warm200", "#F9D1B3", "#5A3A26"),
        new("Warm500", "#C86D44", "#E0875E"),
        new("Warm600", "#A6522E", "#EB9A73"),
        new("Warm700", "#843E20", "#F2B08E"),
        new("Cool50", "#EFF5FA", "#17222D"),
        new("Cool100", "#DCE8F3", "#1F3144"),
        new("Cool200", "#BDD3E8", "#2E4A66"),
        new("Cool500", "#2E6796", "#5B9BD0"),
        new("Cool600", "#1E4E79", "#3A78AD"),
        new("Cool700", "#163B5C", "#4A8BC2"),
        new("Cool800", "#0F2A42", "#6BA3D6"),
        new("SuccessBg", "#D1FAE5", "#12372A"),
        new("SuccessBorder", "#A7F3D0", "#1F5C45"),
        new("SuccessText", "#065F46", "#6EE7B7"),
        new("SuccessDot", "#10B981", "#34D399"),
        new("WarningBg", "#FDE8D8", "#3A2619"),
        new("WarningBorder", "#F9D1B3", "#5A3A26"),
        new("WarningText", "#843E20", "#F2B08E"),
        new("DangerBg", "#FEE2E2", "#3F1D1D"),
        new("DangerBorder", "#FECACA", "#6B2A2A"),
        new("DangerText", "#B91C1C", "#FCA5A5"),
        new("DangerStrong", "#DC2626", "#F87171"),
        new("FeedAmberBg", "#FFF1E0", "#381F10"),
        new("FeedAmberBorder", "#FB923C", "#F97316"),
        new("FeedAmberAccent", "#EA580C", "#FB923C"),
        new("FeedAmberText", "#9A3412", "#FDBA74"),
        new("FeedBlueBg", "#E0EEFF", "#162447"),
        new("FeedBlueBorder", "#60A5FA", "#3B82F6"),
        new("FeedBlueAccent", "#2563EB", "#60A5FA"),
        new("FeedBlueText", "#1D4ED8", "#93C5FD"),
        new("FeedGreenBg", "#DCFCE7", "#0C2D1E"),
        new("FeedGreenBorder", "#4ADE80", "#22C55E"),
        new("FeedGreenAccent", "#16A34A", "#4ADE80"),
        new("FeedGreenText", "#166534", "#86EFAC"),
        new("FeedRedBg", "#FEE2E2", "#3A1519"),
        new("FeedRedRowBg", "#FEF2F2", "#2D1518"),
        new("FeedRedBorder", "#F87171", "#EF4444"),
        new("FeedRedAccent", "#DC2626", "#F87171"),
        new("FeedRedText", "#991B1B", "#FCA5A5")
    ];

    private static readonly (string Name, string[] Light, string[] Dark)[] Gradients =
    [
        ("AppBackground", ["#FDFCFB", "#F7F4F0", "#F3EFEA"], ["#1B1917", "#171513", "#131211"]),
        ("SidebarBackground", ["#FCFBF9", "#F4F0EB"], ["#1C1A18", "#151311"])
    ];

    private readonly ISettingsService _settingsService;

    /// <summary>
    /// Initializes the service and subscribes to settings and backup-restore notifications.
    /// </summary>
    public ThemeService(ISettingsService settingsService, IDatabaseBackupService? backupService = null)
    {
        _settingsService = settingsService;
        _settingsService.SettingsChanged += OnSettingsChanged;

        if (backupService != null)
            backupService.DatabaseRestored += ApplyCurrent;
    }

    /// <summary>
    /// Applies the theme stored in the current settings to the running application.
    /// </summary>
    public void ApplyCurrent()
    {
        OnSettingsChanged(_settingsService.GetSettings());
    }

    /// <summary>
    /// Resolves whether the given theme mode renders dark, consulting Windows when the mode is System.
    /// </summary>
    public static bool ResolveIsDark(string? themeMode, Func<bool>? systemIsDark = null)
    {
        var mode = ThemeModes.Normalize(themeMode);
        if (mode == ThemeModes.Dark)
            return true;

        if (mode == ThemeModes.System)
            return (systemIsDark ?? IsWindowsInDarkMode)();

        return false;
    }

    /// <summary>
    /// Updates every palette token in <paramref name="resources"/> to its light or dark value.
    /// </summary>
    public static void ApplyPalette(ResourceDictionary resources, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(resources);

        foreach (var token in Tokens)
        {
            var color = ParseColor(isDark ? token.Dark : token.Light);
            SetColor(resources, token.Name + "Color", color);
            SetBrush(resources, token.Name + "Brush", color);
        }

        foreach (var (name, light, dark) in Gradients)
        {
            var key = name + "Brush";
            if (FindOwner(resources, key)?[key] is not LinearGradientBrush template)
                continue;

            var colors = (isDark ? dark : light).Select(ParseColor).ToArray();
            if (template.GradientStops.Count != colors.Length)
                continue;

            var gradient = new LinearGradientBrush(new GradientStopCollection(colors.Select((c, i) =>
                new GradientStop(c, template.GradientStops[i].Offset))))
            {
                StartPoint = template.StartPoint,
                EndPoint = template.EndPoint
            };
            FindOwner(resources, key)![key] = gradient;
        }
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        var app = System.Windows.Application.Current;
        if (app == null)
            return;

        var isDark = ResolveIsDark(settings.ThemeMode);
        if (app.Dispatcher.CheckAccess())
            ApplyPalette(app.Resources, isDark);
        else
            app.Dispatcher.Invoke(() => ApplyPalette(app.Resources, isDark));
    }

    private static void SetColor(ResourceDictionary resources, string key, Color color)
    {
        var owner = FindOwner(resources, key);
        if (owner != null && owner[key] is Color)
            owner[key] = color;
    }

    /// <summary>
    /// Replaces the brush instance (frozen brushes cannot be mutated); views reference brushes via <c>DynamicResource</c>.
    /// </summary>
    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        var owner = FindOwner(resources, key);
        if (owner != null && owner[key] is SolidColorBrush)
            owner[key] = new SolidColorBrush(color);
    }

    private static ResourceDictionary? FindOwner(ResourceDictionary resources, string key)
    {
        if (resources.Contains(key))
            return resources;

        foreach (var merged in resources.MergedDictionaries)
        {
            var owner = FindOwner(merged, key);
            if (owner != null)
                return owner;
        }

        return null;
    }
    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static bool IsWindowsInDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
