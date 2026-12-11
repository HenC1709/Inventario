using System.Globalization;
using System.Threading;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.Infrastructure.Services;

/// <summary>
/// Generates formatted PDF reports using QuestPDF (Community license) from existing application DTOs and active currency formatting.
/// </summary>
public class QuestPdfExportService : IPdfExportService
{
    private const string DefaultBusinessName = "Almacén Central";
    private const string BrandPrimaryHex = "#1E4E79";
    private const string BrandAccentHex = "#C86D44";
    private const string SurfaceSoftHex = "#F9F7F4";
    private const string BorderLightHex = "#E5DFD7";
    private const string TextPrimaryHex = "#1C1917";
    private const string TextMutedHex = "#78716C";

    private static int _licenseInitialized;
    private readonly ISettingsService? _settingsService;

    /// <summary>
    /// Configures the QuestPDF Community license exactly once per process lifetime.
    /// </summary>
    public static void ConfigureLicenseOnce()
    {
        if (Interlocked.Exchange(ref _licenseInitialized, 1) == 0)
        {
            QuestPDF.Settings.License = LicenseType.Community;
        }
    }

    /// <summary>
    /// Initializes a new instance of <see cref="QuestPdfExportService"/> and ensures the QuestPDF license is configured.
    /// </summary>
    public QuestPdfExportService(ISettingsService? settingsService = null)
    {
        ConfigureLicenseOnce();
        _settingsService = settingsService;
    }

    /// <inheritdoc />
    public byte[] GenerateValuationPdf(
        IEnumerable<CategoryValuationDto> categories,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(categories);

        var rows = categories.ToList();
        var (resolvedBusiness, resolvedCurrency) = ResolveContext(businessName, currencyCode);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                ConfigureStandardPage(page, PageSizes.A4);
                page.Header().Element(h => ComposeHeader(
                    h,
                    resolvedBusiness,
                    "Reporte de Valoración de Inventario por Categoría",
                    $"Moneda activa: {resolvedCurrency}"));

                page.Content().PaddingVertical(12).Column(column =>
                {
                    if (rows.Count == 0)
                    {
                        column.Item().Text("No hay datos de valoración registrados.").FontColor(TextMutedHex).Italic();
                        return;
                    }

                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(2.2f);
                            columns.ConstantColumn(60);
                            columns.ConstantColumn(70);
                            columns.RelativeColumn(1.5f);
                            columns.RelativeColumn(1.5f);
                            columns.RelativeColumn(1.5f);
                        });

                        table.Header(header =>
                        {
                            StyleHeaderCell(header.Cell()).Text("CATEGORÍA");
                            StyleHeaderCell(header.Cell()).AlignRight().Text("PRODUCTOS");
                            StyleHeaderCell(header.Cell()).AlignRight().Text("STOCK");
                            StyleHeaderCell(header.Cell()).AlignRight().Text($"COSTO ({resolvedCurrency})");
                            StyleHeaderCell(header.Cell()).AlignRight().Text($"VENTA ({resolvedCurrency})");
                            StyleHeaderCell(header.Cell()).AlignRight().Text($"MARGEN ({resolvedCurrency})");
                        });

                        foreach (var row in rows)
                        {
                            StyleBodyCell(table.Cell()).Text(row.Category).SemiBold();
                            StyleBodyCell(table.Cell()).AlignRight().Text(row.ProductCount.ToString(CultureInfo.InvariantCulture));
                            StyleBodyCell(table.Cell()).AlignRight().Text(row.TotalUnits.ToString(CultureInfo.InvariantCulture));
                            StyleBodyCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(row.TotalPurchaseCost, resolvedCurrency));
                            StyleBodyCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(row.TotalSaleValue, resolvedCurrency));
                            StyleBodyCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(row.EstimatedMargin, resolvedCurrency));
                        }

                        StyleSummaryCell(table.Cell()).Text("TOTAL").Bold();
                        StyleSummaryCell(table.Cell()).AlignRight().Text(rows.Sum(r => r.ProductCount).ToString(CultureInfo.InvariantCulture)).Bold();
                        StyleSummaryCell(table.Cell()).AlignRight().Text(rows.Sum(r => r.TotalUnits).ToString(CultureInfo.InvariantCulture)).Bold();
                        StyleSummaryCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(rows.Sum(r => r.TotalPurchaseCost), resolvedCurrency)).Bold();
                        StyleSummaryCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(rows.Sum(r => r.TotalSaleValue), resolvedCurrency)).Bold();
                        StyleSummaryCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(rows.Sum(r => r.EstimatedMargin), resolvedCurrency)).Bold();
                    });
                });

                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    /// <inheritdoc />
    public byte[] GenerateInventoryPdf(
        IEnumerable<ProductStockSummaryDto> items,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(items);

        var rows = items.ToList();
        var (resolvedBusiness, resolvedCurrency) = ResolveContext(businessName, currencyCode);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                ConfigureStandardPage(page, PageSizes.A4.Landscape());
                page.Header().Element(h => ComposeHeader(
                    h,
                    resolvedBusiness,
                    "Reporte General de Inventario de Productos",
                    $"Productos listados: {rows.Count} • Moneda activa: {resolvedCurrency}"));

                page.Content().PaddingVertical(12).Column(column =>
                {
                    if (rows.Count == 0)
                    {
                        column.Item().Text("No hay productos registrados para mostrar.").FontColor(TextMutedHex).Italic();
                        return;
                    }

                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(80);
                            columns.RelativeColumn(2.4f);
                            columns.RelativeColumn(1.3f);
                            columns.RelativeColumn(1.6f);
                            columns.RelativeColumn(1.3f);
                            columns.RelativeColumn(1.3f);
                            columns.ConstantColumn(55);
                            columns.ConstantColumn(80);
                        });

                        table.Header(header =>
                        {
                            StyleHeaderCell(header.Cell()).Text("SKU");
                            StyleHeaderCell(header.Cell()).Text("PRODUCTO");
                            StyleHeaderCell(header.Cell()).Text("CATEGORÍA");
                            StyleHeaderCell(header.Cell()).Text("PROVEEDOR");
                            StyleHeaderCell(header.Cell()).AlignRight().Text($"COMPRA ({resolvedCurrency})");
                            StyleHeaderCell(header.Cell()).AlignRight().Text($"VENTA ({resolvedCurrency})");
                            StyleHeaderCell(header.Cell()).AlignRight().Text("STOCK");
                            StyleHeaderCell(header.Cell()).AlignCenter().Text("ESTADO");
                        });

                        foreach (var item in rows)
                        {
                            StyleBodyCell(table.Cell()).Text(item.ProductSku);
                            StyleBodyCell(table.Cell()).Text(item.ProductName).SemiBold();
                            StyleBodyCell(table.Cell()).Text(item.Category);
                            StyleBodyCell(table.Cell()).Text(item.SupplierName);
                            StyleBodyCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(item.PurchasePrice, resolvedCurrency));
                            StyleBodyCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(item.SalePrice, resolvedCurrency));
                            StyleBodyCell(table.Cell()).AlignRight().Text(item.TotalStock.ToString(CultureInfo.InvariantCulture));
                            StyleBodyCell(table.Cell()).AlignCenter().Text(item.StockStatusLabel);
                        }
                    });
                });

                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    /// <inheritdoc />
    public byte[] GenerateLowRotationPdf(
        IEnumerable<LowRotationProductDto> items,
        string? businessName = null,
        int auditDays = 30)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (auditDays <= 0)
            throw new ArgumentOutOfRangeException(nameof(auditDays), "El período de auditoría debe ser mayor a cero.");

        var rows = items.ToList();
        var (resolvedBusiness, _) = ResolveContext(businessName, currencyCode: null);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                ConfigureStandardPage(page, PageSizes.A4);
                page.Header().Element(h => ComposeHeader(
                    h,
                    resolvedBusiness,
                    $"Auditoría de Productos con Rotación Baja ({auditDays} días)",
                    $"Productos detectados: {rows.Count}"));

                page.Content().PaddingVertical(12).Column(column =>
                {
                    if (rows.Count == 0)
                    {
                        column.Item()
                            .Text($"Sin novedades: todos los productos registraron movimientos en los últimos {auditDays} días.")
                            .FontColor(TextMutedHex);
                        return;
                    }

                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(85);
                            columns.RelativeColumn(2.4f);
                            columns.RelativeColumn(1.3f);
                            columns.ConstantColumn(75);
                            columns.ConstantColumn(115);
                            columns.ConstantColumn(85);
                        });

                        table.Header(header =>
                        {
                            StyleHeaderCell(header.Cell()).Text("SKU");
                            StyleHeaderCell(header.Cell()).Text("PRODUCTO");
                            StyleHeaderCell(header.Cell()).Text("CATEGORÍA");
                            StyleHeaderCell(header.Cell()).AlignRight().Text("STOCK");
                            StyleHeaderCell(header.Cell()).AlignCenter().Text("ÚLT. MOVIMIENTO");
                            StyleHeaderCell(header.Cell()).AlignRight().Text("DÍAS SIN ROT.");
                        });

                        foreach (var item in rows)
                        {
                            var lastMovementText = item.LastMovementDate.HasValue
                                ? item.LastMovementDate.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
                                : "Sin movimientos";
                            var daysText = item.DaysWithoutMovement.HasValue
                                ? item.DaysWithoutMovement.Value.ToString(CultureInfo.InvariantCulture)
                                : "—";

                            StyleBodyCell(table.Cell()).Text(item.ProductSku);
                            StyleBodyCell(table.Cell()).Text(item.ProductName).SemiBold();
                            StyleBodyCell(table.Cell()).Text(item.Category);
                            StyleBodyCell(table.Cell()).AlignRight().Text(item.CurrentStock.ToString(CultureInfo.InvariantCulture));
                            StyleBodyCell(table.Cell()).AlignCenter().Text(lastMovementText);
                            StyleBodyCell(table.Cell()).AlignRight().Text(daysText);
                        }
                    });
                });

                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    /// <inheritdoc />
    public byte[] GenerateModificationsPdf(
        IEnumerable<ProductModificationDto> items,
        string? businessName = null)
    {
        ArgumentNullException.ThrowIfNull(items);

        var rows = items.ToList();
        var (resolvedBusiness, _) = ResolveContext(businessName, null);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                ConfigureStandardPage(page, PageSizes.A4.Landscape());
                page.Header().Element(h => ComposeHeader(
                    h,
                    resolvedBusiness,
                    "Reporte de Modificaciones de Productos",
                    $"Registros auditados: {rows.Count}"));

                page.Content().PaddingVertical(12).Column(column =>
                {
                    if (rows.Count == 0)
                    {
                        column.Item()
                            .Text("No existen modificaciones registradas hasta el momento.")
                            .FontColor(TextMutedHex)
                            .Italic();
                        return;
                    }

                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(80);
                            columns.ConstantColumn(68);
                            columns.RelativeColumn(1.5f);
                            columns.ConstantColumn(92);
                            columns.ConstantColumn(50);
                            columns.ConstantColumn(68);
                            columns.ConstantColumn(105);
                            columns.RelativeColumn(2.0f);
                        });

                        table.Header(header =>
                        {
                            StyleHeaderCell(header.Cell()).Text("FECHA");
                            StyleHeaderCell(header.Cell()).Text("SKU");
                            StyleHeaderCell(header.Cell()).Text("PRODUCTO");
                            StyleHeaderCell(header.Cell()).Text("ACCIÓN");
                            StyleHeaderCell(header.Cell()).AlignRight().Text("DELTA");
                            StyleHeaderCell(header.Cell()).AlignCenter().Text("STOCK");
                            StyleHeaderCell(header.Cell()).Text("USUARIO (GUID)");
                            StyleHeaderCell(header.Cell()).Text("DETALLE");
                        });

                        foreach (var item in rows)
                        {
                            var deltaColor = item.QuantityDelta > 0
                                ? "#065F46"
                                : (item.QuantityDelta < 0 ? "#B91C1C" : TextMutedHex);
                            var actorLabel = item.ShortActorGuid == "-"
                                ? item.PerformedBy
                                : $"{item.PerformedBy} ({item.ShortActorGuid})";

                            StyleBodyCell(table.Cell()).Text(item.Date.ToString("dd/MM/yy HH:mm", CultureInfo.InvariantCulture));
                            StyleBodyCell(table.Cell()).Text(item.ProductSku);
                            StyleBodyCell(table.Cell()).Text(item.ProductName).SemiBold();
                            StyleBodyCell(table.Cell()).Text(item.ActionType);
                            StyleBodyCell(table.Cell()).AlignRight().Text(item.SignedDeltaText).Bold().FontColor(deltaColor);
                            StyleBodyCell(table.Cell()).AlignCenter().Text(item.StockTransitionText);
                            StyleBodyCell(table.Cell()).Text(actorLabel);
                            StyleBodyCell(table.Cell()).Text(string.IsNullOrWhiteSpace(item.Notes) ? "-" : item.Notes);
                        }
                    });
                });

                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    /// <inheritdoc />
    public byte[] GenerateEmployeeAuditPdf(
        IEnumerable<EmployeeAuditSummaryDto> summaries,
        IEnumerable<EmployeeAuditEventDto> events,
        string? businessName = null,
        string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(summaries);
        ArgumentNullException.ThrowIfNull(events);

        var summaryRows = summaries.ToList();
        var eventRows = events.ToList();
        var (resolvedBusiness, resolvedCurrency) = ResolveContext(businessName, currencyCode);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                ConfigureStandardPage(page, PageSizes.A4.Landscape());
                page.Header().Element(h => ComposeHeader(
                    h,
                    resolvedBusiness,
                    "Auditoría Separada por Empleado (GUID)",
                    $"Moneda: {resolvedCurrency} · Cuentas: {summaryRows.Count} · Eventos: {eventRows.Count}"));

                page.Content().PaddingVertical(10).Column(column =>
                {
                    column.Spacing(12);

                    column.Item().Text("Resumen de actividad por empleado").FontSize(11).Bold().FontColor(TextPrimaryHex);

                    if (summaryRows.Count == 0)
                    {
                        column.Item().Text("No existen cuentas registradas para auditar.").FontColor(TextMutedHex).Italic();
                    }
                    else
                    {
                        column.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.RelativeColumn(1.4f);
                                columns.ConstantColumn(160);
                                columns.ConstantColumn(66);
                                columns.ConstantColumn(42);
                                columns.ConstantColumn(76);
                                columns.ConstantColumn(48);
                                columns.ConstantColumn(48);
                                columns.ConstantColumn(44);
                                columns.ConstantColumn(46);
                                columns.ConstantColumn(76);
                            });

                            table.Header(header =>
                            {
                                StyleHeaderCell(header.Cell()).Text("EMPLEADO");
                                StyleHeaderCell(header.Cell()).Text("GUID");
                                StyleHeaderCell(header.Cell()).Text("ROL");
                                StyleHeaderCell(header.Cell()).AlignRight().Text("VENTAS");
                                StyleHeaderCell(header.Cell()).AlignRight().Text($"MONTO ({resolvedCurrency})");
                                StyleHeaderCell(header.Cell()).AlignRight().Text("ENTRADAS");
                                StyleHeaderCell(header.Cell()).AlignRight().Text("AJUSTES");
                                StyleHeaderCell(header.Cell()).AlignRight().Text("ENVÍOS");
                                StyleHeaderCell(header.Cell()).AlignRight().Text("CARTERA");
                                StyleHeaderCell(header.Cell()).AlignRight().Text($"RECAUDO ({resolvedCurrency})");
                            });

                            foreach (var item in summaryRows)
                            {
                                StyleBodyCell(table.Cell()).Text($"{item.DisplayName} ({item.Username})").SemiBold();
                                StyleBodyCell(table.Cell()).Text(item.FullGuidText).FontSize(7.5f).FontColor(TextMutedHex);
                                StyleBodyCell(table.Cell()).Text(item.RoleLabel);
                                StyleBodyCell(table.Cell()).AlignRight().Text(item.SalesCount.ToString(CultureInfo.InvariantCulture));
                                StyleBodyCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(item.SalesTotalAmount, resolvedCurrency));
                                StyleBodyCell(table.Cell()).AlignRight().Text(item.EntriesCount.ToString(CultureInfo.InvariantCulture));
                                StyleBodyCell(table.Cell()).AlignRight().Text(item.AdjustmentsCount.ToString(CultureInfo.InvariantCulture));
                                StyleBodyCell(table.Cell()).AlignRight().Text(item.DispatchesCount.ToString(CultureInfo.InvariantCulture));
                                StyleBodyCell(table.Cell()).AlignRight().Text(item.CreditPaymentsCount.ToString(CultureInfo.InvariantCulture));
                                StyleBodyCell(table.Cell()).AlignRight().Text(CurrencyFormatter.Format(item.CreditCollectedAmount, resolvedCurrency));
                            }
                        });
                    }

                    column.Item().Text("Bitácora detallada de eventos").FontSize(11).Bold().FontColor(TextPrimaryHex);

                    if (eventRows.Count == 0)
                    {
                        column.Item().Text("No existen eventos registrados para este filtro.").FontColor(TextMutedHex).Italic();
                    }
                    else
                    {
                        column.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.ConstantColumn(72);
                                columns.ConstantColumn(102);
                                columns.ConstantColumn(58);
                                columns.ConstantColumn(82);
                                columns.ConstantColumn(60);
                                columns.RelativeColumn(1.3f);
                                columns.ConstantColumn(42);
                                columns.ConstantColumn(68);
                                columns.RelativeColumn(1.6f);
                            });

                            table.Header(header =>
                            {
                                StyleHeaderCell(header.Cell()).Text("FECHA");
                                StyleHeaderCell(header.Cell()).Text("EMPLEADO (GUID)");
                                StyleHeaderCell(header.Cell()).Text("CATEGORÍA");
                                StyleHeaderCell(header.Cell()).Text("ACCIÓN");
                                StyleHeaderCell(header.Cell()).Text("SKU");
                                StyleHeaderCell(header.Cell()).Text("PRODUCTO");
                                StyleHeaderCell(header.Cell()).AlignRight().Text("DELTA");
                                StyleHeaderCell(header.Cell()).AlignRight().Text("MONTO");
                                StyleHeaderCell(header.Cell()).Text("DETALLE");
                            });

                            foreach (var ev in eventRows)
                            {
                                var actorLabel = ev.ShortActorGuid == "-"
                                    ? ev.ActorName
                                    : $"{ev.ActorName} ({ev.ShortActorGuid})";
                                var amountText = ev.MonetaryAmount.HasValue
                                    ? CurrencyFormatter.Format(ev.MonetaryAmount.Value, resolvedCurrency)
                                    : "-";

                                StyleBodyCell(table.Cell()).Text(ev.Date.ToString("dd/MM/yy HH:mm", CultureInfo.InvariantCulture));
                                StyleBodyCell(table.Cell()).Text(actorLabel);
                                StyleBodyCell(table.Cell()).Text(ev.Category);
                                StyleBodyCell(table.Cell()).Text(ev.ActionLabel);
                                StyleBodyCell(table.Cell()).Text(ev.ProductSku);
                                StyleBodyCell(table.Cell()).Text(ev.ProductName).SemiBold();
                                StyleBodyCell(table.Cell()).AlignRight().Text(ev.SignedDeltaText).Bold();
                                StyleBodyCell(table.Cell()).AlignRight().Text(amountText);
                                StyleBodyCell(table.Cell()).Text(string.IsNullOrWhiteSpace(ev.Notes) ? "-" : ev.Notes);
                            }
                        });
                    }
                });

                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    /// <inheritdoc />
    public byte[] GenerateBarcodeLabelsPdf(
        IEnumerable<BarcodeArtifactDto> labels,
        string? businessName = null,
        int copiesPerLabel = 1)
    {
        ArgumentNullException.ThrowIfNull(labels);

        var copies = Math.Clamp(copiesPerLabel, 1, 30);
        var expandedLabels = labels
            .Where(l => l != null && l.PngBytes.Length > 0)
            .SelectMany(l => Enumerable.Repeat(l, copies))
            .ToList();

        var (resolvedBusiness, _) = ResolveContext(businessName, null);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                ConfigureStandardPage(page, PageSizes.A4);
                page.Header().Element(h => ComposeHeader(
                    h,
                    resolvedBusiness,
                    "Hoja de Etiquetas de Código de Barras",
                    $"Total de etiquetas: {expandedLabels.Count} (formato de estantería listo para recortar)"));

                page.Content().PaddingVertical(10).Column(column =>
                {
                    if (expandedLabels.Count == 0)
                    {
                        column.Item().Text("No hay etiquetas de código de barras para exportar.").FontColor(TextMutedHex).Italic();
                        return;
                    }

                    const int columnsPerRow = 3;
                    for (var i = 0; i < expandedLabels.Count; i += columnsPerRow)
                    {
                        var rowLabels = expandedLabels.Skip(i).Take(columnsPerRow).ToList();
                        column.Item().PaddingBottom(8).ShowEntire().Row(row =>
                        {
                            row.Spacing(8);
                            for (var col = 0; col < columnsPerRow; col++)
                            {
                                if (col < rowLabels.Count)
                                {
                                    var label = rowLabels[col];
                                    row.RelativeItem().Element(cell => ComposeBarcodeLabelCard(cell, label, resolvedBusiness));
                                }
                                else
                                {
                                    row.RelativeItem();
                                }
                            }
                        });
                    }
                });

                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    private static void ComposeBarcodeLabelCard(IContainer container, BarcodeArtifactDto label, string businessName)
    {
        container
            .Border(0.9f)
            .BorderColor("#C9C2B8")
            .Background(Colors.White)
            .Padding(8)
            .Column(col =>
            {
                col.Spacing(2);

                col.Item().Row(top =>
                {
                    top.RelativeItem().Text(businessName.ToUpperInvariant())
                        .FontSize(6.5f)
                        .Bold()
                        .FontColor(TextMutedHex);

                    top.AutoItem().Text(label.SymbologyLabel)
                        .FontSize(6.5f)
                        .SemiBold()
                        .FontColor(BrandPrimaryHex);
                });

                col.Item().Text(label.Title)
                    .FontSize(8.5f)
                    .Bold()
                    .FontColor(TextPrimaryHex)
                    .ClampLines(2);

                if (label.HasPrice)
                {
                    col.Item().Text(label.FormattedPrice)
                        .FontSize(11)
                        .Bold()
                        .FontColor(BrandPrimaryHex);
                }

                col.Item().PaddingTop(3).AlignCenter().Height(46).Image(label.PngBytes).FitArea();

                col.Item().AlignCenter().Text(label.HumanReadableCode)
                    .FontSize(8.5f)
                    .LetterSpacing(0.08f)
                    .Bold()
                    .FontColor("#000000");

                if (!string.Equals(label.ProductSku, label.EncodedValue, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(label.ProductSku))
                {
                    col.Item().AlignCenter().Text($"SKU: {label.ProductSku}")
                        .FontSize(6.5f)
                        .FontColor(TextMutedHex);
                }
            });
    }

    private (string BusinessName, string CurrencyCode) ResolveContext(string? businessName, string? currencyCode)
    {
        var settings = _settingsService?.GetSettings();
        var resolvedBusiness = string.IsNullOrWhiteSpace(businessName)
            ? (string.IsNullOrWhiteSpace(settings?.BusinessName) ? DefaultBusinessName : settings.BusinessName.Trim())
            : businessName.Trim();

        var resolvedCurrency = CurrencyFormatter.NormalizeCurrencyCode(currencyCode ?? settings?.CurrencyCode);
        return (resolvedBusiness, resolvedCurrency);
    }

    private static void ConfigureStandardPage(PageDescriptor page, PageSize size)
    {
        page.Size(size);
        page.Margin(28);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(style => style.FontSize(9.5f).FontColor(TextPrimaryHex));
    }

    private static void ComposeHeader(IContainer container, string businessName, string reportTitle, string subtitle)
    {
        container.BorderBottom(1.5f).BorderColor(BrandAccentHex).PaddingBottom(10).Row(row =>
        {
            row.RelativeItem().Column(column =>
            {
                column.Item().Text(businessName.ToUpperInvariant()).FontSize(9).Bold().FontColor(BrandAccentHex);
                column.Item().PaddingTop(2).Text(reportTitle).FontSize(15).Bold().FontColor(TextPrimaryHex);
                column.Item().PaddingTop(2).Text(subtitle).FontSize(9).FontColor(TextMutedHex);
            });

            row.ConstantItem(135).AlignRight().Column(column =>
            {
                column.Item().Text("Generado").FontSize(8).FontColor(TextMutedHex);
                column.Item().Text(DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture))
                    .FontSize(9)
                    .SemiBold()
                    .FontColor(TextPrimaryHex);
            });
        });
    }

    private static void ComposeFooter(IContainer container)
    {
        container.BorderTop(1).BorderColor(BorderLightHex).PaddingTop(6).Row(row =>
        {
            row.RelativeItem().Text("StockFlow — Documento administrativo generado localmente")
                .FontSize(8)
                .FontColor(TextMutedHex);

            row.ConstantItem(100).AlignRight().Text(text =>
            {
                text.DefaultTextStyle(s => s.FontSize(8).FontColor(TextMutedHex));
                text.Span("Página ");
                text.CurrentPageNumber();
                text.Span(" de ");
                text.TotalPages();
            });
        });
    }

    private static IContainer StyleHeaderCell(IContainer container)
    {
        return container
            .Background(BrandPrimaryHex)
            .PaddingVertical(6)
            .PaddingHorizontal(6)
            .DefaultTextStyle(style => style.FontSize(8.5f).Bold().FontColor(Colors.White));
    }

    private static IContainer StyleBodyCell(IContainer container)
    {
        return container
            .BorderBottom(1)
            .BorderColor(BorderLightHex)
            .PaddingVertical(5)
            .PaddingHorizontal(6);
    }

    /// <inheritdoc />
    public byte[] GenerateThermalReceiptPdf(
        IReadOnlyList<byte[]> pagePngImages,
        float pageWidthMm = 80f)
    {
        ArgumentNullException.ThrowIfNull(pagePngImages);

        var validPages = pagePngImages.Where(p => p != null && p.Length > 0).ToList();
        if (validPages.Count == 0)
            throw new ArgumentException("Se requiere al menos una página renderizada para exportar el ticket a PDF.", nameof(pagePngImages));

        var resolvedWidth = Math.Clamp(pageWidthMm, 50f, 120f);
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.ContinuousSize(resolvedWidth, Unit.Millimetre);
                page.Margin(2, Unit.Millimetre);
                page.PageColor(Colors.White);

                page.Content().Column(column =>
                {
                    for (var i = 0; i < validPages.Count; i++)
                    {
                        if (i > 0)
                            column.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(BorderLightHex);

                        column.Item().Image(validPages[i]).FitWidth();
                    }
                });
            });
        }).GeneratePdf();
    }

    private static IContainer StyleSummaryCell(IContainer container)
    {
        return container
            .Background(SurfaceSoftHex)
            .BorderTop(1.5f)
            .BorderColor(BrandPrimaryHex)
            .PaddingVertical(6)
            .PaddingHorizontal(6);
    }
}
