using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.UI.Services;

public partial class WpfPrinterService
{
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
        var resolvedBusinessName = ResolveBusinessName(businessName, settings);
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
}
