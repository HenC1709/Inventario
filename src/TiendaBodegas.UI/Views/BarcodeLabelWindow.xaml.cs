using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog for previewing, exporting (PNG and A4 PDF shelf sheets), and printing (80 mm thermal)
/// Code 128 and EAN-13 product barcode labels.
/// </summary>
public partial class BarcodeLabelWindow : Window
{
    private readonly BarcodeLabelViewModel _viewModel;

    /// <summary>
    /// Initializes a new instance of <see cref="BarcodeLabelWindow"/>.
    /// </summary>
    public BarcodeLabelWindow(BarcodeLabelViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.RequestClose += OnRequestClose;
        _viewModel.EditorModeChanged += OnEditorModeChanged;
        Loaded += OnLoaded;
    }

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.RequestClose -= OnRequestClose;
        _viewModel.EditorModeChanged -= OnEditorModeChanged;
        DataContext = null;
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        AnimationHelper.PlayScanResultReveal(ModalCard, durationMs: 220);

    private void OnRequestClose() => Close();

    private void OnEditorModeChanged(bool isComboMode)
    {
        FrameworkElement host = isComboMode ? ComboBuilderPanel : SingleLabelPanel;
        AnimationHelper.PlayDirectionalTransition(
            host,
            offsetX: isComboMode ? 16 : -16,
            offsetY: 0,
            fromOpacity: 0.25,
            durationMs: 180);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void CodeInputTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.GenerateBarcodeCommand.Execute(null);
            e.Handled = true;
        }
    }
}
