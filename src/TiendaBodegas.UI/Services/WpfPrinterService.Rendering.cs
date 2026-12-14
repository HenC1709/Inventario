using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TiendaBodegas.UI.Services;

public partial class WpfPrinterService
{
    /// <summary>
    /// Renders an 80 mm thermal <see cref="FlowDocument"/> into crisp PNG page images sized to the exact content height.
    /// </summary>
    internal static IReadOnlyList<byte[]> RenderFlowDocumentToPngPages(
        FlowDocument document,
        double dpi = 240.0)
    {
        ArgumentNullException.ThrowIfNull(document);

        const double maxStripHeightDips = 2200.0;
        document.PageWidth = ThermalPrintableWidthDips;
        document.PageHeight = maxStripHeightDips;
        document.ColumnWidth = ThermalPrintableWidthDips;
        document.ColumnGap = 0;

        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(ThermalPrintableWidthDips, maxStripHeightDips);
        paginator.ComputePageCount();

        var scale = dpi / 96.0;
        var pages = new List<byte[]>(Math.Max(1, paginator.PageCount));

        for (var i = 0; i < paginator.PageCount; i++)
        {
            using var page = paginator.GetPage(i);
            if (page == DocumentPage.Missing || page.Visual == null)
                continue;

            var contentHeight = page.ContentBox.IsEmpty
                ? page.Size.Height
                : Math.Min(page.Size.Height, Math.Ceiling(page.ContentBox.Bottom + ThermalPagePadding.Bottom));
            var renderWidthDips = Math.Max(1.0, page.Size.Width);
            var renderHeightDips = Math.Max(64.0, contentHeight);

            var pixelWidth = Math.Max(1, (int)Math.Ceiling(renderWidthDips * scale));
            var pixelHeight = Math.Max(1, (int)Math.Ceiling(renderHeightDips * scale));

            var drawingVisual = new DrawingVisual();
            using (var ctx = drawingVisual.RenderOpen())
            {
                ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, renderWidthDips, renderHeightDips));
                var brush = new VisualBrush(page.Visual)
                {
                    Stretch = Stretch.None,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top,
                    Viewbox = new Rect(0, 0, renderWidthDips, renderHeightDips),
                    ViewboxUnits = BrushMappingMode.Absolute
                };
                ctx.DrawRectangle(brush, null, new Rect(0, 0, renderWidthDips, renderHeightDips));
            }

            var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(drawingVisual);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            pages.Add(ms.ToArray());
        }

        return pages;
    }

    private static void AppendThermalQrBlock(
        FlowDocument document,
        byte[] pngBytes,
        double qrSizeDips,
        string callToAction,
        string instructionLine,
        string fallbackLine)
    {
        var bitmap = DecodePngToBitmap(pngBytes);
        var image = new Image
        {
            Source = bitmap,
            Width = qrSizeDips,
            Height = qrSizeDips,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);

        var container = new Border
        {
            Background = Brushes.White,
            BorderBrush = ThermalQrBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = image
        };

        document.Blocks.Add(new BlockUIContainer(container)
        {
            Margin = new Thickness(0, 6, 0, 5)
        });

        document.Blocks.Add(new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 8.5,
            LineHeight = 13.0,
            Foreground = ThermalMutedInk,
            Margin = new Thickness(0, 0, 0, 6),
            Inlines =
            {
                new Run(callToAction) { FontWeight = FontWeights.Bold, Foreground = Brushes.Black },
                new LineBreak(),
                new Run(instructionLine),
                new LineBreak(),
                new Run(fallbackLine) { FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black }
            }
        });
    }

    private static FlowDocument CreateThermalBaseDocument(double fontSize) => new()
    {
        PageWidth = ThermalPrintableWidthDips,
        PagePadding = ThermalPagePadding,
        ColumnWidth = ThermalPrintableWidthDips,
        ColumnGap = 0,
        FontFamily = ThermalMonoFont,
        FontSize = fontSize,
        Foreground = Brushes.Black,
        Background = Brushes.White
    };

    private static Paragraph CreateStoreHeaderParagraph(string businessName, double fontSize = 13.5) => new(new Run(businessName))
    {
        TextAlignment = TextAlignment.Center,
        FontSize = fontSize,
        FontWeight = FontWeights.ExtraBold,
        BorderBrush = Brushes.Black,
        BorderThickness = new Thickness(0, 0, 0, 1.5),
        Padding = new Thickness(0, 0, 0, 5),
        Margin = new Thickness(0, 0, 0, 6)
    };

    private static Paragraph CreateTotalHighlightParagraph(
        string text,
        TextAlignment alignment = TextAlignment.Right,
        double fontSize = 11.2,
        double bottomMargin = 6) => new(new Run(text))
    {
        TextAlignment = alignment,
        FontSize = fontSize,
        FontWeight = FontWeights.ExtraBold,
        Background = ThermalAccentSurface,
        BorderBrush = Brushes.Black,
        BorderThickness = new Thickness(0, 1.2, 0, 1.2),
        Padding = new Thickness(6, 5, 6, 5),
        Margin = new Thickness(0, 3, 0, bottomMargin)
    };

    private static Block CreateDividerParagraph()
    {
        var line = new System.Windows.Shapes.Line
        {
            X1 = 0,
            X2 = ThermalPrintableWidthDips - ThermalPagePadding.Left - ThermalPagePadding.Right,
            Y1 = 0.5,
            Y2 = 0.5,
            Stroke = ThermalRuleInk,
            StrokeThickness = 0.9,
            StrokeDashArray = new DoubleCollection { 3, 2.5 },
            SnapsToDevicePixels = true
        };

        return new BlockUIContainer(line)
        {
            Margin = new Thickness(0, 5, 0, 5)
        };
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static BitmapImage DecodePngToBitmap(byte[] pngBytes)
    {
        using var stream = new MemoryStream(pngBytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
