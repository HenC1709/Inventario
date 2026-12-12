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
        new("FeedRedText", "#991B1B", "#FDA4AF"),

        // Audit module semantic tokens (verified WCAG AA >= 5.3:1 in both Light and Dark themes)
        new("AuditAccent", "#B44B12", "#F4A35E"),
        new("AuditBg", "#FFF3E6", "#2E1E12"),
        new("AuditBorder", "#F6C394", "#6E4322"),
        new("AuditText", "#9A3412", "#F4A35E"),
        new("AuditSaleBg", "#E6F7F0", "#102B22"),
        new("AuditSaleBorder", "#9EDBC2", "#1F5744"),
        new("AuditSaleText", "#0E6648", "#70CFAA"),
        new("AuditInventoryBg", "#EBF3FE", "#12233E"),
        new("AuditInventoryBorder", "#A8C8F8", "#25467A"),
        new("AuditInventoryText", "#1D4E89", "#8BB9FA"),
        new("AuditCreditBg", "#F3ECFD", "#221836"),
        new("AuditCreditBorder", "#CBB5F2", "#47316E"),
        new("AuditCreditText", "#5B3296", "#C4A4EF"),
        new("AuditDispatchBg", "#E6F7F8", "#0F2A30"),
        new("AuditDispatchBorder", "#99DCE2", "#1F545E"),
        new("AuditDispatchText", "#0F626B", "#67CBD4"),
        new("AuditReversalBg", "#FEF5E6", "#2E2110"),
        new("AuditReversalBorder", "#F0CB8D", "#69491E"),
        new("AuditReversalText", "#8A4B08", "#F0BA74"),
        new("AuditCancelBg", "#FDECEF", "#33151B"),
        new("AuditCancelBorder", "#F2B4BC", "#6E2835"),
        new("AuditCancelText", "#A61C2B", "#F18E95"),
        new("AuditNeutralBg", "#F1F5F9", "#1B2840"),
        new("AuditNeutralBorder", "#CBD5E1", "#314466"),
        new("AuditNeutralText", "#475569", "#A8B8CE"),
        new("AuditSaleRowBg", "#D5F5E7", "#123C32"),
        new("AuditInventoryRowBg", "#DBEAFE", "#163663"),
        new("AuditCreditRowBg", "#EAE0FD", "#2F2157"),
        new("AuditDispatchRowBg", "#D4F3F6", "#103D47"),
        new("AuditReversalRowBg", "#FDE9C4", "#422B14"),
        new("AuditCancelRowBg", "#FCDCE2", "#4A1D2C")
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

            var captionColor = ToColorRef(ParseColor(isDark ? "#0D1528" : "#F6F3EF"));
            var textColor = ToColorRef(ParseColor(isDark ? "#F8FAFC" : "#1C1917"));
            var borderColor = ToColorRef(ParseColor(isDark ? "#2B3F66" : "#E5DFD7"));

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
