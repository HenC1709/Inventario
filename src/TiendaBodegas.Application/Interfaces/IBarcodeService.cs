using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for generating crisp 1D barcode images (Code 128 and EAN-13)
/// for product shelf labels, PNG/PDF export, and 80 mm thermal printing.
/// </summary>
public interface IBarcodeService
{
    /// <summary>
    /// Renders a pixel-aligned black-and-white 1D barcode PNG byte array with proper quiet zones.
    /// </summary>
    byte[] GeneratePng(
        string content,
        BarcodeSymbology symbology,
        int targetWidth = 420,
        int barHeight = 110,
        bool includeQuietZone = true);

    /// <summary>
    /// Creates a shelf-label barcode artifact for an inventory product in Code 128 or EAN-13.
    /// </summary>
    BarcodeArtifactDto CreateProductBarcode(
        ProductStockSummaryDto product,
        BarcodeSymbology symbology = BarcodeSymbology.Code128,
        string? currencyCode = null,
        string? customCodeOverride = null);

    /// <summary>
    /// Creates a custom standalone barcode artifact for arbitrary store labels or external EAN-13 codes.
    /// </summary>
    BarcodeArtifactDto CreateCustomBarcode(
        string title,
        string content,
        BarcodeSymbology symbology = BarcodeSymbology.Code128,
        string? subtitle = null,
        string? formattedPrice = null);
}
