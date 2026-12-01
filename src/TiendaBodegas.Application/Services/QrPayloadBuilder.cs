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

    /// <summary>Structured StockFlow dispatch confirmation QR (<c>SF:ENV|#ENV-XXXX|SKU|Qty|VerifyCode</c>).</summary>
    Dispatch,

    /// <summary>Structured StockFlow sales/movement receipt QR (<c>SF:MOV|#V-XXXX|SKU|Qty|VerifyCode</c>).</summary>
    Movement,

    /// <summary>Six-character uppercase hexadecimal verification code typed from a thermal ticket.</summary>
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
    bool? IsMovementExit = null);

/// <summary>
/// Builds and parses compact, deterministic StockFlow QR payloads and tamper-evident 6-character verification codes
/// optimized for 80 mm thermal printing and QR verification.
/// </summary>
public static partial class QrPayloadBuilder
{
    /// <summary>Prefix identifying a product catalog QR payload.</summary>
    public const string ProductPrefix = "SF:PRD";

    /// <summary>Prefix identifying a dispatch delivery-confirmation QR payload.</summary>
    public const string DispatchPrefix = "SF:ENV";

    /// <summary>Prefix identifying a sales/movement receipt verification QR payload.</summary>
    public const string MovementPrefix = "SF:MOV";

    /// <summary>
    /// Builds a compact product QR payload: <c>SF:PRD|SKU|ProductId</c>.
    /// </summary>
    public static string BuildProductPayload(int productId, string sku)
    {
        var cleanSku = SanitizeSegment(sku);
        return $"{ProductPrefix}|{cleanSku}|{productId.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Builds a dispatch confirmation QR payload and its matching 6-character verification code.
    /// </summary>
    public static (string Payload, string VerificationCode) BuildDispatchPayload(
        int dispatchId,
        string sku,
        int quantity,
        string recipientName,
        DateTime date)
    {
        var folio = $"#ENV-{dispatchId:0000}";
        var cleanSku = SanitizeSegment(sku);
        var code = ComputeVerificationCode($"ENV|{dispatchId}|{cleanSku}|{quantity}|{recipientName.Trim()}|{date:yyyyMMddHHmm}");
        var payload = $"{DispatchPrefix}|{folio}|{cleanSku}|{quantity.ToString(CultureInfo.InvariantCulture)}|{code}";
        return (payload, code);
    }

    /// <summary>
    /// Builds a movement/sales ticket verification QR payload and its matching 6-character verification code.
    /// </summary>
    public static (string Payload, string VerificationCode) BuildMovementPayload(StockMovementDisplayDto movement)
    {
        ArgumentNullException.ThrowIfNull(movement);

        var folio = movement.MovementType == MovementType.Exit
            ? $"#V-{movement.Id:0000}"
            : $"#C-{movement.Id:0000}";
        var cleanSku = SanitizeSegment(movement.ProductSku);
        var code = ComputeVerificationCode($"MOV|{movement.Id}|{(int)movement.MovementType}|{cleanSku}|{movement.Quantity}|{movement.Date:yyyyMMddHHmm}");
        var payload = $"{MovementPrefix}|{folio}|{cleanSku}|{movement.Quantity.ToString(CultureInfo.InvariantCulture)}|{code}";
        return (payload, code);
    }

    /// <summary>
    /// Parses a scanned QR string or manually entered 6-character fallback code into a structured <see cref="ParsedQrPayload"/>.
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
        if (parts.Length >= 3 && string.Equals(parts[0].Trim(), ProductPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var sku = parts[1].Trim();
            int? productId = int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                ? id
                : null;
            parsed = new ParsedQrPayload(QrPayloadKind.Product, text, EntityId: productId, Sku: sku);
            return true;
        }

        if (parts.Length >= 5 && string.Equals(parts[0].Trim(), DispatchPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var folio = parts[1].Trim();
            var dispatchId = ParseFolioId(folio, "ENV");
            var sku = parts[2].Trim();
            int? qty = int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedQty)
                ? parsedQty
                : null;
            var code = parts[4].Trim().ToUpperInvariant();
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

        if (parts.Length >= 5 && string.Equals(parts[0].Trim(), MovementPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var folio = parts[1].Trim();
            var isExit = folio.Contains("V-", StringComparison.OrdinalIgnoreCase)
                ? true
                : folio.Contains("C-", StringComparison.OrdinalIgnoreCase)
                    ? false
                    : (bool?)null;
            var movementId = ParseFolioId(folio, "V") ?? ParseFolioId(folio, "C");
            var sku = parts[2].Trim();
            int? qty = int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedQty)
                ? parsedQty
                : null;
            var code = parts[4].Trim().ToUpperInvariant();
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

        var normalizedCode = NormalizeShortCodeCandidate(text);
        if (ShortHexCodeRegex().IsMatch(normalizedCode))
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
    /// Computes a deterministic 6-character uppercase SHA-256 verification digest used as
    /// tamper protection inside QR payloads and as a human-readable fallback on thermal receipts.
    /// </summary>
    public static string ComputeVerificationCode(string seed)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed ?? string.Empty));
        return Convert.ToHexString(hash)[..6];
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

    private static string NormalizeShortCodeCandidate(string raw)
    {
        var trimmed = raw.Trim().ToUpperInvariant();
        if (trimmed.StartsWith("COD:", StringComparison.Ordinal))
            trimmed = trimmed[4..].Trim();
        else if (trimmed.StartsWith("CÓD:", StringComparison.Ordinal))
            trimmed = trimmed[4..].Trim();
        else if (trimmed.StartsWith("COD.", StringComparison.Ordinal))
            trimmed = trimmed[4..].Trim();

        return trimmed;
    }

    private static string SanitizeSegment(string? value) =>
        (value ?? string.Empty).Trim().Replace('|', '-');

    [GeneratedRegex("^[0-9A-F]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortHexCodeRegex();
}
