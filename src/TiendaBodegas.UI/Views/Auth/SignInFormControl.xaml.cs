using System.Windows.Controls;
using TiendaBodegas.UI.Behaviors;

namespace TiendaBodegas.UI.Views.Auth;

public partial class SignInFormControl : UserControl
{
    public SignInFormControl()
    {
        InitializeComponent();
    }

    internal void FocusActiveField(bool hasUsername, bool isPasswordVisible)
    {
        if (!hasUsername)
        {
            LoginUsernameTextBox.Focus();
            return;
        }

        if (isPasswordVisible)
            LoginPasswordTextBox.Focus();
        else
            LoginPasswordBox.Focus();
    }

    internal void AnimatePasswordEyeToggle()
    {
        AnimationHelper.PlayMicroSwap(LoginPasswordEyeIcon, fromAngle: 0, durationMs: 130);
    }
}
