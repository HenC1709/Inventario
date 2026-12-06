namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Validates and stores dispatch payment proof attachments inside an isolated application data folder.
/// </summary>
public interface IProofStorageService
{
    /// <summary>
    /// Validates the supplied local proof file (non-UNC, allowed extension, size limit, and magic bytes)
    /// and copies it to the isolated proofs directory, returning the stored local file path.
    /// </summary>
    string StoreValidatedProof(string sourceFilePath);
}
