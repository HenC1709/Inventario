using System.Windows.Controls;
using TiendaBodegas.UI.Behaviors;

namespace TiendaBodegas.UI.Views.Auth;

public partial class InitialSetupFormControl : UserControl
{
    public InitialSetupFormControl()
    {
        InitializeComponent();
    }

    internal void FocusInitialField()
    {
        SetupUsernameTextBox.Focus();
    }

    internal void UpdateStrengthSegments(int score)
    {
        AnimationHelper.AnimateScaleX(StrengthFill1, score >= 1 ? 1.0 : 0.0);
        AnimationHelper.AnimateScaleX(StrengthFill2, score >= 2 ? 1.0 : 0.0);
        AnimationHelper.AnimateScaleX(StrengthFill3, score >= 3 ? 1.0 : 0.0);
        AnimationHelper.AnimateScaleX(StrengthFill4, score >= 4 ? 1.0 : 0.0);
    }

    internal void AnimatePasswordEyeToggle()
    {
        AnimationHelper.PlayMicroSwap(SetupPasswordEyeIcon, fromAngle: 0, durationMs: 130);
    }

    internal void AnimateConfirmEyeToggle()
    {
        AnimationHelper.PlayMicroSwap(SetupConfirmEyeIcon, fromAngle: 0, durationMs: 130);
    }
}
