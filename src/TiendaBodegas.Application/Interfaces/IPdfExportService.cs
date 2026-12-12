using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for generating formatted PDF reports from inventory, valuation, and audit projections.
/// </summary>
public interface IPdfExportService
{
    /// <summary>
    /// Generates a PDF document summarizing purchase cost, sale valuation, and estimated margin by category.
    /// </summary>
    /// <param name="categories">Category valuation rows to render.</param>
    /// <param name="businessName">Optional store/warehouse header name.</param>
    /// <param name="currencyCode">Active ISO currency code (<c>USD</c>, <c>COP</c>, <c>EUR</c>).</param>
    byte[] GenerateValuationPdf(
        IEnumerable<CategoryValuationDto> categories,
        string? businessName = null,
        string? currencyCode = null);

    /// <summary>
    /// Generates a PDF document containing the current product inventory stock and price summary.
    /// </summary>
    /// <param name="items">Inventory summary rows to render.</param>
    /// <param name="businessName">Optional store/warehouse header name.</param>
    /// <param name="currencyCode">Active ISO currency code (<c>USD</c>, <c>COP</c>, <c>EUR</c>).</param>
    byte[] GenerateInventoryPdf(
        IEnumerable<ProductStockSummaryDto> items,
        string? businessName = null,
        string? currencyCode = null);

    /// <summary>
    /// Generates a PDF document listing low-rotation products without movements in the audit window.
    /// </summary>
    /// <param name="items">Low-rotation audit rows to render.</param>
    /// <param name="businessName">Optional store/warehouse header name.</param>
    /// <param name="auditDays">Lookback window in days represented by the audit.</param>
    byte[] GenerateLowRotationPdf(
        IEnumerable<LowRotationProductDto> items,
        string? businessName = null,
        int auditDays = 30);

    /// <summary>
    /// Generates a PDF document listing audited product modifications (quick stock adjustments, dispatches, and edits).
    /// </summary>
    byte[] GenerateModificationsPdf(
        IEnumerable<ProductModificationDto> items,
        string? businessName = null);

    /// <summary>
    /// Generates a PDF document summarizing per-employee GUID audit metrics and detailed chronological events.
    /// </summary>
    byte[] GenerateEmployeeAuditPdf(
        IEnumerable<EmployeeAuditSummaryDto> summaries,
        IEnumerable<EmployeeAuditEventDto> events,
        string? businessName = null,
        string? currencyCode = null);

    /// <summary>
    /// Generates a printable A4 sheet of cut-ready shelf barcode labels (Code 128 or EAN-13).
    /// </summary>
    byte[] GenerateBarcodeLabelsPdf(
        IEnumerable<BarcodeArtifactDto> labels,
        string? businessName = null,
        int copiesPerLabel = 1) => Array.Empty<byte>();

    /// <summary>
    /// Generates an 80 mm continuous thermal-roll PDF document from rendered receipt page images.
    /// </summary>
    byte[] GenerateThermalReceiptPdf(
        IReadOnlyList<byte[]> pagePngImages,
        float pageWidthMm = 80f) => Array.Empty<byte>();
}
