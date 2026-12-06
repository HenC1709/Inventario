namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Supported Colombian customer identity document types for internal store credit.
/// </summary>
public enum CustomerDocumentType
{
    /// <summary>Cédula de Ciudadanía (6 to 10 numeric digits).</summary>
    Cc = 0,

    /// <summary>Permiso por Protección Temporal (6 to 9 numeric digits).</summary>
    Ppt = 1
}

/// <summary>
/// Validated and canonicalized Colombian identity document (<c>CC</c> or <c>PPT</c>) required for store credit.
/// </summary>
public readonly record struct CustomerDocumentId(CustomerDocumentType Type, string Number)
{
    public const int CcMinDigits = 6;
    public const int CcMaxDigits = 10;
    public const int PptMinDigits = 6;
    public const int PptMaxDigits = 9;

    /// <summary>Gets the short document type code (<c>CC</c> or <c>PPT</c>).</summary>
    public string Code => Type == CustomerDocumentType.Ppt ? "PPT" : "CC";

    /// <summary>Gets the canonical persisted representation (for example, <c>CC 1020304050</c> or <c>PPT 7654321</c>).</summary>
    public string CanonicalValue => $"{Code} {Number}";

    /// <summary>Returns the minimum allowed digit count for <paramref name="type"/>.</summary>
    public static int GetMinDigits(CustomerDocumentType type) =>
        type == CustomerDocumentType.Ppt ? PptMinDigits : CcMinDigits;

    /// <summary>Returns the maximum allowed digit count for <paramref name="type"/>.</summary>
    public static int GetMaxDigits(CustomerDocumentType type) =>
        type == CustomerDocumentType.Ppt ? PptMaxDigits : CcMaxDigits;

    /// <summary>Validates a document type and raw number, throwing <see cref="ArgumentException"/> when invalid.</summary>
    public static CustomerDocumentId Create(CustomerDocumentType type, string? rawNumber)
    {
        if (!TryCreate(type, rawNumber, out var documentId, out var error))
            throw new ArgumentException(error, nameof(rawNumber));

        return documentId;
    }

    /// <summary>Validates a document type and raw number without throwing.</summary>
    public static bool TryCreate(
        CustomerDocumentType type,
        string? rawNumber,
        out CustomerDocumentId documentId,
        out string errorMessage)
    {
        documentId = default;
        errorMessage = string.Empty;

        if (!Enum.IsDefined(type))
        {
            errorMessage = "Seleccione un tipo de documento válido (CC o PPT).";
            return false;
        }

        if (string.IsNullOrWhiteSpace(rawNumber))
        {
            errorMessage = "Sin Cédula o PPT no se puede otorgar un crédito propio.";
            return false;
        }

        var cleaned = rawNumber.Trim()
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        if (cleaned.Length == 0)
        {
            errorMessage = "Sin Cédula o PPT no se puede otorgar un crédito propio.";
            return false;
        }

        foreach (var ch in cleaned)
        {
            if (ch is < '0' or > '9')
            {
                errorMessage = type == CustomerDocumentType.Ppt
                    ? "El número de PPT debe contener solo dígitos numéricos (sin letras)."
                    : "El número de Cédula (CC) debe contener solo dígitos numéricos.";
                return false;
            }
        }

        var min = GetMinDigits(type);
        var max = GetMaxDigits(type);
        if (cleaned.Length < min || cleaned.Length > max)
        {
            errorMessage = type == CustomerDocumentType.Ppt
                ? $"El PPT debe tener entre {PptMinDigits} y {PptMaxDigits} dígitos numéricos."
                : $"La Cédula (CC) debe tener entre {CcMinDigits} y {CcMaxDigits} dígitos numéricos.";
            return false;
        }

        documentId = new CustomerDocumentId(type, cleaned);
        return true;
    }

    /// <summary>
    /// Parses a combined document string (such as <c>CC 1020304050</c>, <c>PPT 7654321</c>,
    /// <c>PPT-7654321</c>, or a bare numeric CC <c>1020304050</c>), throwing on invalid format.
    /// </summary>
    public static CustomerDocumentId Parse(string? rawDocument, string paramName = "customerDocument")
    {
        if (!TryParse(rawDocument, out var documentId, out var error))
            throw new ArgumentException(error, paramName);

        return documentId;
    }

    /// <summary>Parses a combined document string without throwing.</summary>
    public static bool TryParse(
        string? rawDocument,
        out CustomerDocumentId documentId,
        out string errorMessage)
    {
        documentId = default;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(rawDocument))
        {
            errorMessage = "Sin Cédula o PPT no se puede otorgar un crédito propio.";
            return false;
        }

        var trimmed = rawDocument.Trim();
        var type = CustomerDocumentType.Cc;
        var numberPart = trimmed;

        if (trimmed.StartsWith("PPT", StringComparison.OrdinalIgnoreCase))
        {
            type = CustomerDocumentType.Ppt;
            numberPart = trimmed[3..].TrimStart(' ', '-', ':', '.');
        }
        else if (trimmed.StartsWith("C.C.", StringComparison.OrdinalIgnoreCase))
        {
            type = CustomerDocumentType.Cc;
            numberPart = trimmed[4..].TrimStart(' ', '-', ':', '.');
        }
        else if (trimmed.StartsWith("C.C", StringComparison.OrdinalIgnoreCase))
        {
            type = CustomerDocumentType.Cc;
            numberPart = trimmed[3..].TrimStart(' ', '-', ':', '.');
        }
        else if (trimmed.StartsWith("CC", StringComparison.OrdinalIgnoreCase))
        {
            type = CustomerDocumentType.Cc;
            numberPart = trimmed[2..].TrimStart(' ', '-', ':', '.');
        }

        return TryCreate(type, numberPart, out documentId, out errorMessage);
    }

    /// <inheritdoc />
    public override string ToString() => CanonicalValue;
}
