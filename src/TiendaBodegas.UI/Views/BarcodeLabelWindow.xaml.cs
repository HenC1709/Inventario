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
    /// <summary>
    /// Initializes a new instance of <see cref="BarcodeLabelWindow"/>.
    /// </summary>
    public BarcodeLabelWindow(BarcodeLabelViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += Close;
        Loaded += (_, _) => AnimationHelper.PlayStaggeredEntrance(ModalCard, delayMs: 0, offsetX: 0, offsetY: 10, durationMs: 180);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void CodeInputTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is BarcodeLabelViewModel vm)
        {
            vm.GenerateBarcodeCommand.Execute(null);
            e.Handled = true;
        }
    }
}
