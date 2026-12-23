using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Modal ViewModel for registering a new customer identified by Colombian CC or PPT.
/// Enforces duplicate-document prevention and never automatically authorizes a credit line.
/// </summary>
public partial class CustomerFormViewModel : ValidatableViewModel
{
    private readonly ICustomerCreditService _customerCreditService;

    [ObservableProperty]
    private string _fullName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DocumentMaxLength))]
    [NotifyPropertyChangedFor(nameof(DocumentPlaceholder))]
    private CustomerDocumentType _selectedDocumentType = CustomerDocumentType.Cc;

    [ObservableProperty]
    private string _documentNumber = string.Empty;

    [ObservableProperty]
    private string _phone = string.Empty;

    [ObservableProperty]
    private string _fullNameError = string.Empty;

    [ObservableProperty]
    private string _documentError = string.Empty;

    [ObservableProperty]
    private string _formError = string.Empty;

    /// <summary>Gets the newly registered customer profile when confirmed.</summary>
    public CustomerCreditProfileDto? CreatedCustomer { get; private set; }

    /// <summary>Raised when the modal requests closure (<c>true</c> = registered, <c>false</c> = cancelled).</summary>
    public event Action<bool>? RequestClose;

    public string Title => "Registrar cliente";
    public string Subtitle => "El registro crea la ficha del cliente sin conceder automáticamente línea de crédito.";

    public IReadOnlyList<CustomerDocumentTypeOption> DocumentTypes { get; } =
        CustomerDocumentPickerHelper.CreateOptions();

    public int DocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedDocumentType);
    public string DocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedDocumentType);

    public CustomerFormViewModel(ICustomerCreditService customerCreditService)
    {
        _customerCreditService = customerCreditService ?? throw new ArgumentNullException(nameof(customerCreditService));
    }

    partial void OnFullNameChanged(string value)
    {
        FormError = string.Empty;
        ValidateFullName();
    }

    partial void OnSelectedDocumentTypeChanged(CustomerDocumentType value)
    {
        FormError = string.Empty;
        if (!string.IsNullOrWhiteSpace(DocumentNumber))
            ValidateDocument(checkDuplicate: false);
    }

    partial void OnDocumentNumberChanged(string value)
    {
        FormError = string.Empty;
        ValidateDocument(checkDuplicate: false);
    }

    /// <summary>Validates inputs, prevents duplicate customer registration, and persists the new customer.</summary>
    [RelayCommand]
    public void Save()
    {
        FormError = string.Empty;
        var validName = ValidateFullName();
        var validDoc = ValidateDocument(checkDuplicate: true);
        if (!validName || !validDoc)
            return;

        try
        {
            if (!CustomerDocumentId.TryCreate(SelectedDocumentType, DocumentNumber, out var parsed, out var docError))
            {
                DocumentError = docError;
                SetPropertyError(nameof(DocumentNumber), docError);
                return;
            }

            CreatedCustomer = _customerCreditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
                FullName: FullName.Trim(),
                DocumentType: parsed.Type,
                DocumentNumber: parsed.Number,
                Phone: Phone?.Trim() ?? string.Empty));

            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            FormError = ex.Message;
        }
    }

    /// <summary>Closes the modal without saving.</summary>
    [RelayCommand]
    public void Cancel() => RequestClose?.Invoke(false);

    private bool ValidateFullName()
    {
        var error = string.IsNullOrWhiteSpace(FullName)
            ? "Ingrese el nombre completo del cliente."
            : (FullName.Trim().Length < 3 ? "El nombre debe tener al menos 3 caracteres." : string.Empty);

        FullNameError = error;
        SetPropertyError(nameof(FullName), string.IsNullOrEmpty(error) ? null : error);
        return string.IsNullOrEmpty(error);
    }

    private bool ValidateDocument(bool checkDuplicate)
    {
        if (!CustomerDocumentId.TryCreate(SelectedDocumentType, DocumentNumber, out var parsed, out var docError))
        {
            DocumentError = docError;
            SetPropertyError(nameof(DocumentNumber), docError);
            return false;
        }

        if (checkDuplicate)
        {
            var existing = _customerCreditService.LookupCustomerByDocument(parsed.Type, parsed.Number);
            if (existing != null)
            {
                var dupError = $"Ya existe un cliente registrado con {existing.CanonicalDocument} ({existing.FullName}).";
                DocumentError = dupError;
                SetPropertyError(nameof(DocumentNumber), dupError);
                return false;
            }
        }

        DocumentError = string.Empty;
        SetPropertyError(nameof(DocumentNumber), null);
        return true;
    }
}
