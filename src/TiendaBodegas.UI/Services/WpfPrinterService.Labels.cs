using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.UI.Services;

public partial class WpfPrinterService
{
    /// <summary>
    /// Builds a standalone 80 mm thermal QR label <see cref="FlowDocument"/> for a product, dispatch, or custom code.
    /// </summary>
    public FlowDocument BuildQrLabelDocument(QrCodeArtifactDto artifact, string? businessName = null)
    {
        ArgumentNullException.ThrowIfNull(artifact);

        var settings = _settingsService?.GetSettings();
        var resolvedBusinessName = ResolveBusinessName(businessName, settings);

        var document = CreateThermalBaseDocument(fontSize: 10.0);

        document.Blocks.Add(CreateStoreHeaderParagraph(resolvedBusinessName, fontSize: 12.0));

        document.Blocks.Add(new Paragraph(new Run(artifact.Title))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 2, 0, 2)
        });

        if (!string.IsNullOrWhiteSpace(artifact.Subtitle))
        {
            document.Blocks.Add(new Paragraph(new Run(artifact.Subtitle))
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 9,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        var fallback = artifact.HasVerificationCode
            ? $"Cód. verificación: {artifact.VerificationCode}"
            : artifact.Payload;

        AppendThermalQrBlock(
            document,
            artifact.PngBytes,
            qrSizeDips: 124.0,
            callToAction: artifact.HasVerificationCode ? "CONFIRMACIÓN DE PEDIDO" : "ETIQUETA QR",
            instructionLine: "Apunte la cámara del celular o el lector hacia este cuadro:",
            fallbackLine: fallback);

        return document;
    }

    /// <summary>
    /// Builds an 80 mm thermal shelf-label <see cref="FlowDocument"/> rendering crisp 1D barcode bars
    /// (Code 128 or EAN-13), product title, sale price, and human-readable code.
    /// </summary>
    public FlowDocument BuildBarcodeLabelDocument(
        BarcodeArtifactDto artifact,
        string? businessName = null,
        int copies = 1)
    {
        ArgumentNullException.ThrowIfNull(artifact);

        var resolvedCopies = Math.Clamp(copies, 1, 30);

        var document = CreateThermalBaseDocument(fontSize: 10.0);

        var bitmap = DecodePngToBitmap(artifact.PngBytes);
        var barcodeWidthDips = ThermalPrintableWidthDips - ThermalPagePadding.Left - ThermalPagePadding.Right - 10.0;

        for (var copyIndex = 0; copyIndex < resolvedCopies; copyIndex++)
        {
            if (copyIndex > 0)
                document.Blocks.Add(CreateDividerParagraph());

            document.Blocks.Add(new Paragraph(new Run(artifact.Title))
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 2, 0, 2)
            });

            if (artifact.HasPrice)
            {
                document.Blocks.Add(new Paragraph(new Run(artifact.FormattedPrice))
                {
                    TextAlignment = TextAlignment.Center,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 3)
                });
            }

            var image = new Image
            {
                Source = bitmap,
                Width = barcodeWidthDips,
                Height = 68.0,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);

            var container = new Border
            {
                Background = Brushes.White,
                Padding = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = image
            };

            document.Blocks.Add(new BlockUIContainer(container)
            {
                Margin = new Thickness(0, 2, 0, 2)
            });

            document.Blocks.Add(new Paragraph(new Run(artifact.HumanReadableCode) { FontWeight = FontWeights.Bold })
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        return document;
    }
}
