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
    /// Builds a single-column 80 mm thermal <see cref="FlowDocument"/> for a definitive store credit settlement receipt.
    /// </summary>
    public FlowDocument BuildStoreCreditSettlementDocument(
        StoreCreditSettlementReceiptDto receipt,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        var settings = _settingsService?.GetSettings();
        var resolvedBusinessName = ResolveBusinessName(businessName, settings);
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
}
