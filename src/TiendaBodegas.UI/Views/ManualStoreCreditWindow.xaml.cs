using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog window for creating a standalone manual store credit account with entrance,
/// plan-change, validation-shake, and exit animations.
/// </summary>
public partial class ManualStoreCreditWindow : Window
{
    private readonly ManualStoreCreditFormViewModel _viewModel;
    private bool _isClosing;

    public ManualStoreCreditWindow(ManualStoreCreditFormViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.RequestClose += OnRequestClose;
        _viewModel.ValidationFailed += OnValidationFailed;
        _viewModel.PlanChanged += OnPlanChanged;
        Loaded += OnLoaded;
    }

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.RequestClose -= OnRequestClose;
        _viewModel.ValidationFailed -= OnValidationFailed;
        _viewModel.PlanChanged -= OnPlanChanged;
        DataContext = null;
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AnimationHelper.PlayScanResultReveal(ModalCard, durationMs: 220);
        AnimationHelper.PlayStaggeredEntrance(CustomerSectionCard, delayMs: 40, offsetX: 0, offsetY: 10, durationMs: 220);
        AnimationHelper.PlayStaggeredEntrance(TermsSectionCard, delayMs: 95, offsetX: 0, offsetY: 12, durationMs: 230);
        CustomerNameTextBox.Focus();
    }

    private void OnRequestClose(bool result)
    {
        if (_isClosing)
            return;

        _isClosing = true;
        AnimationHelper.PlayExitTransition(ModalCard, () =>
        {
            try
            {
                DialogResult = result;
            }
            catch (InvalidOperationException)
            {
                Close();
            }
        }, durationMs: 125);
    }

    private void OnValidationFailed()
    {
        if (_viewModel.HasGeneralError)
            AnimationHelper.PlayBannerReveal(ErrorBanner, durationMs: 170);

        AnimationHelper.PlayErrorShake(ModalCard, durationMs: 220);
    }

    private void OnPlanChanged()
    {
        AnimationHelper.PlayPulse(InstallmentPreviewCard, fromScale: 0.985, durationMs: 130);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }
}
