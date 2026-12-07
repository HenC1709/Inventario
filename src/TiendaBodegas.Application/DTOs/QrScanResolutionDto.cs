using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Categorizes the outcome of resolving a scanned QR code or verification code against StockFlow records.
/// </summary>
public enum QrScanResultKind
{
    /// <summary>No scan has been processed yet.</summary>
    None,

    /// <summary>Matched an active product in the local inventory catalog.</summary>
    Product,

    /// <summary>Matched an authentic dispatch order and passed SHA-256 verification.</summary>
    Dispatch,

    /// <summary>Matched an authentic sales or inventory movement receipt and passed SHA-256 verification.</summary>
    Movement,

    /// <summary>Matched an authentic store credit settlement receipt and passed HMAC-SHA256 verification.</summary>
    CreditSettlement,

    /// <summary>Decoded a standard non-StockFlow QR such as a URL or custom text.</summary>
    CustomText,

    /// <summary>Matched a folio, but its SKU, quantity, or SHA-256 verification code did not match stored records.</summary>
    Tampered,

    /// <summary>The scanned code did not match any record in StockFlow or was invalid.</summary>
    NotFound
}

/// <summary>
/// Single label-value row displayed inside the QR scan verification summary card.
/// </summary>
public sealed record QrScanDetailItem(string Label, string Value);

/// <summary>
/// Structured verification result produced when scanning a QR code or entering a 6-character ticket code.
/// </summary>
public sealed record QrScanResolutionDto(
    QrScanResultKind Kind,
    bool IsFound,
    bool IsAuthentic,
    string StatusBadge,
    string Title,
    string Summary,
    string ExplanationMessage,
    string RawPayload,
    IReadOnlyList<QrScanDetailItem> Details,
    int? ProductId = null,
    string? ProductSku = null,
    int? DispatchId = null,
    DispatchStatus? DispatchStatus = null,
    int? MovementId = null,
    bool IsWebUrl = false,
    int? StoreCreditAccountId = null)
{
    /// <summary>Gets whether the scan succeeded with a verified StockFlow entity or readable normal QR.</summary>
    public bool IsPositiveResult => Kind is QrScanResultKind.Product or QrScanResultKind.Dispatch or QrScanResultKind.Movement or QrScanResultKind.CreditSettlement;

    /// <summary>Gets whether the scan triggered a security warning or missing-record alert.</summary>
    public bool IsAlertResult => Kind is QrScanResultKind.Tampered or QrScanResultKind.NotFound;

    /// <summary>Gets whether the scan resolved a normal/custom QR message or web link.</summary>
    public bool IsNeutralResult => Kind == QrScanResultKind.CustomText;
}
