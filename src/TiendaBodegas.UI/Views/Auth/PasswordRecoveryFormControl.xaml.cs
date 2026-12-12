using System.Windows.Controls;

namespace TiendaBodegas.UI.Views.Auth;

public partial class PasswordRecoveryFormControl : UserControl
{
    public PasswordRecoveryFormControl()
    {
        InitializeComponent();
    }

    internal void FocusActiveField(bool hasUsername)
    {
        if (!hasUsername)
            RecoveryUsernameTextBox.Focus();
        else
            RecoveryCodeTextBox.Focus();
    }
}
