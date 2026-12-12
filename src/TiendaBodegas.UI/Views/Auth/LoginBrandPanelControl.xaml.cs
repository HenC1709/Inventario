using System.Windows.Controls;
using TiendaBodegas.UI.Behaviors;

namespace TiendaBodegas.UI.Views.Auth;

public partial class LoginBrandPanelControl : UserControl
{
    public LoginBrandPanelControl()
    {
        InitializeComponent();
    }

    internal void PlayEntranceAnimations()
    {
        AnimationHelper.PlayScanResultReveal(BrandLogoMark, durationMs: 320);
        AnimationHelper.PlayStaggeredEntrance(BrandPanelContent, delayMs: 30, offsetX: -18, offsetY: 0, durationMs: 300);
        AnimationHelper.PlayStaggeredEntrance(WelcomeCardBorder, delayMs: 115, offsetX: 0, offsetY: 14, durationMs: 300);
    }

    internal void PlayModeTransition()
    {
        AnimationHelper.PlayDirectionalTransition(WelcomeCardBorder, offsetX: 0, offsetY: 10, fromOpacity: 0.45, durationMs: 260);
    }

    internal void PlayThemePulse()
    {
        AnimationHelper.PlayPulse(BrandLogoMark, fromScale: 0.9, durationMs: 260);
    }
}
