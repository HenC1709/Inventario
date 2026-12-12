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

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.RequestClose -= OnRequestClose;
        _viewModel.ValidationFailed -= OnValidationFailed;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.Dispose();
        DataContext = null;
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        BrandPanel.PlayEntranceAnimations();
        AnimationHelper.PlayStaggeredEntrance(FormHeaderHost, delayMs: 75, offsetX: 0, offsetY: 12, durationMs: 270);
        AnimationHelper.PlayStaggeredEntrance(FormContentHost, delayMs: 135, offsetX: 0, offsetY: 16, durationMs: 290);

        SetupForm.UpdateStrengthSegments(_viewModel.PasswordStrengthScore);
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
                var offsetX = _viewModel.IsRecoveryMode ? 24.0 : -24.0;
                AnimationHelper.PlayDirectionalTransition(FormContentHost, offsetX: offsetX, offsetY: 0, fromOpacity: 0.0, durationMs: 270);
                AnimationHelper.PlayDirectionalTransition(FormHeaderHost, offsetX: offsetX * 0.55, offsetY: 0, fromOpacity: 0.25, durationMs: 250);
                BrandPanel.PlayModeTransition();
                FocusActiveModeField();
                break;

            case nameof(LoginViewModel.HasInfo) when _viewModel.HasInfo:
                AnimationHelper.PlayBannerReveal(InfoBanner, durationMs: 180);
                break;

            case nameof(LoginViewModel.IsRecoveryKeyRevealMode) when _viewModel.IsRecoveryKeyRevealMode:
                AnimationHelper.PlayDirectionalTransition(FormContentHost, offsetX: 24.0, offsetY: 0, fromOpacity: 0.0, durationMs: 270);
                AnimationHelper.PlayDirectionalTransition(FormHeaderHost, offsetX: 13.0, offsetY: 0, fromOpacity: 0.25, durationMs: 250);
                RecoveryKeyReveal.PlayRevealAndFocus();
                break;

            case nameof(LoginViewModel.IsDarkTheme):
                AnimationHelper.PlayMicroSwap(ThemeToggleIcon, fromAngle: -160, durationMs: 320);
                BrandPanel.PlayThemePulse();
                break;

            case nameof(LoginViewModel.IsPasswordVisible):
                SetupForm.AnimatePasswordEyeToggle();
                SignInForm.AnimatePasswordEyeToggle();
                break;

            case nameof(LoginViewModel.IsConfirmPasswordVisible):
                SetupForm.AnimateConfirmEyeToggle();
                break;

            case nameof(LoginViewModel.PasswordStrengthScore):
                SetupForm.UpdateStrengthSegments(_viewModel.PasswordStrengthScore);
                break;
        }
    }

    private void FocusInitialField()
    {
        if (_viewModel.IsSetupMode)
        {
            SetupForm.FocusInitialField();
            return;
        }

        FocusLoginField();
    }

    private void FocusActiveModeField()
    {
        if (_viewModel.IsRecoveryMode)
        {
            RecoveryForm.FocusActiveField(!string.IsNullOrWhiteSpace(_viewModel.Username));
            return;
        }

        FocusLoginField();
    }

    private void FocusLoginField()
    {
        SignInForm.FocusActiveField(!string.IsNullOrWhiteSpace(_viewModel.Username), _viewModel.IsPasswordVisible);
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
