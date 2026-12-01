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

    /// <inheritdoc />
    public string? DecodeBarcodeFromBgra32(byte[] bgraPixels, int width, int height)
    {
        if (bgraPixels == null || bgraPixels.Length == 0 || width <= 0 || height <= 0)
            return null;

        var expectedLength = width * height * 4;
        if (bgraPixels.Length < expectedLength)
            return null;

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
}
