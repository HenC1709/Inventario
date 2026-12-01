namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Visual feedback tone returned while the user types a barcode or SKU manually.
/// </summary>
public enum ManualBarcodeFeedbackTone
{
    /// <summary>Empty input awaiting a scan or manual entry.</summary>
    Neutral,

    /// <summary>Partial input or general guidance while typing.</summary>
    Info,

    /// <summary>Valid barcode or exact product match ready to submit.</summary>
    Ready,

    /// <summary>Detected typo or invalid EAN-13 check digit requiring correction.</summary>
    Warning
}

/// <summary>
/// Live feedback shown beneath the barcode input field while typing manually or after a scan.
/// </summary>
public sealed record ManualBarcodeFeedbackDto(
    ManualBarcodeFeedbackTone Tone,
    string Headline,
    string HelperText,
    bool CanSubmit,
    int? MatchedProductId = null,
    string? MatchedProductName = null);

/// <summary>
/// Outcome category for a barcode lookup executed by <see cref="Interfaces.IBarcodeScannerService"/>.
/// </summary>
public enum BarcodeScanResultKind
{
    /// <summary>An inventory product matched by SKU, commercial EAN-13, internal EAN-13, or product QR.</summary>
    ProductFound,

    /// <summary>No exact product matched; close suggestions may be offered for manual entry recovery.</summary>
    NotFound,

    /// <summary>The submitted input was empty or had an invalid EAN-13 check digit.</summary>
    InvalidInput
}

/// <summary>
/// Structured result returned after resolving a scanned or manually typed barcode against live inventory.
/// </summary>
public sealed record BarcodeScanResolutionDto(
    BarcodeScanResultKind Kind,
    bool IsFound,
    string StatusBadge,
    string Title,
    string Summary,
    string ExplanationMessage,
    string RawInput,
    string MatchedByLabel,
    ProductStockSummaryDto? Product = null,
    IReadOnlyList<ProductStockSummaryDto>? Suggestions = null)
{
    /// <summary>Gets whether the resolution should show alert styling.</summary>
    public bool IsAlertResult => !IsFound;

    /// <summary>Gets whether clickable near-match suggestions are available.</summary>
    public bool HasSuggestions => Suggestions != null && Suggestions.Count > 0;
}
