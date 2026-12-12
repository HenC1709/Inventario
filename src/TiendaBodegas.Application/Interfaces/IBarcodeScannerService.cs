using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service that evaluates live manual barcode input and resolves scanned Code 128 / EAN-13 codes
/// against live store inventory for instant search, sales registration, and quick stock adjustments.
/// </summary>
public interface IBarcodeScannerService
{
    /// <summary>
    /// Provides real-time plain-Spanish feedback while the user types a barcode or SKU by hand.
    /// </summary>
    ManualBarcodeFeedbackDto EvaluateManualInput(string? rawInput);

    /// <summary>
    /// Resolves a scanned or manually entered barcode (Code 128 SKU, commercial EAN-13, internal GS1 EAN-13,
    /// or StockFlow product QR) against live inventory records.
    /// </summary>
    BarcodeScanResolutionDto ResolveScannedCode(string rawInput);
}
