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
    public static readonly Thickness ThermalPagePadding = new(8, 10, 8, 12);

    private const string DefaultBusinessName = "Almacén Central";
    private const string DividerLine = "----------------------------------------";

    private readonly ISettingsService? _settingsService;
    private readonly IQrCodeService? _qrCodeService;
    private readonly Func<FlowDocument, string, bool> _printExecutor;

    /// <summary>
    /// Initializes a new instance of <see cref="WpfPrinterService"/> using the Windows <see cref="PrintDialog"/>.
    /// </summary>
    [ActivatorUtilitiesConstructor]
    public WpfPrinterService(ISettingsService? settingsService = null, IQrCodeService? qrCodeService = null)
        : this(settingsService, DefaultPrintWithDialog, qrCodeService)
    {
    }

    /// <summary>
    /// Initializes a new instance of <see cref="WpfPrinterService"/> with a custom print dispatcher for unit testing.
    /// </summary>
    public WpfPrinterService(
        ISettingsService? settingsService,
        Func<FlowDocument, string, bool> printExecutor,
        IQrCodeService? qrCodeService = null)
    {
        ArgumentNullException.ThrowIfNull(printExecutor);
        _settingsService = settingsService;
        _qrCodeService = qrCodeService;
        _printExecutor = printExecutor;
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
        var formattedUnitPrice = CurrencyFormatter.Format(movement.UnitPrice, resolvedCurrency);
        var formattedSubtotal = CurrencyFormatter.Format(movement.BaseSubtotalAmount, resolvedCurrency);
        var formattedTotal = CurrencyFormatter.Format(movement.TotalAmount, resolvedCurrency);

        var isExit = movement.MovementType == MovementType.Exit;
        var ticketHeader = isExit ? "COMPROBANTE DE VENTA" : "COMPROBANTE DE ENTRADA";
        var folioCode = isExit ? $"#V-{movement.Id:0000}" : $"#C-{movement.Id:0000}";

        var document = new FlowDocument
        {
            PageWidth = ThermalPrintableWidthDips,
            PagePadding = ThermalPagePadding,
            ColumnWidth = ThermalPrintableWidthDips,
            ColumnGap = 0,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 10.5,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };

        document.Blocks.Add(new Paragraph(new Run(resolvedBusinessName))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 2)
        });

        var headerParagraph = new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 9.5,
            Margin = new Thickness(0, 0, 0, 4),
            Inlines =
            {
                new Run(ticketHeader) { FontWeight = FontWeights.SemiBold },
                new LineBreak(),
                new Run($"Folio: {folioCode}"),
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
            feeRow.Cells.Add(new TableCell(new Paragraph(new Run($"Recargo {movement.PaymentMethodLabel} ({movement.CommissionPercent:0.##}%)"))
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5
            }));
            feeRow.Cells.Add(new TableCell(new Paragraph(new Run($"+{CurrencyFormatter.Format(movement.CommissionAmount, resolvedCurrency)}"))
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

        document.Blocks.Add(new Paragraph(new Run($"TOTAL ({resolvedCurrency}): {formattedTotal}"))
        {
            TextAlignment = TextAlignment.Right,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 2, 0, 6)
        });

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
        var document = BuildMovementTicketDocument(movement, businessName, currencyCode);
        var jobDescription = movement.MovementType == MovementType.Exit
            ? $"Ticket Venta V-{movement.Id:0000}"
            : $"Ticket Entrada C-{movement.Id:0000}";

        return _printExecutor(document, jobDescription);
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
        var formattedUnitPrice = CurrencyFormatter.Format(ticket.UnitPrice, resolvedCurrency);
        var formattedSubtotal = CurrencyFormatter.Format(ticket.ResolvedSubtotal, resolvedCurrency);
        var formattedShippingFee = CurrencyFormatter.Format(ticket.ShippingFee, resolvedCurrency);
        var formattedStoreCollectable = CurrencyFormatter.Format(ticket.StoreCollectableAmount, resolvedCurrency);
        var folioCode = $"#ENV-{ticket.MovementId:0000}";

        var document = new FlowDocument
        {
            PageWidth = ThermalPrintableWidthDips,
            PagePadding = ThermalPagePadding,
            ColumnWidth = ThermalPrintableWidthDips,
            ColumnGap = 0,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 10.5,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };

        document.Blocks.Add(new Paragraph(new Run(resolvedBusinessName))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 2)
        });

        document.Blocks.Add(new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 9.5,
            Margin = new Thickness(0, 0, 0, 4),
            Inlines =
            {
                new Run("TICKET DE ENVÍO") { FontWeight = FontWeights.Bold },
                new LineBreak(),
                new Run($"Folio: {folioCode}"),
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
            surchargeRow.Cells.Add(new TableCell(new Paragraph(new Run($"Recargo {providerLabel} ({ticket.CommissionPercent:0.##}%)"))
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5
            }));
            surchargeRow.Cells.Add(new TableCell(new Paragraph(new Run($"+{CurrencyFormatter.Format(ticket.CommissionAmount, resolvedCurrency)}"))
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
            ? $"COBRAR PRODUCTOS ({resolvedCurrency}): {formattedStoreCollectable}"
            : $"VALOR ENVÍO ({resolvedCurrency}): {formattedStoreCollectable}";

        document.Blocks.Add(new Paragraph(new Run(totalCaption))
        {
            TextAlignment = TextAlignment.Right,
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 2, 0, ticket.ShippingPaidByCustomerOnDelivery && ticket.ShippingFee > 0m ? 2 : 8)
        });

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
        var document = BuildDispatchTicketDocument(ticket, businessName, currencyCode);
        return _printExecutor(document, $"Ticket Envío ENV-{ticket.MovementId:0000}");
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

        var document = new FlowDocument
        {
            PageWidth = ThermalPrintableWidthDips,
            PagePadding = ThermalPagePadding,
            ColumnWidth = ThermalPrintableWidthDips,
            ColumnGap = 0,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 10,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };

        document.Blocks.Add(new Paragraph(new Run(resolvedBusinessName))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 2)
        });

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
        var document = BuildQrLabelDocument(artifact, businessName);
        return _printExecutor(document, $"Etiqueta QR {artifact.Title}");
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

        var document = new FlowDocument
        {
            PageWidth = ThermalPrintableWidthDips,
            PagePadding = ThermalPagePadding,
            ColumnWidth = ThermalPrintableWidthDips,
            ColumnGap = 0,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 10,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };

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
        var document = BuildBarcodeLabelDocument(artifact, businessName, copies);
        return _printExecutor(document, $"Etiqueta Barras {artifact.ProductSku}");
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

        var formattedOriginal = CurrencyFormatter.Format(receipt.OriginalAmount, resolvedCurrency);
        var formattedPrevious = CurrencyFormatter.Format(receipt.PreviousPaymentsTotal, resolvedCurrency);
        var formattedLast = CurrencyFormatter.Format(receipt.LastPaymentAmount, resolvedCurrency);
        var formattedTotalPaid = CurrencyFormatter.Format(receipt.TotalPaid, resolvedCurrency);
        var formattedRemaining = CurrencyFormatter.Format(receipt.RemainingBalance, resolvedCurrency);

        var document = new FlowDocument
        {
            PageWidth = ThermalPrintableWidthDips,
            PagePadding = ThermalPagePadding,
            ColumnWidth = ThermalPrintableWidthDips,
            ColumnGap = 0,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 10.5,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };

        document.Blocks.Add(new Paragraph(new Run(resolvedBusinessName))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 2)
        });

        var headerParagraph = new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 9.5,
            Margin = new Thickness(0, 0, 0, 4),
            Inlines =
            {
                new Run("COMPROBANTE DE LIQUIDACIÓN") { FontWeight = FontWeights.Bold },
                new LineBreak(),
                new Run($"Comprobante: {receipt.ReceiptCode}"),
                new LineBreak(),
                new Run($"Operación: {receipt.OperationId}") { FontSize = 8.5 },
                new LineBreak(),
                new Run($"Crédito: {receipt.CreditFolio} · Estado: {receipt.CreditStatusLabel}") { FontWeight = FontWeights.SemiBold },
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
            AddSummaryRow(rowGroup, excessLabel, CurrencyFormatter.Format(receipt.ExcessAmount, resolvedCurrency));
        }
        AddSummaryRow(rowGroup, "Total pagado", formattedTotalPaid, bold: true);
        AddSummaryRow(rowGroup, "Saldo pendiente", formattedRemaining, bold: true);

        summaryTable.RowGroups.Add(rowGroup);
        document.Blocks.Add(summaryTable);
        document.Blocks.Add(CreateDividerParagraph());

        document.Blocks.Add(new Paragraph(new Run($"ESTADO: {receipt.CreditStatusLabel.ToUpperInvariant()} ({resolvedCurrency})"))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 2, 0, 4)
        });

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
        var document = BuildStoreCreditSettlementDocument(receipt, businessName, currencyCode);
        return _printExecutor(document, $"Comprobante Liquidación {receipt.CreditFolio}");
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
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = image
        };

        document.Blocks.Add(new BlockUIContainer(container)
        {
            Margin = new Thickness(0, 4, 0, 4)
        });

        document.Blocks.Add(new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 8.5,
            Margin = new Thickness(0, 0, 0, 6),
            Inlines =
            {
                new Run(callToAction) { FontWeight = FontWeights.Bold },
                new LineBreak(),
                new Run(instructionLine),
                new LineBreak(),
                new Run(fallbackLine) { FontWeight = FontWeights.SemiBold }
            }
        });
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

    private static Paragraph CreateDividerParagraph()
    {
        return new Paragraph(new Run(DividerLine))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 8.5,
            Margin = new Thickness(0, 2, 0, 2)
        };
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
