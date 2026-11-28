using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Split-screen access window hosting first-run employer setup, employee/employer sign-in, and recovery.
/// </summary>
public partial class LoginWindow : Window
{
    private readonly LoginViewModel _viewModel;
    private bool _isClosing;

    /// <summary>
    /// Initializes a new instance of <see cref="LoginWindow"/> bound to the supplied ViewModel.
    /// </summary>
    public LoginWindow(LoginViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        viewModel.RequestClose += OnRequestClose;
        viewModel.ValidationFailed += OnValidationFailed;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AnimationHelper.PlayStaggeredEntrance(BrandPanelContent, delayMs: 30, offsetX: -8, offsetY: 0, durationMs: 220);
        AnimationHelper.PlayStaggeredEntrance(FormHeaderHost, delayMs: 65, offsetX: 0, offsetY: 6, durationMs: 210);
        AnimationHelper.PlayStaggeredEntrance(FormContentHost, delayMs: 100, offsetX: 0, offsetY: 8, durationMs: 220);

        UpdateStrengthSegments(_viewModel.PasswordStrengthScore);
        FocusInitialField();
    }

    private void OnRequestClose(bool result)
    {
        if (_isClosing)
            return;

        _isClosing = true;
        AnimationHelper.PlayExitTransition(WindowSurfaceBorder, () =>
        {
            if (!IsVisible)
            {
                Close();
                return;
            }

            try
            {
                DialogResult = result;
            }
            catch (InvalidOperationException)
            {
                Close();
            }
        }, durationMs: 130);
    }

    private void OnValidationFailed()
    {
        if (_viewModel.HasError)
            AnimationHelper.PlayBannerReveal(ErrorBanner, durationMs: 180);

        AnimationHelper.PlayErrorShake(FormContentHost, durationMs: 240);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LoginViewModel.IsRecoveryMode):
                var offsetX = _viewModel.IsRecoveryMode ? 14.0 : -14.0;
                AnimationHelper.PlayDirectionalTransition(FormContentHost, offsetX: offsetX, offsetY: 0, fromOpacity: 0.0, durationMs: 200);
                AnimationHelper.PlayDirectionalTransition(FormHeaderHost, offsetX: offsetX * 0.5, offsetY: 0, fromOpacity: 0.35, durationMs: 190);
                AnimationHelper.PlayDirectionalTransition(WelcomeCardBorder, offsetX: 0, offsetY: 5, fromOpacity: 0.55, durationMs: 200);
                FocusActiveModeField();
                break;

            case nameof(LoginViewModel.HasInfo) when _viewModel.HasInfo:
                AnimationHelper.PlayBannerReveal(InfoBanner, durationMs: 180);
                break;

            case nameof(LoginViewModel.HasRecoveryFile) when _viewModel.HasRecoveryFile:
                AnimationHelper.PlayBannerReveal(RecoveryFileBanner, durationMs: 180);
                break;

            case nameof(LoginViewModel.IsDarkTheme):
                AnimationHelper.PlayMicroSwap(ThemeToggleIcon, fromAngle: -28, durationMs: 180);
                break;

            case nameof(LoginViewModel.IsPasswordVisible):
                AnimationHelper.PlayMicroSwap(SetupPasswordEyeIcon, fromAngle: 0, durationMs: 130);
                AnimationHelper.PlayMicroSwap(LoginPasswordEyeIcon, fromAngle: 0, durationMs: 130);
                break;

            case nameof(LoginViewModel.IsConfirmPasswordVisible):
                AnimationHelper.PlayMicroSwap(SetupConfirmEyeIcon, fromAngle: 0, durationMs: 130);
                break;

            case nameof(LoginViewModel.PasswordStrengthScore):
                UpdateStrengthSegments(_viewModel.PasswordStrengthScore);
                break;
        }
    }

    private void UpdateStrengthSegments(int score)
    {
        AnimationHelper.AnimateScaleX(StrengthFill1, score >= 1 ? 1.0 : 0.0);
        AnimationHelper.AnimateScaleX(StrengthFill2, score >= 2 ? 1.0 : 0.0);
        AnimationHelper.AnimateScaleX(StrengthFill3, score >= 3 ? 1.0 : 0.0);
        AnimationHelper.AnimateScaleX(StrengthFill4, score >= 4 ? 1.0 : 0.0);
    }

    private void FocusInitialField()
    {
        if (_viewModel.IsSetupMode)
        {
            SetupUsernameTextBox.Focus();
            return;
        }

        FocusLoginField();
    }

    private void FocusActiveModeField()
    {
        if (_viewModel.IsRecoveryMode)
        {
            if (string.IsNullOrWhiteSpace(_viewModel.Username))
                RecoveryUsernameTextBox.Focus();
            else
                RecoveryCodeTextBox.Focus();
            return;
        }

        FocusLoginField();
    }

    private void FocusLoginField()
    {
        if (string.IsNullOrWhiteSpace(_viewModel.Username))
        {
            LoginUsernameTextBox.Focus();
            return;
        }

        if (_viewModel.IsPasswordVisible)
            LoginPasswordTextBox.Focus();
        else
            LoginPasswordBox.Focus();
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
