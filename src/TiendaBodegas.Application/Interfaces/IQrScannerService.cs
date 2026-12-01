using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Resolves and authenticates scanned QR payloads and 6-character ticket verification codes against StockFlow data.
/// </summary>
public interface IQrScannerService
{
    /// <summary>
    /// Parses and validates raw text captured from a USB/Bluetooth QR scanner, image file, or manual input.
    /// </summary>
    QrScanResolutionDto ResolveScannedText(string rawInput);
}
