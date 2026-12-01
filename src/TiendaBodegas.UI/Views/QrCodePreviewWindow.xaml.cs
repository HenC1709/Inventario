using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog displaying a scannable QR preview, optional custom QR generator inputs,
/// and PNG save / 80 mm thermal label print actions.
/// </summary>
public partial class QrCodePreviewWindow : Window
{
    /// <summary>
    /// Initializes a new instance of <see cref="QrCodePreviewWindow"/>.
    /// </summary>
    public QrCodePreviewWindow(QrCodePreviewViewModel viewModel)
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
}
