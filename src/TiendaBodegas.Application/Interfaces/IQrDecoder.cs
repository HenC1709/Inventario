namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Platform-neutral QR image decoder that extracts embedded text from raw 32-bit BGRA pixel buffers.
/// </summary>
public interface IQrDecoder
{
    /// <summary>
    /// Decodes the first QR code found in the supplied BGRA32 pixel array, or returns null when none is detected.
    /// </summary>
    string? DecodeQrFromBgra32(byte[] bgraPixels, int width, int height);
}
