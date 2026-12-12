using System.Windows.Controls;
using TiendaBodegas.UI.Behaviors;

namespace TiendaBodegas.UI.Views.Auth;

public partial class RecoveryKeyRevealControl : UserControl
{
    public RecoveryKeyRevealControl()
    {
        InitializeComponent();
    }

    internal void PlayRevealAndFocus()
    {
        AnimationHelper.PlayBannerReveal(RecoveryKeyRevealCard, durationMs: 200);
        GeneratedRecoveryKeyBox.Focus();
    }
}
