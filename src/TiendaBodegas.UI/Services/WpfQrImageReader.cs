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

        using var stream = new MemoryStream(imageBytes);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
            return null;

        var frame = decoder.Frames[0];
        var bgraBitmap = frame.Format == PixelFormats.Bgra32
            ? (BitmapSource)frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        var width = bgraBitmap.PixelWidth;
        var height = bgraBitmap.PixelHeight;
        if (width <= 0 || height <= 0)
            return null;

        var stride = width * 4;
        var pixels = new byte[height * stride];
        bgraBitmap.CopyPixels(pixels, stride, 0);

        return _qrDecoder.DecodeQrFromBgra32(pixels, width, height);
    }
}
