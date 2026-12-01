using TiendaBodegas.Application.Interfaces;
using ZXing;
using ZXing.Common;

namespace TiendaBodegas.Infrastructure.Services;

/// <summary>
/// Managed <see cref="IQrDecoder"/> implementation powered by <c>ZXing.Net</c> (<see cref="BarcodeReaderGeneric"/>),
/// decoding QR codes directly from BGRA32 pixel buffers without GDI+ dependencies.
/// </summary>
public sealed class ZXingQrDecoder : IQrDecoder
{
    /// <inheritdoc />
    public string? DecodeQrFromBgra32(byte[] bgraPixels, int width, int height)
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
                PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE }
            }
        };

        var result = reader.Decode(luminance);
        return string.IsNullOrWhiteSpace(result?.Text) ? null : result.Text.Trim();
    }
}
