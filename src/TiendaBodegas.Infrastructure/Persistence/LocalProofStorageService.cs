using System.IO;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.Infrastructure.Persistence;

/// <summary>
/// Copies validated dispatch proof files into an isolated <c>proofs</c> subfolder inside the application data directory.
/// </summary>
public sealed class LocalProofStorageService : IProofStorageService
{
    private readonly string _proofsDirectory;

    /// <summary>Initializes a new instance rooted under <paramref name="dataDirectory"/>.</summary>
    public LocalProofStorageService(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("El directorio de datos es obligatorio.", nameof(dataDirectory));

        _proofsDirectory = Path.GetFullPath(Path.Combine(dataDirectory, "proofs"));
    }

    /// <summary>Gets the isolated local directory where validated proof attachments are stored.</summary>
    public string ProofsDirectory => _proofsDirectory;

    /// <inheritdoc />
    public string StoreValidatedProof(string sourceFilePath)
    {
        var normalizedSource = ProofFileValidator.ValidateProofFile(sourceFilePath);

        Directory.CreateDirectory(_proofsDirectory);

        var proofsPrefix = _proofsDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _proofsDirectory
            : _proofsDirectory + Path.DirectorySeparatorChar;

        if (normalizedSource.StartsWith(proofsPrefix, StringComparison.OrdinalIgnoreCase))
            return normalizedSource;

        var extension = Path.GetExtension(normalizedSource).ToLowerInvariant();
        var destinationPath = Path.Combine(_proofsDirectory, $"{Guid.NewGuid():N}{extension}");
        File.Copy(normalizedSource, destinationPath, overwrite: false);
        return destinationPath;
    }
}
