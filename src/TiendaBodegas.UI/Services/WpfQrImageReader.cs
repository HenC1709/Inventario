using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TiendaBodegas.Application.Interfaces;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// WPF implementation of <see cref="IQrImageReader"/> that converts PNG/JPG/BMP images into BGRA32 pixels
/// via <see cref="BitmapDecoder"/> and delegates decoding to <see cref="IQrDecoder"/> (ZXing.Net).
/// </summary>
public sealed class WpfQrImageReader : IQrImageReader
{
    /// <summary>Maximum allowed encoded image size in bytes (15 MB).</summary>
    public const long MaxImageFileBytes = 15L * 1024 * 1024;

    /// <summary>Maximum allowed image width or height in pixels.</summary>
    public const int MaxImageDimension = 8192;

    private readonly IQrDecoder _qrDecoder;

    /// <summary>
    /// Initializes a new instance of <see cref="WpfQrImageReader"/>.
    /// </summary>
    public WpfQrImageReader(IQrDecoder qrDecoder)
    {
        _qrDecoder = qrDecoder;
    }

    /// <inheritdoc />
    public string? DecodeQrFromImageFile(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            throw new FileNotFoundException("No se encontró el archivo de imagen seleccionado.", imagePath);

        var fileInfo = new FileInfo(imagePath);
        if (fileInfo.Length > MaxImageFileBytes)
            throw new InvalidOperationException("La imagen seleccionada supera el límite máximo permitido de 15 MB.");

        var bytes = File.ReadAllBytes(imagePath);
        return DecodeQrFromImageBytes(bytes);
    }

    /// <summary>
    /// Decodes a QR code directly from encoded image bytes (PNG, JPG, BMP, GIF, TIFF).
    /// </summary>
    public string? DecodeQrFromImageBytes(byte[] imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            return null;

        if (imageBytes.Length > MaxImageFileBytes)
            throw new InvalidOperationException("La imagen seleccionada supera el límite máximo permitido de 15 MB.");

        using var stream = new MemoryStream(imageBytes);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
            return null;

        var frame = decoder.Frames[0];
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (width <= 0 || height <= 0)
            return null;

        if (width > MaxImageDimension || height > MaxImageDimension)
            throw new InvalidOperationException("Las dimensiones de la imagen superan el límite máximo permitido (8192 × 8192 px).");

        var bgraBitmap = frame.Format == PixelFormats.Bgra32
            ? (BitmapSource)frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        var stride = checked(width * 4);
        var totalBytes = checked((long)height * stride);
        if (totalBytes > Array.MaxLength)
            throw new InvalidOperationException("La imagen decodificada excede el límite de memoria permitido.");

        var pixels = new byte[(int)totalBytes];
        bgraBitmap.CopyPixels(pixels, stride, 0);

        return _qrDecoder.DecodeQrFromBgra32(pixels, width, height);
    }
}
