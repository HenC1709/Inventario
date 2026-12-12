using System.Buffers.Binary;
using System.IO.Compression;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using ZXing;
using ZXing.Common;
using ZXing.OneD;

namespace TiendaBodegas.Infrastructure.Services;

/// <summary>
/// Managed <see cref="IBarcodeService"/> powered by <c>ZXing.Net</c> (<see cref="Code128Writer"/> and <see cref="EAN13Writer"/>)
/// with an embedded pure-.NET grayscale PNG encoder requiring zero GDI+ or native graphics dependencies.
/// </summary>
public sealed class ZXingBarcodeService : IBarcodeService
{
    private const int DefaultTargetWidth = 420;
    private const int DefaultBarHeight = 110;
    private const int VerticalPaddingPx = 8;

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    /// <inheritdoc />
    public byte[] GeneratePng(
        string content,
        BarcodeSymbology symbology,
        int targetWidth = DefaultTargetWidth,
        int barHeight = DefaultBarHeight,
        bool includeQuietZone = true)
    {
        var (pngBytes, _, _) = RenderBarcodePng(content, symbology, targetWidth, barHeight, includeQuietZone);
        return pngBytes;
    }

    /// <inheritdoc />
    public BarcodeArtifactDto CreateProductBarcode(
        ProductStockSummaryDto product,
        BarcodeSymbology symbology = BarcodeSymbology.Code128,
        string? currencyCode = null,
        string? customCodeOverride = null)
    {
        ArgumentNullException.ThrowIfNull(product);

        var resolvedCurrency = CurrencyFormatter.NormalizeCurrencyCode(currencyCode);
        var formattedPrice = CurrencyFormatter.Format(product.SalePrice, resolvedCurrency, includeCodePrefix: false);
        var hasCustomOverride = !string.IsNullOrWhiteSpace(customCodeOverride);

        string encodedValue;
        bool isAutoDerivedEan13 = false;

        if (symbology == BarcodeSymbology.Ean13)
        {
            if (hasCustomOverride)
            {
                if (!BarcodeValueHelper.TryNormalizeEan13(customCodeOverride, out encodedValue, out var error))
                    throw new ArgumentException(error, nameof(customCodeOverride));
            }
            else if (BarcodeValueHelper.TryNormalizeEan13(product.ProductSku, out var skuEan13, out _))
            {
                encodedValue = skuEan13;
            }
            else
            {
                encodedValue = BarcodeValueHelper.DeriveInternalEan13(product.ProductId, product.ProductSku);
                isAutoDerivedEan13 = true;
            }
        }
        else
        {
            var candidate = hasCustomOverride ? customCodeOverride : product.ProductSku;
            if (!BarcodeValueHelper.TryValidateCode128(candidate, out encodedValue, out var error))
                throw new ArgumentException(error, nameof(customCodeOverride));
        }

        var (pngBytes, width, height) = RenderBarcodePng(encodedValue, symbology, DefaultTargetWidth, DefaultBarHeight, includeQuietZone: true);
        var symbologyLabel = BarcodeValueHelper.GetSymbologyLabel(symbology);
        var humanReadable = BarcodeValueHelper.FormatHumanReadable(symbology, encodedValue);
        var subtitle = string.IsNullOrWhiteSpace(product.Category)
            ? $"SKU: {product.ProductSku}"
            : $"{product.Category} · SKU: {product.ProductSku}";
        var fileTag = symbology == BarcodeSymbology.Ean13 ? "ean13" : "code128";
        var safeFile = SanitizeFileName($"barras_{fileTag}_{product.ProductSku}");

        return new BarcodeArtifactDto(
            Symbology: symbology,
            SymbologyLabel: symbologyLabel,
            Title: product.ProductName,
            Subtitle: subtitle,
            ProductSku: product.ProductSku,
            EncodedValue: encodedValue,
            HumanReadableCode: humanReadable,
            FormattedPrice: formattedPrice,
            PngBytes: pngBytes,
            ImageWidth: width,
            ImageHeight: height,
            SuggestedFileName: $"{safeFile}.png",
            IsAutoDerivedEan13: isAutoDerivedEan13);
    }

    /// <inheritdoc />
    public BarcodeArtifactDto CreateCustomBarcode(
        string title,
        string content,
        BarcodeSymbology symbology = BarcodeSymbology.Code128,
        string? subtitle = null,
        string? formattedPrice = null)
    {
        string encodedValue;
        if (symbology == BarcodeSymbology.Ean13)
        {
            if (!BarcodeValueHelper.TryNormalizeEan13(content, out encodedValue, out var error))
                throw new ArgumentException(error, nameof(content));
        }
        else
        {
            if (!BarcodeValueHelper.TryValidateCode128(content, out encodedValue, out var error))
                throw new ArgumentException(error, nameof(content));
        }

        var (pngBytes, width, height) = RenderBarcodePng(encodedValue, symbology, DefaultTargetWidth, DefaultBarHeight, includeQuietZone: true);
        var symbologyLabel = BarcodeValueHelper.GetSymbologyLabel(symbology);
        var humanReadable = BarcodeValueHelper.FormatHumanReadable(symbology, encodedValue);
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? $"Etiqueta {symbologyLabel}" : title.Trim();
        var cleanSubtitle = string.IsNullOrWhiteSpace(subtitle) ? $"Código {symbologyLabel} generado en StockFlow" : subtitle.Trim();
        var fileTag = symbology == BarcodeSymbology.Ean13 ? "ean13" : "code128";
        var safeFile = SanitizeFileName($"barras_{fileTag}_{encodedValue}");

        return new BarcodeArtifactDto(
            Symbology: symbology,
            SymbologyLabel: symbologyLabel,
            Title: cleanTitle,
            Subtitle: cleanSubtitle,
            ProductSku: encodedValue,
            EncodedValue: encodedValue,
            HumanReadableCode: humanReadable,
            FormattedPrice: (formattedPrice ?? string.Empty).Trim(),
            PngBytes: pngBytes,
            ImageWidth: width,
            ImageHeight: height,
            SuggestedFileName: $"{safeFile}.png",
            IsAutoDerivedEan13: false);
    }

    private static (byte[] PngBytes, int Width, int Height) RenderBarcodePng(
        string content,
        BarcodeSymbology symbology,
        int targetWidth,
        int barHeight,
        bool includeQuietZone)
    {
        string normalized;
        if (symbology == BarcodeSymbology.Ean13)
        {
            if (!BarcodeValueHelper.TryNormalizeEan13(content, out normalized, out var error))
                throw new ArgumentException(error, nameof(content));
        }
        else
        {
            if (!BarcodeValueHelper.TryValidateCode128(content, out normalized, out var error))
                throw new ArgumentException(error, nameof(content));
        }

        var clampedTargetWidth = Math.Clamp(targetWidth, 220, 1200);
        var clampedBarHeight = Math.Clamp(barHeight, 48, 300);

        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.MARGIN] = 0
        };

        BitMatrix matrix = symbology == BarcodeSymbology.Ean13
            ? new EAN13Writer().encode(normalized, BarcodeFormat.EAN_13, 0, 1, hints)
            : new Code128Writer().encode(normalized, BarcodeFormat.CODE_128, 0, 1, hints);

        // Trim any writer-supplied margin so we control the quiet zone in exact integer multiples of module width.
        var firstBlack = 0;
        while (firstBlack < matrix.Width && !matrix[firstBlack, 0])
            firstBlack++;

        var lastBlack = matrix.Width - 1;
        while (lastBlack > firstBlack && !matrix[lastBlack, 0])
            lastBlack--;

        var activeModules = Math.Max(1, lastBlack - firstBlack + 1);
        var quietZoneModules = includeQuietZone ? 10 : 0;
        var totalModules = activeModules + (quietZoneModules * 2);

        // Integer module scaling prevents fractional subpixel blur on thermal printers and laser scanners.
        var pixelsPerModule = Math.Clamp(clampedTargetWidth / totalModules, 2, 6);
        var width = totalModules * pixelsPerModule;
        var guardExtensionPx = symbology == BarcodeSymbology.Ean13 ? Math.Max(8, clampedBarHeight / 10) : 0;
        var height = clampedBarHeight + guardExtensionPx + (VerticalPaddingPx * 2);

        var rawScanlines = new byte[(width + 1) * height];
        for (var y = 0; y < height; y++)
        {
            var rowOffset = y * (width + 1);
            rawScanlines[rowOffset] = 0; // PNG filter type 0 (None)
            var rowPixels = rawScanlines.AsSpan(rowOffset + 1, width);
            rowPixels.Fill(0xFF); // Pure white background

            var inMainBarZone = y >= VerticalPaddingPx && y < VerticalPaddingPx + clampedBarHeight;
            var inGuardZone = guardExtensionPx > 0
                && y >= VerticalPaddingPx + clampedBarHeight
                && y < VerticalPaddingPx + clampedBarHeight + guardExtensionPx;

            if (!inMainBarZone && !inGuardZone)
                continue;

            for (var moduleIndex = 0; moduleIndex < activeModules; moduleIndex++)
            {
                if (!matrix[firstBlack + moduleIndex, 0])
                    continue;

                if (inGuardZone && !IsEan13GuardModule(moduleIndex, activeModules))
                    continue;

                var startX = (quietZoneModules + moduleIndex) * pixelsPerModule;
                rowPixels.Slice(startX, pixelsPerModule).Fill(0x00); // Pure black bar
            }
        }

        return (EncodeGrayscalePng(rawScanlines, width, height), width, height);
    }

    /// <summary>
    /// Standard GS1 EAN-13 has 95 active modules: start guard (0..2), center guard (45..49), end guard (92..94).
    /// </summary>
    private static bool IsEan13GuardModule(int moduleIndex, int totalActiveModules)
    {
        if (totalActiveModules != 95)
            return false;

        return moduleIndex <= 2
            || (moduleIndex >= 45 && moduleIndex <= 49)
            || moduleIndex >= 92;
    }

    private static byte[] EncodeGrayscalePng(byte[] rawScanlines, int width, int height)
    {
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // Bit depth: 8-bit grayscale
        ihdr[9] = 0; // Color type: Grayscale
        ihdr[10] = 0; // Compression: Deflate
        ihdr[11] = 0; // Filter: Standard
        ihdr[12] = 0; // Interlace: None
        WritePngChunk(output, "IHDR"u8, ihdr);

        byte[] compressed;
        using (var compressedStream = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressedStream, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(rawScanlines, 0, rawScanlines.Length);
            }

            compressed = compressedStream.ToArray();
        }

        WritePngChunk(output, "IDAT"u8, compressed);
        WritePngChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return output.ToArray();
    }

    private static void WritePngChunk(Stream output, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> intBuffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(intBuffer, data.Length);
        output.Write(intBuffer);
        output.Write(chunkType);
        output.Write(data);

        var crc = ComputeCrc32(chunkType, data);
        BinaryPrimitives.WriteUInt32BigEndian(intBuffer, crc);
        output.Write(intBuffer);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in chunkType)
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (var b in data)
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }

        return table;
    }

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var cleaned = new string(raw.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "codigo_barras" : cleaned.ToLowerInvariant();
    }
}
