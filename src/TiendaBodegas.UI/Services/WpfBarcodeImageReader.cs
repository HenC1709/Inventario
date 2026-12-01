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

        return DecodeBarcodeFromImageBytes(File.ReadAllBytes(imagePath));
    }

    /// <summary>
    /// Decodes a 1D barcode directly from encoded image bytes (PNG, JPG, BMP).
    /// </summary>
    public string? DecodeBarcodeFromImageBytes(byte[] imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            return null;

        using var stream = new MemoryStream(imageBytes);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
            return null;

        var frame = decoder.Frames[0];
        BitmapSource bgraBitmap = frame.Format == PixelFormats.Bgra32
            ? frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        var width = bgraBitmap.PixelWidth;
        var height = bgraBitmap.PixelHeight;
        if (width <= 0 || height <= 0)
            return null;

        var stride = width * 4;
        var pixels = new byte[height * stride];
        bgraBitmap.CopyPixels(pixels, stride, 0);

        return _barcodeDecoder.DecodeBarcodeFromBgra32(pixels, width, height);
    }
}
