using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog for E6.4 barcode scanning (USB/Bluetooth HID reader, photo decoding, or guided manual input)
/// with instant sales registration, quick stock adjustments, and crisp reveal animations.
/// </summary>
public partial class BarcodeScannerWindow : Window
{
    private readonly BarcodeScannerViewModel _viewModel;

    /// <summary>
    /// Initializes a new instance of <see cref="BarcodeScannerWindow"/> bound to <paramref name="viewModel"/>.
    /// </summary>
    public BarcodeScannerWindow(BarcodeScannerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _viewModel.RequestClose += OnRequestClose;
        _viewModel.RequestInputFocus += FocusScanInput;
        _viewModel.ScanResultRevealed += OnScanResultRevealed;

        Loaded += (_, _) =>
        {
            AnimationHelper.PlayScanResultReveal(ModalCard, durationMs: 220);
            FocusScanInput();
        };
        Closed += (_, _) =>
        {
            _viewModel.RequestClose -= OnRequestClose;
            _viewModel.RequestInputFocus -= FocusScanInput;
            _viewModel.ScanResultRevealed -= OnScanResultRevealed;
        };
    }

    private void OnRequestClose() => Close();

    private void FocusScanInput()
    {
        ScanInputTextBox.Focus();
        ScanInputTextBox.SelectAll();
    }

    private void OnScanResultRevealed(bool isAlert)
    {
        AnimationHelper.PlayBannerReveal(StatusBanner, durationMs: 180);
        if (isAlert)
        {
            AnimationHelper.PlayScanResultReveal(ScanResultCard, durationMs: 220);
            AnimationHelper.PlayErrorShake(ScanResultCard, durationMs: 240);
        }
        else
        {
            AnimationHelper.PlayScanResultReveal(ScanResultCard, durationMs: 260);
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void ScanInputTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        _viewModel.ScanCodeCommand.Execute(null);
        ScanInputTextBox.SelectAll();
    }
}
