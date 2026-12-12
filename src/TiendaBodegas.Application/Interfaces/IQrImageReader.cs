namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Reads an image file (PNG, JPG, BMP, etc.) from disk and decodes any embedded QR code payload.
/// </summary>
public interface IQrImageReader
{
    /// <summary>
    /// Decodes the QR text embedded in the image at <paramref name="imagePath"/>, or returns null if no QR code was detected.
    /// </summary>
    string? DecodeQrFromImageFile(string imagePath);
}
