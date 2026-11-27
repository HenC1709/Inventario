using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Split-screen access window hosting first-run employer setup, employee/employer sign-in, and recovery.
/// </summary>
public partial class LoginWindow : Window
{
    /// <summary>
    /// Initializes a new instance of <see cref="LoginWindow"/> bound to the supplied ViewModel.
    /// </summary>
    public LoginWindow(LoginViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += result =>
        {
            DialogResult = result;
            Close();
        };
        Loaded += (_, _) =>
        {
            if (viewModel.IsSetupMode)
                SetupUsernameTextBox.Focus();
            else
                LoginUsernameTextBox.Focus();
        };
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }
}
