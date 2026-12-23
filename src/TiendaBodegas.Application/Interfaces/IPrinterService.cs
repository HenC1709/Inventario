using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for printing 80 mm thermal receipts for stock movements and sales.
/// </summary>
public interface IPrinterService
{
    /// <summary>
    /// Opens the system print dialog and dispatches an 80 mm thermal receipt for the given movement.
    /// Returns <c>true</c> if the user confirmed printing; <c>false</c> if cancelled.
    /// </summary>
    /// <param name="movement">Enriched stock movement projection to print.</param>
    /// <param name="businessName">Optional store/warehouse header name; falls back to persisted settings when omitted.</param>
    /// <param name="currencyCode">Optional active ISO currency code; falls back to persisted settings when omitted.</param>
    bool PrintMovementTicket(
        StockMovementDisplayDto movement,
        string? businessName = null,
        string? currencyCode = null);

    /// <summary>
    /// Opens the system print dialog and dispatches an 80 mm shipping/dispatch ticket for a product exit.
    /// Returns <c>true</c> if the user confirmed printing; <c>false</c> if cancelled.
    /// </summary>
    bool PrintDispatchTicket(
        DispatchTicketDto ticket,
        string? businessName = null,
        string? currencyCode = null) => false;

    /// <summary>
    /// Opens the system print dialog and dispatches a standalone 80 mm thermal QR label for a product, dispatch, or custom code.
    /// Returns <c>true</c> if the user confirmed printing; <c>false</c> if cancelled.
    /// </summary>
    bool PrintQrLabel(
        QrCodeArtifactDto artifact,
        string? businessName = null) => false;

    /// <summary>
    /// Opens the system print dialog and dispatches one or more 80 mm thermal shelf barcode labels (Code 128 or EAN-13).
    /// Returns <c>true</c> if the user confirmed printing; <c>false</c> if cancelled.
    /// </summary>
    bool PrintBarcodeLabel(
        BarcodeArtifactDto artifact,
        string? businessName = null,
        int copies = 1) => false;

    /// <summary>
    /// Opens the system print dialog and dispatches an 80 mm thermal settlement receipt for a liquidated store credit.
    /// Returns <c>true</c> if the user confirmed printing; <c>false</c> if cancelled.
    /// </summary>
    bool PrintStoreCreditSettlementReceipt(
        StoreCreditSettlementReceiptDto receipt,
        string? businessName = null,
        string? currencyCode = null) => false;

    /// <summary>
    /// Opens the system print dialog and dispatches an 80 mm thermal shift cash closure summary ticket.
    /// Returns <c>true</c> if the user confirmed printing; <c>false</c> if cancelled.
    /// </summary>
    bool PrintCashClosureTicket(
        CashClosureSummaryDto closure,
        string? businessName = null) => false;
}
