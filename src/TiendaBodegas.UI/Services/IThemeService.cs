namespace TiendaBodegas.UI.Services;

/// <summary>
/// Application theme contract isolating WPF resource dictionary updates from ViewModels.
/// </summary>
public interface IThemeService
{
    /// <summary>
    /// Applies the persisted theme from settings to the active application.
    /// </summary>
    void ApplyCurrent();

    /// <summary>
    /// Applies either the dark or light palette to the active application and open windows.
    /// </summary>
    void ApplyTheme(bool isDark);

    /// <summary>
    /// Resolves whether the specified theme mode (<c>Light</c>, <c>Dark</c>, or <c>System</c>) renders dark.
    /// </summary>
    bool ResolveIsDark(string? themeMode);
}
