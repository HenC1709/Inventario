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
    /// Builds a single-column 80 mm thermal <see cref="FlowDocument"/> for an employee shift cash closure.
    /// </summary>
    public FlowDocument BuildCashClosureDocument(
        CashClosureSummaryDto closure,
        string? businessName = null)
    {
        ArgumentNullException.ThrowIfNull(closure);

        var settings = _settingsService?.GetSettings();
        var resolvedBusinessName = ResolveBusinessName(businessName, settings);
        var currency = CurrencyFormatter.NormalizeCurrencyCode(
            !string.IsNullOrWhiteSpace(closure.CurrencyCode) ? closure.CurrencyCode : settings?.CurrencyCode);

        string Fmt(decimal amount) => CurrencyFormatter.Format(amount, currency, includeCodePrefix: false);

        var document = CreateThermalBaseDocument(fontSize: 10.0);
        document.Blocks.Add(CreateStoreHeaderParagraph(resolvedBusinessName));

        var header = new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 9.2,
            LineHeight = 14.5,
            Foreground = ThermalMutedInk,
            Margin = new Thickness(0, 0, 0, 4),
            Inlines =
            {
                new Run("CIERRE DE CAJA POR TURNO") { FontWeight = FontWeights.Bold, FontSize = 9.8, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Folio: {closure.FolioCode} · Moneda: {currency}") { FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black },
                new LineBreak(),
                new Run($"Empleado: {closure.EmployeeName} ({closure.ShortEmployeeGuid})"),
                new LineBreak(),
                new Run($"Turno: {closure.PeriodRangeLabel}"),
                new LineBreak(),
                new Run($"Cierre: {closure.ClosedAtLabel}")
            }
        };
        if (!string.Equals(closure.ClosedByName, closure.EmployeeName, StringComparison.OrdinalIgnoreCase))
        {
            header.Inlines.Add(new LineBreak());
            header.Inlines.Add(new Run($"Registrado por: {closure.ClosedByName}"));
        }
        document.Blocks.Add(header);
        document.Blocks.Add(CreateDividerParagraph());

        var contentWidth = ThermalPrintableWidthDips - ThermalPagePadding.Left - ThermalPagePadding.Right;

        // Efectivo en caja
        document.Blocks.Add(CreateSectionCaptionParagraph("CUADRE DE EFECTIVO"));
        var cashTable = CreateKeyValueTable(contentWidth);
        var cashRows = cashTable.RowGroups[0];
        AddSummaryRow(cashRows, "Base inicial", Fmt(closure.OpeningFloat));
        AddSummaryRow(cashRows, "Ventas efectivo", Fmt(closure.CashSalesAmount));
        if (closure.CashCreditPaymentsAmount > 0m)
            AddSummaryRow(cashRows, "Abonos cartera (efectivo)", Fmt(closure.CashCreditPaymentsAmount));
        if (closure.CashRefundsAmount > 0m)
            AddSummaryRow(cashRows, "Devoluciones efectivo", $"-{Fmt(closure.CashRefundsAmount)}");
        AddSummaryRow(cashRows, "Efectivo esperado", Fmt(closure.ExpectedCash), bold: true);
        AddSummaryRow(cashRows, "Efectivo contado", Fmt(closure.CountedCash), bold: true);
        document.Blocks.Add(cashTable);

        var diffSign = closure.CashDifference > 0m ? "+" : string.Empty;
        document.Blocks.Add(CreateTotalHighlightParagraph(
            $"{closure.DifferenceStatusLabel.ToUpperInvariant()}: {diffSign}{Fmt(closure.CashDifference)}",
            alignment: TextAlignment.Center,
            fontSize: 10.2,
            bottomMargin: 6));

        document.Blocks.Add(CreateDividerParagraph());

        // Medios digitales y cartera informativa
        document.Blocks.Add(CreateSectionCaptionParagraph("MEDIOS DIGITALES Y RESUMEN"));
        var digitalTable = CreateKeyValueTable(contentWidth);
        var digitalRows = digitalTable.RowGroups[0];
        AddSummaryRow(digitalRows, "Transferencia", Fmt(closure.TransferAmount));
        AddSummaryRow(digitalRows, "Tarjeta", Fmt(closure.CardAmount));
        if (closure.AddiAmount != 0m)
            AddSummaryRow(digitalRows, "Addi", Fmt(closure.AddiAmount));
        if (closure.SistecreditoAmount != 0m)
            AddSummaryRow(digitalRows, "Sistecrédito", Fmt(closure.SistecreditoAmount));
        AddSummaryRow(digitalRows, "Total digital", Fmt(closure.TotalDigitalAmount), bold: true);
        AddSummaryRow(digitalRows, "Recaudo neto turno", Fmt(closure.TotalCollectedAmount), bold: true);
        if (closure.StoreCreditSalesAmount > 0m)
            AddSummaryRow(digitalRows, "Crédito propio (info)", Fmt(closure.StoreCreditSalesAmount));
        document.Blocks.Add(digitalTable);

        document.Blocks.Add(new Paragraph(new Run(
            $"Operaciones: {closure.SalesCount} venta(s) · {closure.CreditPaymentsCount} abono(s)"))
        {
            FontSize = 8.8,
            Foreground = ThermalMutedInk,
            Margin = new Thickness(0, 2, 0, 4)
        });

        if (!string.IsNullOrWhiteSpace(closure.Notes))
        {
            document.Blocks.Add(new Paragraph(new Run($"Obs.: {closure.Notes}"))
            {
                FontSize = 8.8,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        document.Blocks.Add(CreateDividerParagraph());
        document.Blocks.Add(new Paragraph
        {
            FontSize = 8.5,
            Foreground = ThermalMutedInk,
            Margin = new Thickness(0, 10, 0, 2),
            Inlines =
            {
                new Run("Firma empleado: _______________________"),
                new LineBreak(),
                new LineBreak(),
                new Run("Firma supervisor: _____________________")
            }
        });

        document.Blocks.Add(new Paragraph(new Run("Comprobante interno de cierre generado en StockFlow"))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 8.2,
            Foreground = ThermalMutedInk,
            Margin = new Thickness(0, 6, 0, 0)
        });

        return document;
    }

    private static Paragraph CreateSectionCaptionParagraph(string title) => new(new Run(title))
    {
        FontSize = 8.8,
        FontWeight = FontWeights.Bold,
        Foreground = Brushes.Black,
        Margin = new Thickness(0, 2, 0, 2)
    };

    private static Table CreateKeyValueTable(double contentWidth)
    {
        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 1, 0, 4)
        };
        table.Columns.Add(new TableColumn { Width = new GridLength(contentWidth * 0.58) });
        table.Columns.Add(new TableColumn { Width = new GridLength(contentWidth * 0.42) });
        table.RowGroups.Add(new TableRowGroup());
        return table;
    }
}
