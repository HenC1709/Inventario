using System.Windows.Controls;
using TiendaBodegas.UI.Behaviors;

namespace TiendaBodegas.UI.Views.Auth;

/// <summary>
/// Left branding panel for the access window displaying the centered product mark and caption.
/// </summary>
public partial class LoginBrandPanelControl : UserControl
{
    /// <summary>
    /// Initializes a new instance of <see cref="LoginBrandPanelControl"/>.
    /// </summary>
    public LoginBrandPanelControl()
    {
        InitializeComponent();
    }

    internal void PlayEntranceAnimations()
    {
        AnimationHelper.PlayStaggeredEntrance(BrandPanelContent, delayMs: 25, offsetX: -12, offsetY: 0, durationMs: 240);
    }
}
