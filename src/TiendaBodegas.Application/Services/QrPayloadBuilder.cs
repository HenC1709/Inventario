using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Categorizes a raw scanned string recognized by <see cref="QrPayloadBuilder.TryParse"/>.
/// </summary>
public enum QrPayloadKind
{
    /// <summary>Structured StockFlow product QR (<c>SF:PRD|SKU|ProductId</c>).</summary>
    Product,

    /// <summary>Structured StockFlow dispatch confirmation QR (<c>SF:ENV|#ENV-XXXX|SKU|Qty|HmacTag</c>).</summary>
    Dispatch,

    /// <summary>Structured StockFlow sales/movement receipt QR (<c>SF:MOV|#V-XXXX|SKU|Qty|HmacTag</c>).</summary>
    Movement,

    /// <summary>Structured StockFlow store credit settlement receipt QR (<c>SF:LIQ|#CR-XXXX|ReceiptCode|TotalPaid|HmacTag</c>).</summary>
    CreditSettlement,

    /// <summary>Sixteen-character uppercase hexadecimal HMAC-SHA256 verification code typed from a thermal ticket.</summary>
    ShortVerificationCode,

    /// <summary>Any standard QR payload such as a URL, SKU, or plain text message.</summary>
    PlainOrCustom
}

/// <summary>
/// Parsed representation of a scanned QR string or fallback verification code.
/// </summary>
public sealed record ParsedQrPayload(
    QrPayloadKind Kind,
    string RawText,
    int? EntityId = null,
    string Folio = "",
    string Sku = "",
    int? Quantity = null,
    string VerificationCode = "",
    bool? IsMovementExit = null,
    string AmountText = "");

/// <summary>
/// Builds, authenticates, and parses compact StockFlow QR payloads using keyed HMAC-SHA256 tags
/// optimized for 80 mm thermal printing and anti-forgery verification.
/// </summary>
public static partial class QrPayloadBuilder
{
    /// <summary>Prefix identifying a product catalog QR payload.</summary>
    public const string ProductPrefix = "SF:PRD";

    /// <summary>Prefix identifying a dispatch delivery-confirmation QR payload.</summary>
    public const string DispatchPrefix = "SF:ENV";

    /// <summary>Prefix identifying a sales/movement receipt verification QR payload.</summary>
    public const string MovementPrefix = "SF:MOV";

    /// <summary>Prefix identifying a store credit settlement verification QR payload.</summary>
    public const string CreditSettlementPrefix = "SF:LIQ";

    /// <summary>Hexadecimal character length of truncated HMAC-SHA256 authentication tags (64 bits).</summary>
    public const int VerificationCodeLength = 16;

    /// <summary>Minimum secret key length in bytes required for HMAC-SHA256 authentication.</summary>
    public const int MinimumHmacKeyBytes = 16;

    // Ephemeral fallback key used only when services are instantiated directly in isolated tests without DI.
    private static readonly byte[] FallbackProcessKey = RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// Returns a process-ephemeral 256-bit fallback key for unit tests that construct QR services without DI.
    /// Production services always resolve the persistent per-store key from SQLite.
    /// </summary>
    public static ReadOnlySpan<byte> GetFallbackProcessKey() => FallbackProcessKey;

    /// <summary>
    /// Builds a compact product QR payload: <c>SF:PRD|SKU|ProductId</c>.
    /// </summary>
    public static string BuildProductPayload(int productId, string sku)
    {
        var cleanSku = SanitizeSegment(sku);
        return $"{ProductPrefix}|{cleanSku}|{productId.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Builds an authenticated dispatch confirmation QR payload and its matching 16-character HMAC-SHA256 tag.
    /// </summary>
    public static (string Payload, string VerificationCode) BuildDispatchPayload(
        int dispatchId,
        string sku,
        int quantity,
        string recipientName,
        DateTime date,
        ReadOnlySpan<byte> hmacKey)
    {
        var folio = $"#ENV-{dispatchId:0000}";
        var cleanSku = SanitizeSegment(sku);
        var cleanRecipient = SanitizeSegment(recipientName);
        var timestamp = date.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        var message = $"ENV|{dispatchId}|{cleanSku}|{quantity}|{cleanRecipient}|{timestamp}";
        var code = ComputeVerificationCode(message, hmacKey);
        var payload = $"{DispatchPrefix}|{folio}|{cleanSku}|{quantity.ToString(CultureInfo.InvariantCulture)}|{code}";
        return (payload, code);
    }

    /// <summary>
    /// Builds an authenticated movement/sales ticket verification QR payload and its 16-character HMAC-SHA256 tag.
    /// </summary>
    public static (string Payload, string VerificationCode) BuildMovementPayload(
        StockMovementDisplayDto movement,
        ReadOnlySpan<byte> hmacKey)
    {
        ArgumentNullException.ThrowIfNull(movement);

        var folio = movement.MovementType == MovementType.Exit
            ? $"#V-{movement.Id:0000}"
            : $"#C-{movement.Id:0000}";
        var cleanSku = SanitizeSegment(movement.ProductSku);
        var timestamp = movement.Date.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        var message = $"MOV|{movement.Id}|{(int)movement.MovementType}|{cleanSku}|{movement.Quantity}|{timestamp}";
        var code = ComputeVerificationCode(message, hmacKey);
        var payload = $"{MovementPrefix}|{folio}|{cleanSku}|{movement.Quantity.ToString(CultureInfo.InvariantCulture)}|{code}";
        return (payload, code);
    }

    /// <summary>
    /// Builds an authenticated store credit settlement verification QR payload and its matching 16-character HMAC-SHA256 tag.
    /// </summary>
    public static (string Payload, string VerificationCode) BuildStoreCreditSettlementPayload(
        int creditId,
        int paymentId,
        string receiptCode,
        decimal totalPaid,
        DateTime settledAt,
        ReadOnlySpan<byte> hmacKey)
    {
        var folio = $"#CR-{creditId:0000}";
        var cleanReceipt = SanitizeSegment(receiptCode);
        var amountText = totalPaid.ToString("0.##", CultureInfo.InvariantCulture);
        var timestamp = settledAt.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        var message = $"LIQ|{creditId}|{paymentId}|{cleanReceipt}|{amountText}|{timestamp}";
        var code = ComputeVerificationCode(message, hmacKey);
        var payload = $"{CreditSettlementPrefix}|{folio}|{cleanReceipt}|{amountText}|{code}";
        return (payload, code);
    }

    /// <summary>
    /// Parses a scanned QR string or manually entered 16-character fallback code into a structured <see cref="ParsedQrPayload"/>.
    /// </summary>
    public static bool TryParse(string? rawInput, out ParsedQrPayload parsed)
    {
        var text = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            parsed = new ParsedQrPayload(QrPayloadKind.PlainOrCustom, string.Empty);
            return false;
        }

        var parts = text.Split('|');
        var prefix = parts[0].Trim();

        if (string.Equals(prefix, ProductPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length != 3)
            {
                parsed = new ParsedQrPayload(QrPayloadKind.Product, text);
                return false;
            }

            var sku = parts[1].Trim();
            int? productId = int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                ? id
                : null;
            parsed = new ParsedQrPayload(QrPayloadKind.Product, text, EntityId: productId, Sku: sku);
            return true;
        }

        if (string.Equals(prefix, DispatchPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length != 5)
            {
                parsed = new ParsedQrPayload(QrPayloadKind.Dispatch, text);
                return false;
            }

            var folio = parts[1].Trim();
            var dispatchId = ParseFolioId(folio, "ENV");
            var sku = parts[2].Trim();
            int? qty = int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedQty)
                ? parsedQty
                : null;
            var code = NormalizeCodeFormat(parts[4]);
            parsed = new ParsedQrPayload(
                QrPayloadKind.Dispatch,
                text,
                EntityId: dispatchId,
                Folio: folio,
                Sku: sku,
                Quantity: qty,
                VerificationCode: code);
            return true;
        }

        if (string.Equals(prefix, MovementPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length != 5)
            {
                parsed = new ParsedQrPayload(QrPayloadKind.Movement, text);
                return false;
            }

            var folio = parts[1].Trim();
            var exitId = ParseFolioId(folio, "V");
            var entryId = exitId.HasValue ? null : ParseFolioId(folio, "C");
            var isExit = exitId.HasValue ? true : entryId.HasValue ? false : (bool?)null;
            var movementId = exitId ?? entryId;
            var sku = parts[2].Trim();
            int? qty = int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedQty)
                ? parsedQty
                : null;
            var code = NormalizeCodeFormat(parts[4]);
            parsed = new ParsedQrPayload(
                QrPayloadKind.Movement,
                text,
                EntityId: movementId,
                Folio: folio,
                Sku: sku,
                Quantity: qty,
                VerificationCode: code,
                IsMovementExit: isExit);
            return true;
        }

        if (string.Equals(prefix, CreditSettlementPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length != 5)
            {
                parsed = new ParsedQrPayload(QrPayloadKind.CreditSettlement, text);
                return false;
            }

            var folio = parts[1].Trim();
            var creditId = ParseFolioId(folio, "CR");
            var receiptCode = parts[2].Trim();
            var amountText = parts[3].Trim();
            var code = NormalizeCodeFormat(parts[4]);
            parsed = new ParsedQrPayload(
                QrPayloadKind.CreditSettlement,
                text,
                EntityId: creditId,
                Folio: folio,
                Sku: receiptCode,
                VerificationCode: code,
                AmountText: amountText);
            return true;
        }

        var hasExplicitCodePrefix = HasExplicitVerificationCodePrefix(text);
        var normalizedCode = NormalizeShortCodeCandidate(text);
        if (ShortHexCodeRegex().IsMatch(normalizedCode) || hasExplicitCodePrefix)
        {
            parsed = new ParsedQrPayload(
                QrPayloadKind.ShortVerificationCode,
                text,
                VerificationCode: normalizedCode);
            return true;
        }

        parsed = new ParsedQrPayload(QrPayloadKind.PlainOrCustom, text);
        return true;
    }

    /// <summary>
    /// Computes a 16-character uppercase HMAC-SHA256 authentication tag keyed with the store's secret key.
    /// </summary>
    public static string ComputeVerificationCode(string message, ReadOnlySpan<byte> hmacKey)
    {
        if (hmacKey.Length < MinimumHmacKeyBytes)
            throw new ArgumentException($"La clave HMAC-SHA256 debe tener al menos {MinimumHmacKeyBytes} bytes.", nameof(hmacKey));

        var messageBytes = Encoding.UTF8.GetBytes(message ?? string.Empty);
        Span<byte> mac = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(hmacKey, messageBytes, mac);
        return Convert.ToHexString(mac)[..VerificationCodeLength];
    }

    /// <summary>
    /// Compares an expected and received HMAC-SHA256 verification code in constant time.
    /// </summary>
    public static bool VerifyVerificationCode(string expectedCode, string? receivedCode)
    {
        var normalizedExpected = NormalizeCodeFormat(expectedCode);
        var normalizedReceived = NormalizeCodeFormat(receivedCode);

        if (normalizedExpected.Length != VerificationCodeLength
            || normalizedReceived.Length != VerificationCodeLength)
        {
            return false;
        }

        var expectedBytes = Encoding.ASCII.GetBytes(normalizedExpected);
        var receivedBytes = Encoding.ASCII.GetBytes(normalizedReceived);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, receivedBytes);
    }

    private static int? ParseFolioId(string folio, string prefix)
    {
        var clean = (folio ?? string.Empty).Trim().TrimStart('#');
        var token = $"{prefix}-";
        if (!clean.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            return null;

        return int.TryParse(clean[token.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
    }

    internal static bool HasExplicitVerificationCodePrefix(string raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        return trimmed.StartsWith("COD:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("CÓD:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("COD.", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeShortCodeCandidate(string raw)
    {
        var trimmed = raw.Trim().ToUpperInvariant();
        if (trimmed.StartsWith("COD:", StringComparison.Ordinal))
            trimmed = trimmed[4..].Trim();
        else if (trimmed.StartsWith("CÓD:", StringComparison.Ordinal))
            trimmed = trimmed[4..].Trim();
        else if (trimmed.StartsWith("COD.", StringComparison.Ordinal))
            trimmed = trimmed[4..].Trim();

        return NormalizeCodeFormat(trimmed);
    }

    private static string NormalizeCodeFormat(string? raw) =>
        (raw ?? string.Empty).Trim().Replace("-", string.Empty).Replace(" ", string.Empty).ToUpperInvariant();

    /// <summary>
    /// Sanitizes a pipe-delimited QR segment by replacing <c>|</c> with <c>-</c> and trimming whitespace.
    /// </summary>
    public static string SanitizeSegment(string? value) =>
        (value ?? string.Empty).Trim().Replace('|', '-');

    /// <summary>
    /// Compares a scanned QR payload segment against an expected domain value after applying identical segment sanitization.
    /// </summary>
    public static bool SegmentMatches(string? scannedSegment, string? expectedValue) =>
        string.Equals(SanitizeSegment(scannedSegment), SanitizeSegment(expectedValue), StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^[0-9A-F]{16}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortHexCodeRegex();
}
