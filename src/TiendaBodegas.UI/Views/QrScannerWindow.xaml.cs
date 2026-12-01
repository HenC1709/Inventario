using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog for scanning and verifying QR codes (USB/Bluetooth scanner, image file, or 6-character fallback code).
/// </summary>
public partial class QrScannerWindow : Window
{
    private readonly QrScannerViewModel _viewModel;

    /// <summary>
    /// Initializes a new instance of <see cref="QrScannerWindow"/> bound to <paramref name="viewModel"/>.
    /// </summary>
    public QrScannerWindow(QrScannerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _viewModel.RequestClose += OnRequestClose;
        _viewModel.RequestInputFocus += FocusScanInput;

        Loaded += (_, _) =>
        {
            AnimationHelper.PlayStaggeredEntrance(ModalCard, delayMs: 0, offsetX: 0, offsetY: 10, durationMs: 180);
            FocusScanInput();
        };
        Closed += (_, _) =>
        {
            _viewModel.RequestClose -= OnRequestClose;
            _viewModel.RequestInputFocus -= FocusScanInput;
        };
    }

    private void OnRequestClose() => Close();

    private void FocusScanInput()
    {
        ScanInputTextBox.Focus();
        ScanInputTextBox.SelectAll();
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
        _viewModel.ScanTextCommand.Execute(null);
        ScanInputTextBox.SelectAll();
    }
}
