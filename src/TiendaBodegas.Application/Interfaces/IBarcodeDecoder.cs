namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Pure decoder abstraction that extracts 1D barcode text (Code 128, EAN-13, EAN-8, UPC, Code 39)
/// from raw BGRA32 pixel buffers.
/// </summary>
public interface IBarcodeDecoder
{
    /// <summary>
    /// Decodes the first readable 1D barcode from a BGRA32 pixel buffer, or returns <c>null</c> if none is found.
    /// </summary>
    string? DecodeBarcodeFromBgra32(byte[] bgraPixels, int width, int height);
}
