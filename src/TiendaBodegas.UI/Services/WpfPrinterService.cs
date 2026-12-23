using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Views;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// WPF implementation of <see cref="IPrinterService"/> formatting 80 mm thermal receipts via <see cref="FlowDocument"/>
/// and dispatching print jobs through <see cref="PrintDialog"/>.
/// </summary>
public partial class WpfPrinterService : IPrinterService
{
    /// <summary>
    /// Printable width in WPF DIPs (~73.5 mm usable area on standard 80 mm thermal rolls: 73.55 / 25.4 * 96 ≈ 278 DIPs).
    /// </summary>
    public const double ThermalPrintableWidthDips = 278.0;

    /// <summary>
    /// Thermal QR square dimension in WPF DIPs (~30.2 mm at 96 DIP/inch, matching 80 mm 203 DPI scan guidance).
    /// </summary>
    public const double ThermalQrSizeDips = 114.0;

    /// <summary>
    /// Minimal page padding in DIPs to maximize usable thermal print head width without clipping.
    /// </summary>
    public static readonly Thickness ThermalPagePadding = new(10, 12, 10, 14);

    private const string DefaultBusinessName = "Almacén Central";
    private static readonly FontFamily ThermalMonoFont = new("Cascadia Mono, Consolas, Segoe UI");
    private static readonly Brush ThermalMutedInk = CreateFrozenBrush(Color.FromRgb(0x44, 0x40, 0x3C));
    private static readonly Brush ThermalRuleInk = CreateFrozenBrush(Color.FromRgb(0x78, 0x71, 0x6C));
    private static readonly Brush ThermalAccentSurface = CreateFrozenBrush(Color.FromRgb(0xF5, 0xF4, 0xF0));
    private static readonly Brush ThermalQrBorderBrush = CreateFrozenBrush(Color.FromRgb(0xD6, 0xD3, 0xD1));

    private readonly ISettingsService? _settingsService;
    private readonly IQrCodeService? _qrCodeService;
    private readonly IPdfExportService? _pdfExportService;
    private readonly IDialogService? _dialogService;
    private readonly Func<Func<FlowDocument>, string, bool> _dispatchExecutor;

    /// <summary>
    /// Initializes a new instance of <see cref="WpfPrinterService"/> that opens a read-only 80 mm visual preview
    /// with PDF export and thermal print dispatch.
    /// </summary>
    [ActivatorUtilitiesConstructor]
    public WpfPrinterService(
        ISettingsService? settingsService = null,
        IQrCodeService? qrCodeService = null,
        IPdfExportService? pdfExportService = null,
        IDialogService? dialogService = null)
    {
        _settingsService = settingsService;
        _qrCodeService = qrCodeService;
        _pdfExportService = pdfExportService;
        _dialogService = dialogService;
        _dispatchExecutor = ShowPreviewAndOptionallyPrint;
    }

    /// <summary>
    /// Initializes a new instance of <see cref="WpfPrinterService"/> with a custom print dispatcher for unit testing.
    /// </summary>
    public WpfPrinterService(
        ISettingsService? settingsService,
        Func<FlowDocument, string, bool> printExecutor,
        IQrCodeService? qrCodeService = null,
        IPdfExportService? pdfExportService = null,
        IDialogService? dialogService = null)
    {
        ArgumentNullException.ThrowIfNull(printExecutor);
        _settingsService = settingsService;
        _qrCodeService = qrCodeService;
        _pdfExportService = pdfExportService;
        _dialogService = dialogService;
        _dispatchExecutor = (factory, description) => printExecutor(factory(), description);
    }

    /// <inheritdoc />
    public bool PrintMovementTicket(
        StockMovementDisplayDto movement,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(movement);
        var jobDescription = movement.MovementType == MovementType.Exit
            ? $"Ticket Venta V-{movement.Id:0000}"
            : $"Ticket Entrada C-{movement.Id:0000}";

        return _dispatchExecutor(() => BuildMovementTicketDocument(movement, businessName, currencyCode), jobDescription);
    }

    /// <inheritdoc />
    public bool PrintDispatchTicket(
        DispatchTicketDto ticket,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return _dispatchExecutor(
            () => BuildDispatchTicketDocument(ticket, businessName, currencyCode),
            $"Ticket Envío ENV-{ticket.DispatchId:0000}");
    }

    /// <inheritdoc />
    public bool PrintQrLabel(QrCodeArtifactDto artifact, string? businessName = null)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return _dispatchExecutor(
            () => BuildQrLabelDocument(artifact, businessName),
            $"Etiqueta QR {artifact.Title}");
    }

    /// <inheritdoc />
    public bool PrintBarcodeLabel(BarcodeArtifactDto artifact, string? businessName = null, int copies = 1)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return _dispatchExecutor(
            () => BuildBarcodeLabelDocument(artifact, businessName, copies),
            $"Etiqueta Barras {artifact.ProductSku}");
    }

    /// <inheritdoc />
    public bool PrintStoreCreditSettlementReceipt(
        StoreCreditSettlementReceiptDto receipt,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return _dispatchExecutor(
            () => BuildStoreCreditSettlementDocument(receipt, businessName, currencyCode),
            $"Comprobante Liquidación {receipt.CreditFolio}");
    }

    /// <inheritdoc />
    public bool PrintCashClosureTicket(
        CashClosureSummaryDto closure,
        string? businessName = null)
    {
        ArgumentNullException.ThrowIfNull(closure);
        return _dispatchExecutor(
            () => BuildCashClosureDocument(closure, businessName),
            $"Cierre de Caja {closure.FolioCode}");
    }

    private static string ResolveBusinessName(string? businessName, AppSettings? settings) =>
        string.IsNullOrWhiteSpace(businessName)
            ? (string.IsNullOrWhiteSpace(settings?.BusinessName) ? DefaultBusinessName : settings.BusinessName.Trim())
            : businessName.Trim();

    private bool ShowPreviewAndOptionallyPrint(Func<FlowDocument> documentFactory, string description)
    {
        var previewWindow = new ThermalTicketPreviewWindow(
            documentFactory,
            description,
            _pdfExportService,
            _dialogService,
            DefaultPrintWithDialog)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        previewWindow.ShowDialog();
        return previewWindow.WasPrinted;
    }

    private static bool DefaultPrintWithDialog(FlowDocument document, string description)
    {
        var printDialog = new PrintDialog();
        if (printDialog.ShowDialog() != true)
            return false;

        IDocumentPaginatorSource paginatorSource = document;
        printDialog.PrintDocument(paginatorSource.DocumentPaginator, description);
        return true;
    }
}
