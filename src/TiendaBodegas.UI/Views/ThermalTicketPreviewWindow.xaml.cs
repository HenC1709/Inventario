using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Read-only modal preview window displaying any 80 mm thermal <see cref="FlowDocument"/>
/// with actions to export the exact receipt to an 80 mm PDF or dispatch it to a printer.
/// </summary>
public partial class ThermalTicketPreviewWindow : Window
{
    private readonly Func<FlowDocument> _documentFactory;
    private readonly string _jobDescription;
    private readonly IPdfExportService? _pdfExportService;
    private readonly IDialogService? _dialogService;
    private readonly Func<FlowDocument, string, bool> _printDispatcher;
    private bool _isClosing;

    /// <summary>Gets whether the user confirmed printing during this preview session.</summary>
    public bool WasPrinted { get; private set; }

    public ThermalTicketPreviewWindow(
        Func<FlowDocument> documentFactory,
        string jobDescription,
        IPdfExportService? pdfExportService,
        IDialogService? dialogService,
        Func<FlowDocument, string, bool> printDispatcher)
    {
        InitializeComponent();
        _documentFactory = documentFactory ?? throw new ArgumentNullException(nameof(documentFactory));
        _jobDescription = string.IsNullOrWhiteSpace(jobDescription) ? "Ticket 80 mm" : jobDescription.Trim();
        _pdfExportService = pdfExportService;
        _dialogService = dialogService;
        _printDispatcher = printDispatcher ?? throw new ArgumentNullException(nameof(printDispatcher));

        Title = $"Vista previa: {_jobDescription}";
        SubtitleTextBlock.Text = $"{_jobDescription} · Solo lectura";
        ExportPdfButton.IsEnabled = _pdfExportService != null && _dialogService != null;

        // Build a dedicated FlowDocument for read-only visual display.
        var previewDocument = _documentFactory();
        previewDocument.PageWidth = WpfPrinterService.ThermalPrintableWidthDips;
        previewDocument.ColumnWidth = WpfPrinterService.ThermalPrintableWidthDips;
        TicketViewer.Document = previewDocument;

        Loaded += OnLoaded;
    }

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnLoaded;
        TicketViewer.Document = null;
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AnimationHelper.PlayScanResultReveal(ModalCard, durationMs: 200);
        AnimationHelper.PlayStaggeredEntrance(ReceiptPaperHost, delayMs: 45, offsetX: 0, offsetY: -10, durationMs: 240);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void ExportPdfButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pdfExportService == null || _dialogService == null)
        {
            ShowStatus("La exportación a PDF no está disponible en esta sesión.", isError: true);
            return;
        }

        var suggestedName = $"{SanitizeFileName(_jobDescription)}_{DateTime.Now:yyyyMMdd_HHmm}.pdf";
        var path = _dialogService.ShowSaveFileDialog(suggestedName, "Documento PDF (*.pdf)|*.pdf");
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            // Render a fresh FlowDocument so the live preview viewer is never detached or mutated.
            var exportDoc = _documentFactory();
            var pngPages = WpfPrinterService.RenderFlowDocumentToPngPages(exportDoc);
            var pdfBytes = _pdfExportService.GenerateThermalReceiptPdf(pngPages, pageWidthMm: 80f);
            File.WriteAllBytes(path, pdfBytes);
            ShowStatus("Ticket 80 mm exportado a PDF correctamente.", isError: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowStatus($"No se pudo exportar el ticket a PDF: {ex.Message}", isError: true);
        }
    }

    private void PrintButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var printDoc = _documentFactory();
            if (_printDispatcher(printDoc, _jobDescription))
            {
                WasPrinted = true;
                CloseWithAnimation(dialogResult: true);
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"No se pudo iniciar la impresión: {ex.Message}", isError: true);
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) =>
        CloseWithAnimation(dialogResult: WasPrinted);

    private void CloseWithAnimation(bool dialogResult)
    {
        if (_isClosing)
            return;

        _isClosing = true;
        AnimationHelper.PlayExitTransition(ModalCard, () =>
        {
            try
            {
                DialogResult = dialogResult;
            }
            catch (InvalidOperationException)
            {
                Close();
            }
        }, durationMs: 120);
    }

    private void ShowStatus(string message, bool isError)
    {
        StatusTextBlock.Text = message;
        StatusBanner.Background = (Brush)FindResource(isError ? "DangerBgBrush" : "SuccessBgBrush");
        StatusBanner.BorderBrush = (Brush)FindResource(isError ? "DangerBorderBrush" : "SuccessBorderBrush");
        StatusTextBlock.Foreground = (Brush)FindResource(isError ? "DangerTextBrush" : "SuccessTextBrush");
        StatusBanner.Visibility = Visibility.Visible;
        AnimationHelper.PlayBannerReveal(StatusBanner, durationMs: 160);
    }

    internal static string SanitizeFileName(string rawName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(rawName.Length);
        foreach (var ch in rawName.Trim())
        {
            if (char.IsWhiteSpace(ch))
                builder.Append('_');
            else if (!invalid.Contains(ch))
                builder.Append(ch);
        }

        return builder.Length == 0 ? "Ticket_80mm" : builder.ToString();
    }
}
