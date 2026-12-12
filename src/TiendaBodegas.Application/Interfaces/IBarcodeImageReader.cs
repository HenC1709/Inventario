namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Platform-specific abstraction that loads an image file (PNG, JPG, BMP) and decodes a 1D barcode payload.
/// </summary>
public interface IBarcodeImageReader
{
    /// <summary>
    /// Loads the image at <paramref name="imagePath"/> and returns the decoded barcode string, or <c>null</c> if none is detected.
    /// </summary>
    string? DecodeBarcodeFromImageFile(string imagePath);
}
