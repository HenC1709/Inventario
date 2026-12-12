using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Views;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// WPF implementation of <see cref="IPrinterService"/> formatting 80 mm thermal receipts via <see cref="FlowDocument"/>
/// and dispatching print jobs through <see cref="PrintDialog"/>.
/// </summary>
public class WpfPrinterService : IPrinterService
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

    /// <summary>
    /// Builds a single-column <see cref="FlowDocument"/> sized for 80 mm thermal paper without invoking any Windows dialog.
    /// </summary>
    /// <param name="movement">Enriched stock movement projection to render.</param>
    /// <param name="businessName">Optional store header name; falls back to persisted settings when omitted.</param>
    /// <param name="currencyCode">Optional ISO currency code; falls back to persisted settings when omitted.</param>
    public FlowDocument BuildMovementTicketDocument(
        StockMovementDisplayDto movement,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(movement);

        var settings = _settingsService?.GetSettings();
        var resolvedBusinessName = string.IsNullOrWhiteSpace(businessName)
            ? (string.IsNullOrWhiteSpace(settings?.BusinessName) ? DefaultBusinessName : settings.BusinessName.Trim())
            : businessName.Trim();

        var resolvedCurrency = CurrencyFormatter.NormalizeCurrencyCode(currencyCode ?? settings?.CurrencyCode);
        var formattedUnitPrice = CurrencyFormatter.Format(movement.UnitPrice, resolvedCurrency, includeCodePrefix: false);
        var formattedSubtotal = CurrencyFormatter.Format(movement.BaseSubtotalAmount, resolvedCurrency, includeCodePrefix: false);
        var formattedTotal = CurrencyFormatter.Format(movement.TotalAmount, resolvedCurrency, includeCodePrefix: false);

        var isExit = movement.MovementType == MovementType.Exit;
        var ticketHeader = isExit ? "COMPROBANTE DE VENTA" : "COMPROBANTE DE ENTRADA";
        var folioCode = isExit ? $"#V-{movement.Id:0000}" : $"#C-{movement.Id:0000}";

        var document = CreateThermalBaseDocument(fontSize: 10.2);

        document.Blocks.Add(CreateStoreHeaderParagraph(resolvedBusinessName));

        var headerParagraph = new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 9.2,
            LineHeight = 14.5,
            Foreground = ThermalMutedInk,
            Margin = new Thickness(0, 0, 0, 4),
            Inlines =
            {
                new Run(ticketHeader) { FontWeight = FontWeights.Bold, FontSize = 9.8, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Folio: {folioCode}") { FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Fecha: {movement.Date.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}")
            }
        };

        if (movement.HasActorGuid)
        {
            headerParagraph.Inlines.Add(new LineBreak());
            headerParagraph.Inlines.Add(new Run($"Atendió: {movement.ActorDisplayLabel}"));
        }

        if (isExit)
        {
            headerParagraph.Inlines.Add(new LineBreak());
            headerParagraph.Inlines.Add(new Run($"Medio pago: {movement.PaymentMethodLabel}") { FontWeight = FontWeights.SemiBold });

            if (movement.HasPaymentReference)
            {
                headerParagraph.Inlines.Add(new LineBreak());
                headerParagraph.Inlines.Add(new Run($"Ref.: {movement.PaymentReference}"));
            }

            if (movement.HasCustomerName)
            {
                headerParagraph.Inlines.Add(new LineBreak());
                headerParagraph.Inlines.Add(new Run($"Cliente: {movement.CustomerName}"));
            }
        }

        document.Blocks.Add(headerParagraph);

        document.Blocks.Add(CreateDividerParagraph());

        document.Blocks.Add(new Paragraph
        {
            Margin = new Thickness(0, 2, 0, 2),
            Inlines =
            {
                new Run(movement.ProductName) { FontWeight = FontWeights.Bold },
                new LineBreak(),
                new Run($"SKU: {movement.ProductSku} | Tipo: {movement.MovementTypeLabel}") { FontSize = 9.5 }
            }
        });

        var contentWidth = ThermalPrintableWidthDips - ThermalPagePadding.Left - ThermalPagePadding.Right;
        var lineTable = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 2, 0, 4)
        };
        lineTable.Columns.Add(new TableColumn { Width = new GridLength(contentWidth * 0.58) });
        lineTable.Columns.Add(new TableColumn { Width = new GridLength(contentWidth * 0.42) });

        var rowGroup = new TableRowGroup();
        var detailRow = new TableRow();
        detailRow.Cells.Add(new TableCell(new Paragraph(new Run($"{movement.Quantity} x {formattedUnitPrice}"))
        {
            Margin = new Thickness(0),
            FontSize = 10
        }));
        detailRow.Cells.Add(new TableCell(new Paragraph(new Run(movement.FeeAddedToCustomer ? formattedSubtotal : formattedTotal))
        {
            Margin = new Thickness(0),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Right
        }));
        rowGroup.Rows.Add(detailRow);

        if (isExit && movement.FeeAddedToCustomer && movement.CommissionAmount > 0m)
        {
            var feeRow = new TableRow();
            feeRow.Cells.Add(new TableCell(new Paragraph(new Run($"Recargo {movement.PaymentMethodLabel} ({movement.CommissionPercent.ToString("0.##", CultureInfo.InvariantCulture)}%)"))
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5
            }));
            feeRow.Cells.Add(new TableCell(new Paragraph(new Run($"+{CurrencyFormatter.Format(movement.CommissionAmount, resolvedCurrency, includeCodePrefix: false)}"))
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right
            }));
            rowGroup.Rows.Add(feeRow);
        }

        lineTable.RowGroups.Add(rowGroup);
        document.Blocks.Add(lineTable);

        if (!string.IsNullOrWhiteSpace(movement.Notes))
        {
            document.Blocks.Add(new Paragraph(new Run($"Obs.: {movement.Notes.Trim()}"))
            {
                FontSize = 9.5,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        document.Blocks.Add(CreateDividerParagraph());

        document.Blocks.Add(CreateTotalHighlightParagraph($"TOTAL: {formattedTotal}"));

        if (isExit && movement.PaymentMethod == PaymentMethodType.StoreCredit)
        {
            document.Blocks.Add(new Paragraph(new Run("Saldo registrado en Crédito propio (Cartera)"))
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        if (_qrCodeService != null)
        {
            var movementQr = _qrCodeService.CreateMovementTicketQr(movement);
            AppendThermalQrBlock(
                document,
                movementQr.PngBytes,
                qrSizeDips: 102.0,
                callToAction: "COMPROBANTE VERIFICABLE",
                instructionLine: "Apunte la cámara de su celular a este cuadro o muestre el código de abajo:",
                fallbackLine: $"Folio {folioCode} · Código: {movementQr.VerificationCode}");
        }

        document.Blocks.Add(new Paragraph(new Run("Documento generado localmente"))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 8.5,
            Margin = new Thickness(0)
        });

        return document;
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

    /// <summary>
    /// Builds a single-column 80 mm thermal <see cref="FlowDocument"/> for a product shipping/dispatch ticket.
    /// </summary>
    public FlowDocument BuildDispatchTicketDocument(
        DispatchTicketDto ticket,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var settings = _settingsService?.GetSettings();
        var resolvedBusinessName = string.IsNullOrWhiteSpace(businessName)
            ? (string.IsNullOrWhiteSpace(settings?.BusinessName) ? DefaultBusinessName : settings.BusinessName.Trim())
            : businessName.Trim();

        var resolvedCurrency = CurrencyFormatter.NormalizeCurrencyCode(currencyCode ?? settings?.CurrencyCode);
        var formattedUnitPrice = CurrencyFormatter.Format(ticket.UnitPrice, resolvedCurrency, includeCodePrefix: false);
        var formattedSubtotal = CurrencyFormatter.Format(ticket.ResolvedSubtotal, resolvedCurrency, includeCodePrefix: false);
        var formattedShippingFee = CurrencyFormatter.Format(ticket.ShippingFee, resolvedCurrency, includeCodePrefix: false);
        var formattedStoreCollectable = CurrencyFormatter.Format(ticket.StoreCollectableAmount, resolvedCurrency, includeCodePrefix: false);
        var folioCode = $"#ENV-{ticket.DispatchId:0000}";

        var document = CreateThermalBaseDocument(fontSize: 10.2);

        document.Blocks.Add(CreateStoreHeaderParagraph(resolvedBusinessName));

        document.Blocks.Add(new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 9.2,
            LineHeight = 14.5,
            Foreground = ThermalMutedInk,
            Margin = new Thickness(0, 0, 0, 4),
            Inlines =
            {
                new Run("TICKET DE ENVÍO") { FontWeight = FontWeights.Bold, FontSize = 9.8, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Folio: {folioCode}") { FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Fecha: {ticket.Date.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}"),
                new LineBreak(),
                new Run($"Despachó: {ticket.DispatchedBy}")
            }
        });

        document.Blocks.Add(CreateDividerParagraph());

        var destinationParagraph = new Paragraph
        {
            FontSize = 9.5,
            Margin = new Thickness(0, 2, 0, 2),
            Inlines =
            {
                new Run("Modalidad: ") { FontWeight = FontWeights.Bold },
                new Run(ticket.PaymentMethodLabel),
                new LineBreak(),
                new Run("Destinatario: ") { FontWeight = FontWeights.Bold },
                new Run(ticket.RecipientName),
                new LineBreak(),
                new Run("Destino: ") { FontWeight = FontWeights.Bold },
                new Run(ticket.DestinationAddress)
            }
        };

        if (string.Equals(ticket.PaymentMethodLabel, "Contra entrega", StringComparison.OrdinalIgnoreCase))
        {
            destinationParagraph.Inlines.Add(new LineBreak());
            destinationParagraph.Inlines.Add(new Run("Cobro: ") { FontWeight = FontWeights.Bold });
            destinationParagraph.Inlines.Add(new Run("Solo efectivo al entregar"));
        }

        if (!string.IsNullOrWhiteSpace(ticket.OriginChannel))
        {
            destinationParagraph.Inlines.Add(new LineBreak());
            destinationParagraph.Inlines.Add(new Run("Canal: ") { FontWeight = FontWeights.Bold });
            destinationParagraph.Inlines.Add(new Run(ticket.OriginChannel));
        }

        if (!string.IsNullOrWhiteSpace(ticket.PaymentPlatform))
        {
            destinationParagraph.Inlines.Add(new LineBreak());
            destinationParagraph.Inlines.Add(new Run("Medio pago: ") { FontWeight = FontWeights.Bold });
            destinationParagraph.Inlines.Add(new Run(ticket.PaymentPlatform));
        }
        else if (!string.IsNullOrWhiteSpace(ticket.SalePaymentMethodLabel)
            && !string.Equals(ticket.SalePaymentMethodLabel, ticket.PaymentMethodLabel, StringComparison.OrdinalIgnoreCase))
        {
            destinationParagraph.Inlines.Add(new LineBreak());
            destinationParagraph.Inlines.Add(new Run("Medio pago: ") { FontWeight = FontWeights.Bold });
            destinationParagraph.Inlines.Add(new Run(ticket.SalePaymentMethodLabel));
        }

        if (!string.IsNullOrWhiteSpace(ticket.CourierName))
        {
            destinationParagraph.Inlines.Add(new LineBreak());
            destinationParagraph.Inlines.Add(new Run("Repartidor: ") { FontWeight = FontWeights.Bold });
            destinationParagraph.Inlines.Add(new Run(ticket.CourierName));
        }

        if (ticket.ShippingPaidByCustomerOnDelivery)
        {
            destinationParagraph.Inlines.Add(new LineBreak());
            destinationParagraph.Inlines.Add(new Run("Domicilio: ") { FontWeight = FontWeights.Bold });
            destinationParagraph.Inlines.Add(new Run("Lo paga el cliente al recibir"));
        }

        if (ticket.DistanceKm > 0m || ticket.EstimatedMinutes > 0)
        {
            destinationParagraph.Inlines.Add(new LineBreak());
            destinationParagraph.Inlines.Add(new Run("Ruta: ") { FontWeight = FontWeights.Bold });
            destinationParagraph.Inlines.Add(new Run($"{ticket.DistanceKm:0.##} km · {ticket.EstimatedMinutes} min"));
        }

        if (!string.IsNullOrWhiteSpace(ticket.ReferenceCode))
        {
            destinationParagraph.Inlines.Add(new LineBreak());
            destinationParagraph.Inlines.Add(new Run("Referencia: ") { FontWeight = FontWeights.Bold });
            destinationParagraph.Inlines.Add(new Run(ticket.ReferenceCode));
        }

        document.Blocks.Add(destinationParagraph);
        document.Blocks.Add(CreateDividerParagraph());

        document.Blocks.Add(new Paragraph
        {
            Margin = new Thickness(0, 2, 0, 2),
            Inlines =
            {
                new Run(ticket.ProductName) { FontWeight = FontWeights.Bold },
                new LineBreak(),
                new Run($"SKU: {ticket.ProductSku} | Cantidad: {ticket.Quantity} u.") { FontSize = 9.5 }
            }
        });

        var contentWidth = ThermalPrintableWidthDips - ThermalPagePadding.Left - ThermalPagePadding.Right;
        var lineTable = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 2, 0, 4)
        };
        lineTable.Columns.Add(new TableColumn { Width = new GridLength(contentWidth * 0.58) });
        lineTable.Columns.Add(new TableColumn { Width = new GridLength(contentWidth * 0.42) });

        var rowGroup = new TableRowGroup();
        var detailRow = new TableRow();
        detailRow.Cells.Add(new TableCell(new Paragraph(new Run($"{ticket.Quantity} x {formattedUnitPrice}"))
        {
            Margin = new Thickness(0),
            FontSize = 10
        }));
        detailRow.Cells.Add(new TableCell(new Paragraph(new Run(formattedSubtotal))
        {
            Margin = new Thickness(0),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Right
        }));
        rowGroup.Rows.Add(detailRow);

        if (ticket.ShippingFee > 0m && !ticket.ShippingPaidByCustomerOnDelivery)
        {
            var feeRow = new TableRow();
            feeRow.Cells.Add(new TableCell(new Paragraph(new Run("Tarifa de envío"))
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5
            }));
            feeRow.Cells.Add(new TableCell(new Paragraph(new Run(formattedShippingFee))
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right
            }));
            rowGroup.Rows.Add(feeRow);
        }

        if (ticket.FeeAddedToCustomer && ticket.CommissionAmount > 0m)
        {
            var providerLabel = string.IsNullOrWhiteSpace(ticket.SalePaymentMethodLabel)
                ? ticket.PaymentMethodLabel
                : ticket.SalePaymentMethodLabel;
            var surchargeRow = new TableRow();
            surchargeRow.Cells.Add(new TableCell(new Paragraph(new Run($"Recargo {providerLabel} ({ticket.CommissionPercent.ToString("0.##", CultureInfo.InvariantCulture)}%)"))
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5
            }));
            surchargeRow.Cells.Add(new TableCell(new Paragraph(new Run($"+{CurrencyFormatter.Format(ticket.CommissionAmount, resolvedCurrency, includeCodePrefix: false)}"))
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right
            }));
            rowGroup.Rows.Add(surchargeRow);
        }

        lineTable.RowGroups.Add(rowGroup);
        document.Blocks.Add(lineTable);

        if (!string.IsNullOrWhiteSpace(ticket.Notes))
        {
            document.Blocks.Add(new Paragraph(new Run($"Obs.: {ticket.Notes.Trim()}"))
            {
                FontSize = 9.5,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        document.Blocks.Add(CreateDividerParagraph());

        var totalCaption = ticket.ShippingPaidByCustomerOnDelivery
            ? $"COBRAR PRODUCTOS: {formattedStoreCollectable}"
            : $"VALOR ENVÍO: {formattedStoreCollectable}";

        document.Blocks.Add(CreateTotalHighlightParagraph(
            totalCaption,
            bottomMargin: ticket.ShippingPaidByCustomerOnDelivery && ticket.ShippingFee > 0m ? 3 : 8));

        if (ticket.ShippingPaidByCustomerOnDelivery && ticket.ShippingFee > 0m)
        {
            document.Blocks.Add(new Paragraph(new Run($"Domicilio ref. (paga al repartidor): {formattedShippingFee}"))
            {
                TextAlignment = TextAlignment.Right,
                FontSize = 9,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        if (_qrCodeService != null)
        {
            var dispatchQr = _qrCodeService.CreateDispatchConfirmationQr(ticket);
            AppendThermalQrBlock(
                document,
                dispatchQr.PngBytes,
                qrSizeDips: ThermalQrSizeDips,
                callToAction: "CONFIRMACIÓN DE ENTREGA",
                instructionLine: "Apunte la cámara del celular a este cuadro o dicte el código al recibir:",
                fallbackLine: $"Folio {folioCode} · Código: {dispatchQr.VerificationCode}");
        }

        document.Blocks.Add(new Paragraph(new Run("Recibido conforme: ________________"))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 9,
            Margin = new Thickness(0, 4, 0, 6)
        });

        document.Blocks.Add(new Paragraph(new Run("Documento de envío generado localmente"))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 8.5,
            Margin = new Thickness(0)
        });

        return document;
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

    /// <summary>
    /// Builds a standalone 80 mm thermal QR label <see cref="FlowDocument"/> for a product, dispatch, or custom code.
    /// </summary>
    public FlowDocument BuildQrLabelDocument(QrCodeArtifactDto artifact, string? businessName = null)
    {
        ArgumentNullException.ThrowIfNull(artifact);

        var settings = _settingsService?.GetSettings();
        var resolvedBusinessName = string.IsNullOrWhiteSpace(businessName)
            ? (string.IsNullOrWhiteSpace(settings?.BusinessName) ? DefaultBusinessName : settings.BusinessName.Trim())
            : businessName.Trim();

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

    /// <inheritdoc />
    public bool PrintQrLabel(QrCodeArtifactDto artifact, string? businessName = null)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return _dispatchExecutor(
            () => BuildQrLabelDocument(artifact, businessName),
            $"Etiqueta QR {artifact.Title}");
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
        var settings = _settingsService?.GetSettings();
        var resolvedBusinessName = string.IsNullOrWhiteSpace(businessName)
            ? (string.IsNullOrWhiteSpace(settings?.BusinessName) ? DefaultBusinessName : settings.BusinessName.Trim())
            : businessName.Trim();

        var document = CreateThermalBaseDocument(fontSize: 10.0);

        var bitmap = DecodePngToBitmap(artifact.PngBytes);
        var barcodeWidthDips = ThermalPrintableWidthDips - ThermalPagePadding.Left - ThermalPagePadding.Right - 10.0;

        for (var copyIndex = 0; copyIndex < resolvedCopies; copyIndex++)
        {
            if (copyIndex > 0)
                document.Blocks.Add(CreateDividerParagraph());

            document.Blocks.Add(new Paragraph(new Run(resolvedBusinessName.ToUpperInvariant()))
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 1)
            });

            document.Blocks.Add(new Paragraph(new Run(artifact.Title))
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 1, 0, 2)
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

            var footerParagraph = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 0, 4),
                Inlines =
                {
                    new Run(artifact.HumanReadableCode) { FontWeight = FontWeights.Bold }
                }
            };

            var metaParts = new List<string> { artifact.SymbologyLabel };
            if (!string.IsNullOrWhiteSpace(artifact.ProductSku)
                && !string.Equals(artifact.ProductSku, artifact.EncodedValue, StringComparison.OrdinalIgnoreCase))
            {
                metaParts.Add($"SKU: {artifact.ProductSku}");
            }

            footerParagraph.Inlines.Add(new LineBreak());
            footerParagraph.Inlines.Add(new Run(string.Join(" · ", metaParts)) { FontSize = 8.5 });

            document.Blocks.Add(footerParagraph);
        }

        return document;
    }

    /// <inheritdoc />
    public bool PrintBarcodeLabel(BarcodeArtifactDto artifact, string? businessName = null, int copies = 1)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return _dispatchExecutor(
            () => BuildBarcodeLabelDocument(artifact, businessName, copies),
            $"Etiqueta Barras {artifact.ProductSku}");
    }

    /// <summary>
    /// Builds a single-column 80 mm thermal <see cref="FlowDocument"/> for a definitive store credit settlement receipt.
    /// </summary>
    public FlowDocument BuildStoreCreditSettlementDocument(
        StoreCreditSettlementReceiptDto receipt,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        var settings = _settingsService?.GetSettings();
        var resolvedBusinessName = string.IsNullOrWhiteSpace(businessName)
            ? (string.IsNullOrWhiteSpace(settings?.BusinessName) ? DefaultBusinessName : settings.BusinessName.Trim())
            : businessName.Trim();

        var resolvedCurrency = CurrencyFormatter.NormalizeCurrencyCode(
            !string.IsNullOrWhiteSpace(currencyCode)
                ? currencyCode
                : (!string.IsNullOrWhiteSpace(receipt.CurrencyCode) ? receipt.CurrencyCode : settings?.CurrencyCode));

        var formattedOriginal = CurrencyFormatter.Format(receipt.OriginalAmount, resolvedCurrency, includeCodePrefix: false);
        var formattedPrevious = CurrencyFormatter.Format(receipt.PreviousPaymentsTotal, resolvedCurrency, includeCodePrefix: false);
        var formattedLast = CurrencyFormatter.Format(receipt.LastPaymentAmount, resolvedCurrency, includeCodePrefix: false);
        var formattedTotalPaid = CurrencyFormatter.Format(receipt.TotalPaid, resolvedCurrency, includeCodePrefix: false);
        var formattedRemaining = CurrencyFormatter.Format(receipt.RemainingBalance, resolvedCurrency, includeCodePrefix: false);

        var document = CreateThermalBaseDocument(fontSize: 10.2);

        document.Blocks.Add(CreateStoreHeaderParagraph(resolvedBusinessName));

        var headerParagraph = new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 9.2,
            LineHeight = 14.5,
            Foreground = ThermalMutedInk,
            Margin = new Thickness(0, 0, 0, 4),
            Inlines =
            {
                new Run("COMPROBANTE DE LIQUIDACIÓN") { FontWeight = FontWeights.Bold, FontSize = 9.8, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Comprobante: {receipt.ReceiptCode}") { FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Operación: {receipt.OperationId}") { FontSize = 8.4 },
                new LineBreak(),
                new Run($"Crédito: {receipt.CreditFolio} · Estado: {receipt.CreditStatusLabel}") { FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Fecha: {receipt.SettledAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}"),
                new LineBreak(),
                new Run($"Responsable: {receipt.ResponsibleDisplay}")
            }
        };
        document.Blocks.Add(headerParagraph);
        document.Blocks.Add(CreateDividerParagraph());

        var customerParagraph = new Paragraph
        {
            FontSize = 9.5,
            Margin = new Thickness(0, 2, 0, 4),
            Inlines =
            {
                new Run($"Cliente: {receipt.CustomerName}") { FontWeight = FontWeights.Bold }
            }
        };
        if (!string.IsNullOrWhiteSpace(receipt.CustomerDocument))
        {
            customerParagraph.Inlines.Add(new LineBreak());
            customerParagraph.Inlines.Add(new Run($"Documento: {receipt.CustomerDocument}"));
        }
        if (!string.IsNullOrWhiteSpace(receipt.CustomerPhone))
        {
            customerParagraph.Inlines.Add(new LineBreak());
            customerParagraph.Inlines.Add(new Run($"Teléfono: {receipt.CustomerPhone}"));
        }
        if (!string.IsNullOrWhiteSpace(receipt.ProductSummary))
        {
            customerParagraph.Inlines.Add(new LineBreak());
            customerParagraph.Inlines.Add(new Run($"Concepto: {receipt.ProductSummary}"));
        }
        customerParagraph.Inlines.Add(new LineBreak());
        customerParagraph.Inlines.Add(new Run($"Método de pago: {receipt.PaymentMethodLabel}") { FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrWhiteSpace(receipt.PaymentReference))
        {
            customerParagraph.Inlines.Add(new LineBreak());
            customerParagraph.Inlines.Add(new Run($"Referencia: {receipt.PaymentReference}"));
        }
        document.Blocks.Add(customerParagraph);
        document.Blocks.Add(CreateDividerParagraph());

        var contentWidth = ThermalPrintableWidthDips - ThermalPagePadding.Left - ThermalPagePadding.Right;
        var summaryTable = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 2, 0, 4)
        };
        summaryTable.Columns.Add(new TableColumn { Width = new GridLength(contentWidth * 0.58) });
        summaryTable.Columns.Add(new TableColumn { Width = new GridLength(contentWidth * 0.42) });

        var rowGroup = new TableRowGroup();
        AddSummaryRow(rowGroup, "Importe original", formattedOriginal);
        AddSummaryRow(rowGroup, "Abonos anteriores", formattedPrevious);
        AddSummaryRow(rowGroup, "Último abono", formattedLast);
        if (receipt.HasExcess)
        {
            var excessLabel = receipt.OverpaymentMode == OverpaymentHandlingMode.CreditBalance
                ? "Saldo a favor"
                : "Cambio devuelto";
            AddSummaryRow(rowGroup, excessLabel, CurrencyFormatter.Format(receipt.ExcessAmount, resolvedCurrency, includeCodePrefix: false));
        }
        AddSummaryRow(rowGroup, "Total pagado", formattedTotalPaid, bold: true);
        AddSummaryRow(rowGroup, "Saldo pendiente", formattedRemaining, bold: true);

        summaryTable.RowGroups.Add(rowGroup);
        document.Blocks.Add(summaryTable);
        document.Blocks.Add(CreateDividerParagraph());

        document.Blocks.Add(CreateTotalHighlightParagraph(
            $"ESTADO: {receipt.CreditStatusLabel.ToUpperInvariant()}",
            alignment: TextAlignment.Center,
            fontSize: 10.5,
            bottomMargin: 6));

        if (_qrCodeService != null && !string.IsNullOrWhiteSpace(receipt.QrPayload))
        {
            var qrArtifact = _qrCodeService.CreateStoreCreditSettlementQr(receipt);
            AppendThermalQrBlock(
                document,
                qrArtifact.PngBytes,
                qrSizeDips: 102.0,
                callToAction: "LIQUIDACIÓN VERIFICABLE",
                instructionLine: "Escanee este código QR o digite el código de verificación en StockFlow:",
                fallbackLine: $"{receipt.ReceiptCode} · Código: {qrArtifact.VerificationCode}");
        }
        else if (!string.IsNullOrWhiteSpace(receipt.VerificationCode))
        {
            document.Blocks.Add(new Paragraph(new Run($"Código verificación: {receipt.VerificationCode}"))
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 4)
            });
        }

        document.Blocks.Add(new Paragraph(new Run("Paz y salvo generado localmente"))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 8.5,
            Margin = new Thickness(0)
        });

        return document;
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

    private static void AddSummaryRow(TableRowGroup group, string label, string value, bool bold = false)
    {
        var row = new TableRow();
        row.Cells.Add(new TableCell(new Paragraph(new Run(label))
        {
            Margin = new Thickness(0, 1.5, 0, 1.5),
            FontSize = 9.5,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal
        }));
        row.Cells.Add(new TableCell(new Paragraph(new Run(value))
        {
            Margin = new Thickness(0, 1.5, 0, 1.5),
            FontSize = 9.5,
            FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
            TextAlignment = TextAlignment.Right
        }));
        group.Rows.Add(row);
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
