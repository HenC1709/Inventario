using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.Services;

public partial class WpfPrinterService
{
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
        var resolvedBusinessName = ResolveBusinessName(businessName, settings);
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
}
