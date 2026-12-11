using TiendaBodegas.Application.Interfaces;
using ZXing;
using ZXing.Common;

namespace TiendaBodegas.Infrastructure.Services;

/// <summary>
/// Managed <see cref="IBarcodeDecoder"/> powered by <c>ZXing.Net</c> (<see cref="BarcodeReaderGeneric"/>),
/// decoding 1D retail and warehouse barcodes directly from BGRA32 pixel buffers without GDI+ dependencies.
/// </summary>
public sealed class ZXingBarcodeDecoder : IBarcodeDecoder
{
    private static readonly IList<BarcodeFormat> SupportedFormats = new List<BarcodeFormat>
    {
        BarcodeFormat.CODE_128,
        BarcodeFormat.EAN_13,
        BarcodeFormat.EAN_8,
        BarcodeFormat.UPC_A,
        BarcodeFormat.UPC_E,
        BarcodeFormat.CODE_39,
        BarcodeFormat.ITF
    };

    private const int MaxImageDimension = 16384;
    private const long MaxBufferBytes = 256L * 1024 * 1024;

    /// <inheritdoc />
    public string? DecodeBarcodeFromBgra32(byte[] bgraPixels, int width, int height)
    {
        if (bgraPixels == null || bgraPixels.Length == 0 || width <= 0 || height <= 0)
            return null;

        if (width > MaxImageDimension || height > MaxImageDimension)
            return null;

        var expectedLength = (long)width * height * 4L;
        if (expectedLength > MaxBufferBytes || bgraPixels.LongLength < expectedLength)
            return null;

        try
        {
            var luminance = new RGBLuminanceSource(bgraPixels, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
            var reader = new BarcodeReaderGeneric
            {
                AutoRotate = true,
                Options = new DecodingOptions
                {
                    TryHarder = true,
                    TryInverted = true,
                    PossibleFormats = SupportedFormats
                }
            };

            var result = reader.Decode(luminance);
            return string.IsNullOrWhiteSpace(result?.Text) ? null : result.Text.Trim();
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            return null;
        }
    }
}
