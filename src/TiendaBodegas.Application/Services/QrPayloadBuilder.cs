using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Builds compact, deterministic StockFlow QR payloads and tamper-evident 6-character verification codes
/// optimized for 80 mm thermal printing and future QR scanning (E6.2).
/// </summary>
public static class QrPayloadBuilder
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
    /// Computes a deterministic 6-character uppercase SHA-256 verification digest used as
    /// tamper protection inside QR payloads and as a human-readable fallback on thermal receipts.
    /// </summary>
    public static string ComputeVerificationCode(string seed)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed ?? string.Empty));
        return Convert.ToHexString(hash)[..6];
    }

    private static string SanitizeSegment(string? value) =>
        (value ?? string.Empty).Trim().Replace('|', '-');
}
