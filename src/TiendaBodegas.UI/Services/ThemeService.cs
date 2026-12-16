using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// Applies the persisted Light/Dark/System palette by replacing the global brush tokens,
/// so every <c>DynamicResource</c> reference refreshes without recreating windows.
/// </summary>
public sealed class ThemeService : IThemeService
{
    private sealed record Token(string Name, string Light, string Dark);

    private static readonly Token[] Tokens =
    [
        // Surfaces: calm warm stone in Light Mode (no pure-white glare); deep Midnight Slate-Navy in Dark Mode
        new("Pearl50", "#F4F3EF", "#131E35"),
        new("Pearl100", "#ECEAE4", "#0E172B"),
        new("Pearl200", "#E3DFD8", "#1D2C49"),
        new("Pearl300", "#D6D2C9", "#2B3F66"),
        new("SurfaceWhite", "#FAF9F6", "#162036"),
        new("WindowChrome", "#EAE7E1", "#0D1528"),
        new("OnAccent", "#FFFFFF", "#FFFFFF"),
        new("GlassSurface", "#CCF1EFEA", "#CC162036"),

        // Text hierarchy: warm charcoal in Light Mode (WCAG AA >= 5.0:1); crisp cool-white scale in Dark Mode
        new("TextPrimary", "#262320", "#F8FAFC"),
        new("Stone800", "#332F2B", "#E2E8F0"),
        new("TextSecondary", "#47423D", "#CBD5E1"),
        new("Stone600", "#59544E", "#94A3B8"),
        new("TextMuted", "#68625B", "#8FA3BF"),
        new("TextSubtle", "#716B64", "#7A8FA8"),

        // Warm accents: grounded terracotta clay in Light Mode; vivid luminous tangerine-amber in Dark Mode
        new("Warm50", "#F7EFEA", "#29190F"),
        new("Warm100", "#EFE0D7", "#382012"),
        new("Warm200", "#DEC2B3", "#8A4319"),
        new("Warm500", "#A35D43", "#F97316"),
        new("Warm600", "#8C4B33", "#FB923C"),
        new("Warm700", "#723A25", "#FDBA74"),

        // Cool controls: calm steel navy in Light Mode; electric sky & cobalt in Dark Mode
        new("Cool50", "#EDF3F7", "#112240"),
        new("Cool100", "#DCE7F0", "#1A335E"),
        new("Cool200", "#BDD1E2", "#2B5494"),
        new("Cool500", "#2F618A", "#38BDF8"),
        new("Cool600", "#23527A", "#38BDF8"),
        new("Cool700", "#1B4161", "#7DD3FC"),
        new("Cool800", "#13304A", "#BAE6FD"),

        // Primary CTA fills always paired with white OnAccent text (WCAG AA >= 5.1:1 in both modes)
        new("PrimaryAction", "#23527A", "#2563EB"),
        new("PrimaryActionHover", "#1B4161", "#1D4ED8"),
        new("PrimaryActionPressed", "#13304A", "#1E40AF"),

        // Semantic & feedback states (toned for workday comfort in Light Mode; preserved in Dark Mode)
        new("SuccessBg", "#E6F2EC", "#0A2E23"),
        new("SuccessBorder", "#BBDAC9", "#10B981"),
        new("SuccessText", "#1D5E43", "#34D399"),
        new("SuccessDot", "#2B8A62", "#10B981"),
        new("WarningBg", "#F6EBD8", "#382012"),
        new("WarningBorder", "#E2C89C", "#F97316"),
        new("WarningText", "#7C4B12", "#FDBA74"),
        new("DangerBg", "#F9E6E6", "#38131E"),
        new("DangerBorder", "#E6BEBE", "#F43F5E"),
        new("DangerText", "#9B2424", "#FDA4AF"),
        new("DangerStrong", "#BD2D2D", "#FB7185"),
        new("FeedAmberBg", "#F7ECDA", "#351E0E"),
        new("FeedAmberBorder", "#DFB680", "#F97316"),
        new("FeedAmberAccent", "#B85D19", "#FB923C"),
        new("FeedAmberText", "#7C3A10", "#FDBA74"),
        new("FeedBlueBg", "#E8F0F8", "#11244A"),
        new("FeedBlueBorder", "#A5C2DF", "#38BDF8"),
        new("FeedBlueAccent", "#29608F", "#38BDF8"),
        new("FeedBlueText", "#1B4161", "#7DD3FC"),
        new("FeedGreenBg", "#E6F2EC", "#0A2E23"),
        new("FeedGreenBorder", "#ABD3BE", "#34D399"),
        new("FeedGreenAccent", "#247855", "#10B981"),
        new("FeedGreenText", "#1D5E43", "#6EE7B7"),
        new("FeedRedBg", "#F9E6E6", "#38131E"),
        new("FeedRedRowBg", "#F8ECEC", "#2A1119"),
        new("FeedRedBorder", "#E0AEAE", "#FB7185"),
        new("FeedRedAccent", "#BD2D2D", "#F43F5E"),
        new("FeedRedText", "#8E1F1F", "#FDA4AF"),

        // Audit module semantic tokens (verified WCAG AA >= 6.0:1 in Light and >= 5.3:1 in Dark)
        new("AuditAccent", "#A35D43", "#F4A35E"),
        new("AuditBg", "#F7EFEA", "#2E1E12"),
        new("AuditBorder", "#DEC2B3", "#6E4322"),
        new("AuditText", "#723A25", "#F4A35E"),
        new("AuditSaleBg", "#E6F2EC", "#102B22"),
        new("AuditSaleBorder", "#BBDAC9", "#1F5744"),
        new("AuditSaleText", "#1D5E43", "#70CFAA"),
        new("AuditInventoryBg", "#E8F0F8", "#12233E"),
        new("AuditInventoryBorder", "#B6CCE2", "#25467A"),
        new("AuditInventoryText", "#1F4E78", "#8BB9FA"),
        new("AuditCreditBg", "#EFEBF8", "#221836"),
        new("AuditCreditBorder", "#CEC3E6", "#47316E"),
        new("AuditCreditText", "#533582", "#C4A4EF"),
        new("AuditDispatchBg", "#E5F1F2", "#0F2A30"),
        new("AuditDispatchBorder", "#B4D6DA", "#1F545E"),
        new("AuditDispatchText", "#1B5B63", "#67CBD4"),
        new("AuditReversalBg", "#F6EBD8", "#2E2110"),
        new("AuditReversalBorder", "#E2C89C", "#69491E"),
        new("AuditReversalText", "#7C4B12", "#F0BA74"),
        new("AuditCancelBg", "#F9E6E6", "#33151B"),
        new("AuditCancelBorder", "#E6BEBE", "#6E2835"),
        new("AuditCancelText", "#9B2424", "#F18E95"),
        new("AuditNeutralBg", "#ECEAE4", "#1B2840"),
        new("AuditNeutralBorder", "#D6D2C9", "#314466"),
        new("AuditNeutralText", "#4F4B46", "#A8B8CE"),
        new("AuditSaleRowBg", "#EAF3EE", "#123C32"),
        new("AuditInventoryRowBg", "#EDF2F7", "#163663"),
        new("AuditCreditRowBg", "#F2EFF8", "#2F2157"),
        new("AuditDispatchRowBg", "#EBF3F4", "#103D47"),
        new("AuditReversalRowBg", "#F7ECDA", "#422B14"),
        new("AuditCancelRowBg", "#F8E7E9", "#4A1D2C")
    ];

    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    private static bool _windowHookRegistered;
    private static bool _currentIsDark;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private static readonly (string Name, string[] Light, string[] Dark)[] Gradients =
    [
        ("AppBackground", ["#F1EFEA", "#F1EFEA", "#F1EFEA"], ["#090F1D", "#0D1528", "#0A1120"]),
        ("SidebarBackground", ["#E8E5DF", "#E8E5DF"], ["#0E172B", "#0A1120"])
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

        EnsureWindowChromeHookRegistered();
    }

    /// <summary>
    /// Applies the theme stored in the current settings to the running application.
    /// </summary>
    public void ApplyCurrent()
    {
        OnSettingsChanged(_settingsService.GetSettings());
    }

    /// <summary>
    /// Applies the requested dark or light theme to the running application without modifying settings.
    /// </summary>
    public void ApplyTheme(bool isDark)
    {
        _currentIsDark = isDark;
        var app = System.Windows.Application.Current;
        if (app == null)
            return;

        if (app.Dispatcher.CheckAccess())
            ApplyToApplication(app, isDark);
        else
            app.Dispatcher.Invoke(() => ApplyToApplication(app, isDark));
    }

    /// <inheritdoc />
    bool IThemeService.ResolveIsDark(string? themeMode) => ResolveIsDark(themeMode);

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
        var isDark = ResolveIsDark(settings.ThemeMode);
        _currentIsDark = isDark;

        var app = System.Windows.Application.Current;
        if (app == null)
            return;

        if (app.Dispatcher.CheckAccess())
            ApplyToApplication(app, isDark);
        else
            app.Dispatcher.Invoke(() => ApplyToApplication(app, isDark));
    }

    private static void ApplyToApplication(System.Windows.Application app, bool isDark)
    {
        ApplyPalette(app.Resources, isDark);
        foreach (Window window in app.Windows)
            ApplyWindowTitleBarTheme(window, isDark);
    }

    private static void EnsureWindowChromeHookRegistered()
    {
        if (_windowHookRegistered)
            return;

        _windowHookRegistered = true;
        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window window)
                    ApplyWindowTitleBarTheme(window, _currentIsDark);
            }));
    }

    /// <summary>
    /// Synchronizes the native Windows 10/11 DWM title bar, text, and frame border with StockFlow's active theme.
    /// </summary>
    public static void ApplyWindowTitleBarTheme(Window window, bool? isDarkOverride = null)
    {
        if (window == null)
            return;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        var isDark = isDarkOverride ?? _currentIsDark;
        try
        {
            var darkFlag = isDark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkFlag, sizeof(int)) != 0)
                _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref darkFlag, sizeof(int));

            var captionColor = ToColorRef(ParseColor(isDark ? "#0D1528" : "#EAE7E1"));
            var textColor = ToColorRef(ParseColor(isDark ? "#F8FAFC" : "#262320"));
            var borderColor = ToColorRef(ParseColor(isDark ? "#2B3F66" : "#D6D2C9"));

            _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));
            _ = DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref textColor, sizeof(int));
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(int));
        }
        catch (Exception)
        {
            // Ignore gracefully on older Windows builds or non-DWM environments.
        }
    }

    private static int ToColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);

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
