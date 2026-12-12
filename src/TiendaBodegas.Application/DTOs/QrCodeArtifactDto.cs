namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Generated QR code artifact pairing PNG bytes with its canonical StockFlow payload,
/// human-readable fallback verification code, and display metadata.
/// </summary>
public sealed record QrCodeArtifactDto(
    string Title,
    string Subtitle,
    string Payload,
    string VerificationCode,
    byte[] PngBytes,
    string SuggestedFileName)
{
    /// <summary>Gets whether this QR includes a short fallback verification code for manual confirmation.</summary>
    public bool HasVerificationCode => !string.IsNullOrWhiteSpace(VerificationCode);
}
