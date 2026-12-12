using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TiendaBodegas.Application.Interfaces;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// WPF implementation of <see cref="IBarcodeImageReader"/> converting PNG/JPG/BMP images into BGRA32 buffers
/// via <see cref="BitmapDecoder"/> and delegating 1D barcode decoding to <see cref="IBarcodeDecoder"/>.
/// </summary>
public sealed class WpfBarcodeImageReader : IBarcodeImageReader
{
    /// <summary>Maximum allowed encoded image size in bytes (15 MB).</summary>
    public const long MaxImageFileBytes = 15L * 1024 * 1024;

    /// <summary>Maximum allowed image width or height in pixels.</summary>
    public const int MaxImageDimension = 8192;

    private readonly IBarcodeDecoder _barcodeDecoder;

    /// <summary>
    /// Initializes a new instance of <see cref="WpfBarcodeImageReader"/>.
    /// </summary>
    public WpfBarcodeImageReader(IBarcodeDecoder barcodeDecoder)
    {
        _barcodeDecoder = barcodeDecoder;
    }

    /// <inheritdoc />
    public string? DecodeBarcodeFromImageFile(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            throw new FileNotFoundException("No se encontró el archivo de imagen seleccionado.", imagePath);

        var fileInfo = new FileInfo(imagePath);
        if (fileInfo.Length > MaxImageFileBytes)
            throw new InvalidOperationException("La imagen seleccionada supera el límite máximo permitido de 15 MB.");

        return DecodeBarcodeFromImageBytes(File.ReadAllBytes(imagePath));
    }

    /// <summary>
    /// Decodes a 1D barcode directly from encoded image bytes (PNG, JPG, BMP).
    /// </summary>
    public string? DecodeBarcodeFromImageBytes(byte[] imageBytes)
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

        BitmapSource bgraBitmap = frame.Format == PixelFormats.Bgra32
            ? frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        var stride = checked(width * 4);
        var totalBytes = checked((long)height * stride);
        if (totalBytes > Array.MaxLength)
            throw new InvalidOperationException("La imagen decodificada excede el límite de memoria permitido.");

        var pixels = new byte[(int)totalBytes];
        bgraBitmap.CopyPixels(pixels, stride, 0);

        return _barcodeDecoder.DecodeBarcodeFromBgra32(pixels, width, height);
    }
}
