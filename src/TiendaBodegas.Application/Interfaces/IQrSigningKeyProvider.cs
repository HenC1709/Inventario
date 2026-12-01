namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Provides the per-store secret signing key used to authenticate StockFlow QR payloads with HMAC-SHA256.
/// </summary>
public interface IQrSigningKeyProvider
{
    /// <summary>
    /// Returns the store's 256-bit secret key for computing and verifying HMAC-SHA256 QR authentication tags.
    /// </summary>
    byte[] GetQrHmacKey();
}
