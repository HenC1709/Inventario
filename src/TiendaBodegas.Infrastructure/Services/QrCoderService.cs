using System.Text;
using QRCoder;
using QRCoder.Exceptions;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Infrastructure.Services;

/// <summary>
/// Managed <see cref="IQrCodeService"/> implementation powered by <c>QRCoder</c> (<see cref="PngByteQRCode"/>),
/// requiring no native GDI+ libraries and safe for single-file Windows releases.
/// </summary>
public sealed class QrCoderService : IQrCodeService
{
    private const int DefaultPreviewPixelsPerModule = 12;
    private const int MaxUtf8BytesEccQ = 1663;
    private const int MaxUtf8BytesEccM = 2331;
    private readonly IQrSigningKeyProvider? _signingKeyProvider;

    /// <summary>
    /// Initializes a new instance of <see cref="QrCoderService"/> using the store's HMAC-SHA256 signing key provider.
    /// </summary>
    public QrCoderService(IQrSigningKeyProvider? signingKeyProvider = null)
    {
        _signingKeyProvider = signingKeyProvider;
    }

    private ReadOnlySpan<byte> ResolveHmacKey() =>
        _signingKeyProvider != null
            ? _signingKeyProvider.GetQrHmacKey()
            : QrPayloadBuilder.GetFallbackProcessKey();

    /// <inheritdoc />
    public byte[] GeneratePng(string payload, int pixelsPerModule = 10, bool thermalOptimized = true)
    {
        if (string.IsNullOrWhiteSpace(payload))
            throw new ArgumentException("El contenido del código QR no puede estar vacío.", nameof(payload));

        var trimmed = payload.Trim();
        var maxBytes = thermalOptimized ? MaxUtf8BytesEccQ : MaxUtf8BytesEccM;
        if (Encoding.UTF8.GetByteCount(trimmed) > maxBytes)
            throw new ArgumentException($"El contenido excede la capacidad máxima del código QR ({maxBytes} bytes UTF-8).", nameof(payload));

        var moduleSize = Math.Clamp(pixelsPerModule, 4, 24);
        var eccLevel = thermalOptimized
            ? QRCodeGenerator.ECCLevel.Q
            : QRCodeGenerator.ECCLevel.M;

        try
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(trimmed, eccLevel);
            using var pngCode = new PngByteQRCode(data);
            return pngCode.GetGraphic(moduleSize, drawQuietZones: true);
        }
        catch (DataTooLongException ex)
        {
            throw new ArgumentException("El contenido excede la capacidad máxima soportada por un código QR.", nameof(payload), ex);
        }
    }

    /// <inheritdoc />
    public QrCodeArtifactDto CreateProductQr(ProductStockSummaryDto product, string? currencyCode = null)
    {
        ArgumentNullException.ThrowIfNull(product);

        var payload = QrPayloadBuilder.BuildProductPayload(product.ProductId, product.ProductSku);
        var formattedPrice = CurrencyFormatter.Format(product.SalePrice, CurrencyFormatter.NormalizeCurrencyCode(currencyCode));
        var subtitle = $"{product.ProductSku} · {formattedPrice} · Stock: {product.TotalStock} u.";
        var png = GeneratePng(payload, DefaultPreviewPixelsPerModule, thermalOptimized: true);
        var safeFile = SanitizeFileName($"qr_producto_{product.ProductSku}");

        return new QrCodeArtifactDto(
            Title: product.ProductName,
            Subtitle: subtitle,
            Payload: payload,
            VerificationCode: string.Empty,
            PngBytes: png,
            SuggestedFileName: $"{safeFile}.png");
    }

    /// <inheritdoc />
    public QrCodeArtifactDto CreateDispatchConfirmationQr(DispatchTicketDto ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var (payload, code) = QrPayloadBuilder.BuildDispatchPayload(
            ticket.DispatchId,
            ticket.ProductSku,
            ticket.Quantity,
            ticket.RecipientName,
            ticket.Date,
            ResolveHmacKey());
        var png = GeneratePng(payload, DefaultPreviewPixelsPerModule, thermalOptimized: true);
        var folio = $"ENV-{ticket.DispatchId:0000}";

        return new QrCodeArtifactDto(
            Title: $"Confirmación de envío #{folio}",
            Subtitle: $"{ticket.RecipientName} · {ticket.Quantity} u. {ticket.ProductName}",
            Payload: payload,
            VerificationCode: code,
            PngBytes: png,
            SuggestedFileName: $"qr_confirmacion_{folio}.png");
    }

    /// <inheritdoc />
    public QrCodeArtifactDto CreateDispatchConfirmationQr(DispatchOrderDto order)
    {
        ArgumentNullException.ThrowIfNull(order);

        var (payload, code) = QrPayloadBuilder.BuildDispatchPayload(
            order.Id,
            order.ProductSku,
            order.Quantity,
            order.RecipientName,
            order.CreatedAt,
            ResolveHmacKey());
        var png = GeneratePng(payload, DefaultPreviewPixelsPerModule, thermalOptimized: true);
        var folio = $"ENV-{order.Id:0000}";

        return new QrCodeArtifactDto(
            Title: $"Confirmación de envío {order.FolioCode}",
            Subtitle: $"{order.RecipientName} · {order.Quantity} u. {order.ProductName} · {order.StatusLabel}",
            Payload: payload,
            VerificationCode: code,
            PngBytes: png,
            SuggestedFileName: $"qr_confirmacion_{folio}.png");
    }

    /// <inheritdoc />
    public QrCodeArtifactDto CreateMovementTicketQr(StockMovementDisplayDto movement)
    {
        ArgumentNullException.ThrowIfNull(movement);

        var (payload, code) = QrPayloadBuilder.BuildMovementPayload(movement, ResolveHmacKey());
        var png = GeneratePng(payload, DefaultPreviewPixelsPerModule, thermalOptimized: true);
        var folio = movement.MovementType == MovementType.Exit
            ? $"V-{movement.Id:0000}"
            : $"C-{movement.Id:0000}";

        return new QrCodeArtifactDto(
            Title: $"Comprobante #{folio}",
            Subtitle: $"{movement.Quantity} u. {movement.ProductName}",
            Payload: payload,
            VerificationCode: code,
            PngBytes: png,
            SuggestedFileName: $"qr_ticket_{folio}.png");
    }

    /// <inheritdoc />
    public QrCodeArtifactDto CreateStoreCreditSettlementQr(StoreCreditSettlementReceiptDto receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        var (payload, code) = string.IsNullOrWhiteSpace(receipt.QrPayload) || string.IsNullOrWhiteSpace(receipt.VerificationCode)
            ? QrPayloadBuilder.BuildStoreCreditSettlementPayload(
                receipt.CreditId,
                receipt.PaymentId,
                receipt.ReceiptCode,
                receipt.TotalPaid,
                receipt.SettledAt,
                ResolveHmacKey())
            : (receipt.QrPayload, receipt.VerificationCode);

        var png = GeneratePng(payload, DefaultPreviewPixelsPerModule, thermalOptimized: true);
        var safeReceipt = SanitizeFileName($"qr_liquidacion_{receipt.CreditFolio}");

        return new QrCodeArtifactDto(
            Title: $"Liquidación {receipt.CreditFolio}",
            Subtitle: $"{receipt.CustomerName} · {receipt.ReceiptCode}",
            Payload: payload,
            VerificationCode: code,
            PngBytes: png,
            SuggestedFileName: $"{safeReceipt}.png");
    }

    /// <inheritdoc />
    public QrCodeArtifactDto CreateCustomQr(string title, string content, string? subtitle = null)
    {
        var cleanContent = (content ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanContent))
            throw new ArgumentException("Ingrese el texto o enlace para generar el código QR.", nameof(content));

        var cleanTitle = string.IsNullOrWhiteSpace(title) ? "Código QR personalizado" : title.Trim();
        var cleanSubtitle = string.IsNullOrWhiteSpace(subtitle) ? "QR normal generado desde StockFlow" : subtitle.Trim();
        var png = GeneratePng(cleanContent, DefaultPreviewPixelsPerModule, thermalOptimized: false);
        var safeFile = SanitizeFileName($"qr_{cleanTitle}");

        return new QrCodeArtifactDto(
            Title: cleanTitle,
            Subtitle: cleanSubtitle,
            Payload: cleanContent,
            VerificationCode: string.Empty,
            PngBytes: png,
            SuggestedFileName: $"{safeFile}.png");
    }

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var cleaned = new string(raw.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "codigo_qr" : cleaned.ToLowerInvariant();
    }
}
