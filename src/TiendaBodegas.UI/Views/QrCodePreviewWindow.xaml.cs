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
        viewModel.ArtifactGenerated += OnArtifactGenerated;
        Loaded += (_, _) =>
        {
            AnimationHelper.PlayScanResultReveal(ModalCard, durationMs: 220);
            if (viewModel.HasQrArtifact)
                AnimationHelper.PlayScanResultReveal(QrPreviewCard, durationMs: 260);
        };
        Closed += (_, _) =>
        {
            viewModel.RequestClose -= Close;
            viewModel.ArtifactGenerated -= OnArtifactGenerated;
        };
    }

    private void OnArtifactGenerated() =>
        AnimationHelper.PlayScanResultReveal(QrPreviewCard, durationMs: 250);

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }
}
