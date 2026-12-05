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
        // Surfaces: warm pearl in Light Mode; deep Midnight Slate-Navy in Dark Mode
        new("Pearl50", "#FDFCFB", "#131E35"),
        new("Pearl100", "#F9F7F4", "#0E172B"),
        new("Pearl200", "#F2EEE9", "#1D2C49"),
        new("Pearl300", "#E5DFD7", "#2B3F66"),
        new("SurfaceWhite", "#FFFFFF", "#162036"),
        new("WindowChrome", "#F6F3EF", "#0D1528"),
        new("OnAccent", "#FFFFFF", "#FFFFFF"),
        new("GlassSurface", "#CCFFFFFF", "#CC162036"),

        // Text hierarchy: high-contrast crisp cool-white scale in Dark Mode
        new("TextPrimary", "#1C1917", "#F8FAFC"),
        new("Stone800", "#292524", "#E2E8F0"),
        new("TextSecondary", "#44403C", "#CBD5E1"),
        new("Stone600", "#57534E", "#94A3B8"),
        new("TextMuted", "#78716C", "#8FA3BF"),
        new("TextSubtle", "#A8A29E", "#7A8FA8"),

        // Warm accents: terracotta in Light Mode; vivid luminous tangerine-amber in Dark Mode
        new("Warm50", "#FFF6F0", "#29190F"),
        new("Warm100", "#FDE8D8", "#382012"),
        new("Warm200", "#F9D1B3", "#8A4319"),
        new("Warm500", "#C86D44", "#F97316"),
        new("Warm600", "#A6522E", "#FB923C"),
        new("Warm700", "#843E20", "#FDBA74"),

        // Cool controls: steel navy in Light Mode; electric sky & cobalt in Dark Mode
        new("Cool50", "#EFF5FA", "#112240"),
        new("Cool100", "#DCE8F3", "#1A335E"),
        new("Cool200", "#BDD3E8", "#2B5494"),
        new("Cool500", "#2E6796", "#38BDF8"),
        new("Cool600", "#1E4E79", "#38BDF8"),
        new("Cool700", "#163B5C", "#7DD3FC"),
        new("Cool800", "#0F2A42", "#BAE6FD"),

        // Primary CTA fills always paired with white OnAccent text (WCAG AA >= 5.1:1 in both modes)
        new("PrimaryAction", "#1E4E79", "#2563EB"),
        new("PrimaryActionHover", "#163B5C", "#1D4ED8"),
        new("PrimaryActionPressed", "#0F2A42", "#1E40AF"),

        // Vivid connected semantic & feedback states
        new("SuccessBg", "#D1FAE5", "#0A2E23"),
        new("SuccessBorder", "#A7F3D0", "#10B981"),
        new("SuccessText", "#065F46", "#34D399"),
        new("SuccessDot", "#10B981", "#10B981"),
        new("WarningBg", "#FDE8D8", "#382012"),
        new("WarningBorder", "#F9D1B3", "#F97316"),
        new("WarningText", "#843E20", "#FDBA74"),
        new("DangerBg", "#FEE2E2", "#38131E"),
        new("DangerBorder", "#FECACA", "#F43F5E"),
        new("DangerText", "#B91C1C", "#FDA4AF"),
        new("DangerStrong", "#DC2626", "#FB7185"),
        new("FeedAmberBg", "#FFF1E0", "#351E0E"),
        new("FeedAmberBorder", "#FB923C", "#F97316"),
        new("FeedAmberAccent", "#EA580C", "#FB923C"),
        new("FeedAmberText", "#9A3412", "#FDBA74"),
        new("FeedBlueBg", "#E0EEFF", "#11244A"),
        new("FeedBlueBorder", "#60A5FA", "#38BDF8"),
        new("FeedBlueAccent", "#2563EB", "#38BDF8"),
        new("FeedBlueText", "#1D4ED8", "#7DD3FC"),
        new("FeedGreenBg", "#DCFCE7", "#0A2E23"),
        new("FeedGreenBorder", "#4ADE80", "#34D399"),
        new("FeedGreenAccent", "#16A34A", "#10B981"),
        new("FeedGreenText", "#166534", "#6EE7B7"),
        new("FeedRedBg", "#FEE2E2", "#38131E"),
        new("FeedRedRowBg", "#FEF2F2", "#2A1119"),
        new("FeedRedBorder", "#F87171", "#FB7185"),
        new("FeedRedAccent", "#DC2626", "#F43F5E"),
        new("FeedRedText", "#991B1B", "#FDA4AF")
    ];

    private static readonly (string Name, string[] Light, string[] Dark)[] Gradients =
    [
        ("AppBackground", ["#FDFCFB", "#F7F4F0", "#F3EFEA"], ["#090F1D", "#0D1528", "#0A1120"]),
        ("SidebarBackground", ["#FCFBF9", "#F4F0EB"], ["#0E172B", "#0A1120"])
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
