using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for generating QR code PNG artifacts for products,
/// 80 mm thermal dispatch/sales tickets, and custom text or URLs.
/// </summary>
public interface IQrCodeService
{
    /// <summary>
    /// Generates raw PNG bytes for the supplied QR payload using quartile (Q) or medium (M) error correction.
    /// </summary>
    byte[] GeneratePng(string payload, int pixelsPerModule = 10, bool thermalOptimized = true);

    /// <summary>
    /// Generates a normal product QR code encoding SKU and product identifier for labels and quick lookups.
    /// </summary>
    QrCodeArtifactDto CreateProductQr(ProductStockSummaryDto product, string? currencyCode = null);

    /// <summary>
    /// Generates a delivery-confirmation QR code for an 80 mm shipping ticket with a 6-character verification code.
    /// </summary>
    QrCodeArtifactDto CreateDispatchConfirmationQr(DispatchTicketDto ticket);

    /// <summary>
    /// Generates a delivery-confirmation QR code for a managed dispatch order in the Envíos workspace.
    /// </summary>
    QrCodeArtifactDto CreateDispatchConfirmationQr(DispatchOrderDto order);

    /// <summary>
    /// Generates a receipt-verification QR code for an 80 mm sale or stock-entry ticket.
    /// </summary>
    QrCodeArtifactDto CreateMovementTicketQr(StockMovementDisplayDto movement);

    /// <summary>
    /// Generates a verification QR code for an 80 mm store credit settlement receipt.
    /// </summary>
    QrCodeArtifactDto CreateStoreCreditSettlementQr(StoreCreditSettlementReceiptDto receipt) =>
        CreateCustomQr($"Liquidación {receipt.CreditFolio}", receipt.QrPayload, receipt.CustomerName);

    /// <summary>
    /// Generates a custom QR code from arbitrary text or URL (for example, store WhatsApp, catalog, or payment link).
    /// </summary>
    QrCodeArtifactDto CreateCustomQr(string title, string content, string? subtitle = null);
}
