using System.IO;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Shared security validator for local dispatch proof attachments and safe document viewing.
/// Enforces local-only non-UNC paths, strict extension whitelists, size limits, and file signature checks.
/// </summary>
public static class ProofFileValidator
{
    /// <summary>Maximum allowed size for a single proof attachment (15 MB).</summary>
    public const long MaxProofFileBytes = 15L * 1024L * 1024L;

    /// <summary>OpenFileDialog filter restricted strictly to supported image and PDF proof formats.</summary>
    public const string ProofFileDialogFilter = "Comprobantes (*.png;*.jpg;*.jpeg;*.webp;*.pdf)|*.png;*.jpg;*.jpeg;*.webp;*.pdf";

    private static readonly HashSet<string> AllowedProofImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp"
    };

    private static readonly HashSet<string> AllowedProofExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
        ".pdf"
    };

    private static readonly HashSet<string> AllowedLocalViewerDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf",
        ".txt",
        ".csv",
        ".xlsx",
        ".json"
    };

    /// <summary>Returns true when the path targets a UNC share, remote URI, or Windows device namespace.</summary>
    public static bool IsUncOrRemotePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var trimmed = filePath.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)
            || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (uri.IsUnc)
                return true;

            if (!uri.IsFile)
                return true;

            if (!string.IsNullOrWhiteSpace(uri.Host)
                && !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns true when the file extension is one of the safe raster proof image types.</summary>
    public static bool IsProofImageExtension(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var ext = Path.GetExtension(filePath.Trim());
        return !string.IsNullOrEmpty(ext) && AllowedProofImageExtensions.Contains(ext);
    }

    /// <summary>Returns true when the file extension is allowed as a dispatch proof attachment.</summary>
    public static bool IsAllowedProofExtension(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var ext = Path.GetExtension(filePath.Trim());
        return !string.IsNullOrEmpty(ext) && AllowedProofExtensions.Contains(ext);
    }

    /// <summary>Returns true when the file extension is allowed to be opened by the local document viewer.</summary>
    public static bool IsAllowedLocalViewerExtension(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var ext = Path.GetExtension(filePath.Trim());
        return !string.IsNullOrEmpty(ext)
            && (AllowedProofImageExtensions.Contains(ext) || AllowedLocalViewerDocumentExtensions.Contains(ext));
    }

    /// <summary>
    /// Validates a proof attachment file and throws <see cref="ArgumentException"/> when invalid.
    /// </summary>
    public static string ValidateProofFile(string filePath)
    {
        if (!TryValidateProofFile(filePath, out var normalizedPath, out var error))
            throw new ArgumentException(error, nameof(filePath));

        return normalizedPath;
    }

    /// <summary>
    /// Validates a proof attachment without throwing, returning its normalized local full path when valid.
    /// </summary>
    public static bool TryValidateProofFile(string? filePath, out string normalizedPath, out string errorMessage)
    {
        normalizedPath = string.Empty;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(filePath))
        {
            errorMessage = "Seleccione un archivo de comprobante válido.";
            return false;
        }

        var trimmed = filePath.Trim();
        if (IsUncOrRemotePath(trimmed))
        {
            errorMessage = "No se permiten rutas de red (UNC) ni ubicaciones remotas como comprobante.";
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(trimmed);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            errorMessage = "La ruta del comprobante no es válida.";
            return false;
        }

        if (IsUncOrRemotePath(fullPath))
        {
            errorMessage = "No se permiten rutas de red (UNC) ni ubicaciones remotas como comprobante.";
            return false;
        }

        var extension = Path.GetExtension(fullPath);
        if (string.IsNullOrEmpty(extension) || !AllowedProofExtensions.Contains(extension))
        {
            errorMessage = "Formato de comprobante no permitido. Adjunte solo imágenes (PNG, JPG, WEBP) o documentos PDF.";
            return false;
        }

        if (!File.Exists(fullPath))
        {
            errorMessage = "El archivo de comprobante seleccionado no existe.";
            return false;
        }

        var info = new FileInfo(fullPath);
        if (info.Length <= 0)
        {
            errorMessage = "El archivo de comprobante está vacío.";
            return false;
        }

        if (info.Length > MaxProofFileBytes)
        {
            errorMessage = "El comprobante supera el tamaño máximo permitido de 15 MB.";
            return false;
        }

        if (!HasValidMagicBytes(fullPath, extension))
        {
            errorMessage = "El contenido del archivo no coincide con una imagen (PNG, JPG, WEBP) ni con un PDF válido.";
            return false;
        }

        normalizedPath = fullPath;
        return true;
    }

    /// <summary>
    /// Validates that a local file path is safe to open in the internal image viewer or OS document handler.
    /// Rejects UNC/network paths, executables, scripts, shortcuts, and spoofed image/PDF headers.
    /// </summary>
    public static bool TryValidateSafeLocalViewerFile(string? filePath, out string normalizedPath, out string errorMessage)
    {
        normalizedPath = string.Empty;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(filePath))
        {
            errorMessage = "No hay ningún archivo para abrir.";
            return false;
        }

        var trimmed = filePath.Trim();
        if (IsUncOrRemotePath(trimmed))
        {
            errorMessage = "Bloqueado por seguridad: no se permite abrir rutas de red (UNC) ni ubicaciones remotas.";
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(trimmed);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            errorMessage = "La ruta del archivo no es válida.";
            return false;
        }

        if (IsUncOrRemotePath(fullPath))
        {
            errorMessage = "Bloqueado por seguridad: no se permite abrir rutas de red (UNC) ni ubicaciones remotas.";
            return false;
        }

        var extension = Path.GetExtension(fullPath);
        if (string.IsNullOrEmpty(extension) || !IsAllowedLocalViewerExtension(fullPath))
        {
            errorMessage = "Bloqueado por seguridad: solo se pueden abrir comprobantes (PNG, JPG, WEBP, PDF) o reportes (CSV, XLSX, TXT, JSON).";
            return false;
        }

        if (!File.Exists(fullPath))
        {
            errorMessage = "El archivo ya no se encuentra disponible en este equipo.";
            return false;
        }

        if (AllowedProofExtensions.Contains(extension) && !HasValidMagicBytes(fullPath, extension))
        {
            errorMessage = "El archivo está dañado o su contenido no coincide con su formato.";
            return false;
        }

        normalizedPath = fullPath;
        return true;
    }

    /// <summary>Verifies the leading file signature bytes for PNG, JPEG, WEBP, and PDF files.</summary>
    public static bool HasValidMagicBytes(string fullPath, string extension)
    {
        Span<byte> header = stackalloc byte[12];
        int bytesRead;
        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            bytesRead = stream.Read(header);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            return bytesRead >= 8
                && header[0] == 0x89
                && header[1] == 0x50
                && header[2] == 0x4E
                && header[3] == 0x47
                && header[4] == 0x0D
                && header[5] == 0x0A
                && header[6] == 0x1A
                && header[7] == 0x0A;
        }

        if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return bytesRead >= 3
                && header[0] == 0xFF
                && header[1] == 0xD8
                && header[2] == 0xFF;
        }

        if (extension.Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            return bytesRead >= 12
                && header[0] == (byte)'R'
                && header[1] == (byte)'I'
                && header[2] == (byte)'F'
                && header[3] == (byte)'F'
                && header[8] == (byte)'W'
                && header[9] == (byte)'E'
                && header[10] == (byte)'B'
                && header[11] == (byte)'P';
        }

        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return bytesRead >= 5
                && header[0] == (byte)'%'
                && header[1] == (byte)'P'
                && header[2] == (byte)'D'
                && header[3] == (byte)'F'
                && header[4] == (byte)'-';
        }

        return false;
    }
}
