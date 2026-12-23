using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Stable customer identity record keyed by normalized identity document (CC or PPT)
/// and immutable <see cref="CustomerGuid"/>.
/// </summary>
public class Customer
{
    public int Id { get; private set; }
    public Guid CustomerGuid { get; private set; } = Guid.NewGuid();
    public CustomerDocumentType DocumentType { get; private set; }
    public string DocumentNumber { get; private set; } = string.Empty;
    public string CanonicalDocument { get; private set; } = string.Empty;
    public string FullName { get; private set; } = string.Empty;
    public string Phone { get; private set; } = string.Empty;
    public string Notes { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; private set; } = DateTime.UtcNow;
    public Guid? CreatedByGuid { get; private set; }
    public string CreatedByName { get; private set; } = "Sistema";

    /// <summary>Parameterless constructor for hydration.</summary>
    public Customer() { }

    /// <summary>Initializes a new validated customer record.</summary>
    public Customer(
        string fullName,
        CustomerDocumentId document,
        string phone = "",
        string notes = "",
        Guid? createdByGuid = null,
        string createdByName = "Sistema",
        DateTime? createdAtUtc = null,
        Guid? customerGuid = null)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            throw new ArgumentException("El nombre completo del cliente es obligatorio.", nameof(fullName));

        var now = createdAtUtc ?? DateTime.UtcNow;
        CustomerGuid = customerGuid.HasValue && customerGuid.Value != Guid.Empty ? customerGuid.Value : Guid.NewGuid();
        DocumentType = document.Type;
        DocumentNumber = document.Number;
        CanonicalDocument = document.CanonicalValue;
        FullName = fullName.Trim();
        Phone = (phone ?? string.Empty).Trim();
        Notes = (notes ?? string.Empty).Trim();
        CreatedAtUtc = now;
        UpdatedAtUtc = now;
        CreatedByGuid = createdByGuid.HasValue && createdByGuid.Value != Guid.Empty ? createdByGuid : null;
        CreatedByName = string.IsNullOrWhiteSpace(createdByName) ? "Sistema" : createdByName.Trim();
    }

    /// <summary>Updates non-identity contact details without altering the stable document or GUID.</summary>
    public void UpdateContact(string fullName, string phone, string notes, DateTime? utcNow = null)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            throw new ArgumentException("El nombre completo del cliente es obligatorio.", nameof(fullName));

        FullName = fullName.Trim();
        Phone = (phone ?? string.Empty).Trim();
        Notes = (notes ?? string.Empty).Trim();
        UpdatedAtUtc = utcNow ?? DateTime.UtcNow;
    }

    /// <summary>Hydrates a persisted customer record.</summary>
    public static Customer Hydrate(
        int id,
        Guid customerGuid,
        CustomerDocumentType documentType,
        string documentNumber,
        string canonicalDocument,
        string fullName,
        string phone,
        string notes,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        Guid? createdByGuid,
        string createdByName)
    {
        return new Customer
        {
            Id = id,
            CustomerGuid = customerGuid,
            DocumentType = documentType,
            DocumentNumber = documentNumber,
            CanonicalDocument = canonicalDocument,
            FullName = fullName,
            Phone = phone ?? string.Empty,
            Notes = notes ?? string.Empty,
            CreatedAtUtc = createdAtUtc,
            UpdatedAtUtc = updatedAtUtc,
            CreatedByGuid = createdByGuid.HasValue && createdByGuid.Value != Guid.Empty ? createdByGuid : null,
            CreatedByName = string.IsNullOrWhiteSpace(createdByName) ? "Sistema" : createdByName.Trim()
        };
    }

    /// <summary>Assigns the persistence identifier once.</summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }
}
